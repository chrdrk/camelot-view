using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using CamelotView.Localization;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>How the request for the description of a video stream went.</summary>
public enum VideoCheckOutcome
{
    /// <summary>The device describes a video stream at that address.</summary>
    Ok,

    /// <summary>The RTSP port does not answer.</summary>
    Unreachable,

    /// <summary>User name or password rejected.</summary>
    WrongCredentials,

    /// <summary>The device has nothing at that address: the address template is not its own.</summary>
    WrongAddress,

    /// <summary>It asks for a type of authentication that this test does not use (the video player instead does).</summary>
    OtherAuthentication,

    /// <summary>A response that cannot be interpreted.</summary>
    Unexpected
}

/// <summary>What the device declares for a video address.</summary>
public sealed record VideoCheck(VideoCheckOutcome Outcome, string Codec = "", bool HasAudio = false, bool HasMotionEvents = false, string Detail = "")
{
    public bool Answers => Outcome == VideoCheckOutcome.Ok;
}

/// <summary>
/// Check of the video connection before using it: asks the device for the description of the
/// stream (RTSP DESCRIBE) and says whether the address is right and which tracks there are. It serves the
/// connection tests, so whoever configures knows right away whether the chosen address template is that of
/// their device, instead of finding it out from the black tiles.
///
/// It is a single request and does not open a session on the device (the session is born with SETUP):
/// there is nothing to close and it does not take one of the few available slots.
/// </summary>
public static partial class VideoConnectionCheck
{
    private const int TimeoutMs = 4000;

    [GeneratedRegex(@"^m=video[^\n]*\n(?:(?!m=)[^\n]*\n)*?a=rtpmap:\d+\s+([A-Za-z0-9.\-]+)/", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex VideoCodecPattern();

    /// <summary>Interprets the device's response to a DESCRIBE. Only text, no network.</summary>
    public static VideoCheck ParseDescribeResponse(string response)
    {
        var firstLine = response.Split('\n')[0].Trim();
        var parts = firstLine.Split(' ', 3);
        if (parts.Length < 2 || !parts[0].StartsWith("RTSP/", StringComparison.OrdinalIgnoreCase))
            return new VideoCheck(VideoCheckOutcome.Unexpected, Detail: SetupText.DetailNotRtsp);

        switch (parts[1])
        {
            case "200":
                var text = response.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
                if (!text.Contains("\nm=video", StringComparison.Ordinal))
                    return new VideoCheck(VideoCheckOutcome.Unexpected, Detail: SetupText.DetailNoVideoTrack);
                var codec = VideoCodecPattern().Match(text);
                return new VideoCheck(
                    VideoCheckOutcome.Ok,
                    codec.Success ? codec.Groups[1].Value : string.Empty,
                    HasAudio: text.Contains("\nm=audio", StringComparison.Ordinal),
                    HasMotionEvents: text.Contains("vnd.onvif.metadata", StringComparison.OrdinalIgnoreCase));

            case "401":
                var digestOnly = response.Contains("WWW-Authenticate: Digest", StringComparison.OrdinalIgnoreCase)
                                 && !response.Contains("WWW-Authenticate: Basic", StringComparison.OrdinalIgnoreCase);
                return new VideoCheck(digestOnly ? VideoCheckOutcome.OtherAuthentication : VideoCheckOutcome.WrongCredentials);

            case "404":
                return new VideoCheck(VideoCheckOutcome.WrongAddress);

            default:
                return new VideoCheck(VideoCheckOutcome.Unexpected, Detail: TextLookup.Format(SetupText.DetailResponse, firstLine));
        }
    }

    /// <summary>Asks the device for the description of the stream at that address (rtsp://user:password@host…).</summary>
    public static VideoCheck Describe(string url, CancellationToken token)
    {
        Uri uri;
        try { uri = new Uri(url); }
        catch (UriFormatException) { return new VideoCheck(VideoCheckOutcome.Unexpected, Detail: SetupText.DetailInvalidAddress); }
        if (string.IsNullOrEmpty(uri.Host)) return new VideoCheck(VideoCheckOutcome.Unexpected, Detail: SetupText.DetailInvalidAddress);

        var userInfo = Uri.UnescapeDataString(uri.UserInfo);
        var auth = Convert.ToBase64String(Encoding.UTF8.GetBytes(userInfo.Contains(':', StringComparison.Ordinal) ? userInfo : userInfo + ":"));
        var requestUrl = uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.PathAndQuery, UriFormat.UriEscaped);

        try
        {
            using var client = new TcpClient();
            if (!TcpConnect.TryOpen(client, uri.Host, uri.Port > 0 ? uri.Port : 554, TimeoutMs, token))
                return new VideoCheck(VideoCheckOutcome.Unreachable);

            using var stream = client.GetStream();
            stream.ReadTimeout = TimeoutMs;
            stream.WriteTimeout = TimeoutMs;
            var request = Encoding.ASCII.GetBytes(
                $"DESCRIBE {requestUrl} RTSP/1.0\r\nCSeq: 1\r\nAuthorization: Basic {auth}\r\nAccept: application/sdp\r\n\r\n");
            stream.Write(request, 0, request.Length);

            return ParseDescribeResponse(ReadResponse(stream));
        }
        catch (Exception ex) when (ex is SocketException or IOException or AggregateException or OperationCanceledException)
        {
            return new VideoCheck(VideoCheckOutcome.Unreachable);
        }
    }

    /// <summary>Headers plus body, if declared. It stops at 64 kB: a description is much shorter.</summary>
    private static string ReadResponse(NetworkStream stream)
    {
        var buffer = new byte[65536];
        int length = 0, headerEnd = -1, total = -1;
        while (length < buffer.Length)
        {
            int n = stream.Read(buffer, length, buffer.Length - length);
            if (n <= 0) break;
            length += n;

            if (headerEnd < 0)
            {
                headerEnd = Encoding.ASCII.GetString(buffer, 0, length).IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (headerEnd < 0) continue;
                var header = Encoding.ASCII.GetString(buffer, 0, headerEnd);
                var contentLength = Regex.Match(header, @"Content-Length:\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                var body = contentLength.Success && int.TryParse(contentLength.Groups[1].Value, out var v) ? v : 0;
                total = Math.Min(buffer.Length, headerEnd + 4 + body);
            }
            if (length >= total) break;
        }
        return Encoding.ASCII.GetString(buffer, 0, length);
    }

    /// <summary>The sentence for the user, from the two outcomes (main and sub stream) of a channel.</summary>
    public static string Summarize(int channel, VideoCheck main, VideoCheck sub)
    {
        if (!main.Answers)
            return TextLookup.Format(SetupText.VideoNoAnswer, channel, Reason(main));

        var codec = main.Codec.Length > 0 ? $" ({main.Codec})" : string.Empty;
        var secondary = sub.Answers ? SetupText.SubStreamToo : TextLookup.Format(SetupText.SubStreamNot, Reason(sub));
        var motion = main.HasMotionEvents
            ? SetupText.MotionEventsPresent
            : SetupText.MotionEventsMissing;
        return TextLookup.Format(SetupText.VideoAnswers, channel, codec, secondary, motion,
            main.HasAudio ? SetupText.AudioPresent : SetupText.AudioMissing);
    }

    private static string Reason(VideoCheck check) => check.Outcome switch
    {
        VideoCheckOutcome.Unreachable => SetupText.ReasonUnreachable,
        VideoCheckOutcome.WrongCredentials => SetupText.ReasonWrongCredentials,
        VideoCheckOutcome.WrongAddress => SetupText.ReasonWrongAddress,
        VideoCheckOutcome.OtherAuthentication => SetupText.ReasonOtherAuthentication,
        _ => check.Detail.Length > 0 ? check.Detail : SetupText.ReasonUnrecognized
    };

    /// <summary>
    /// Checks the two streams of a channel with the given settings (address, port, credentials
    /// and address templates) and returns the sentence for the user.
    /// </summary>
    public static Task<string> CheckAsync(AppConfig settings, int channel, CancellationToken token) => Task.Run(() =>
    {
        var main = Describe(settings.GetRtspUrl(channel, StreamQuality.MainStream), token);
        // If the main stream does not answer because of network or credentials, the sub stream would say the same
        var sub = main.Outcome is VideoCheckOutcome.Unreachable or VideoCheckOutcome.WrongCredentials
            ? main
            : Describe(settings.GetRtspUrl(channel, StreamQuality.SubStream), token);
        Log.Info("VideoCheck", $"CH{channel}: main {main.Outcome} {main.Codec}, sub {sub.Outcome}, " +
                          $"motion {main.HasMotionEvents}, audio {main.HasAudio}");
        return Summarize(channel, main, sub);
    }, token);
}
