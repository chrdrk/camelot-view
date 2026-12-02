using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using CamelotView.Localization;

namespace CamelotView.Services;

/// <summary>A point where the received video jumps forward: frames are missing there.</summary>
public sealed record ContinuityJump(double AtSeconds, double MissingSeconds);

/// <summary>
/// How a stream reached this PC in a check interval. It says <b>whether</b> the
/// stream arrives whole, not why: the defect, if there is one, lies in the source the
/// program is connected to or further upstream.
/// </summary>
/// <param name="Pace">Seconds of video delivered for every clock second, jumps excluded:
/// 1 = in real time, 0.66 = the source sends it slowed down.</param>
public sealed record ContinuityResult(
    bool Measured,
    string? Error,
    int Frames,
    double WallSeconds,
    double FramesPerSecond,
    double Pace,
    IReadOnlyList<ContinuityJump> Jumps,
    double MissingSeconds,
    double LongestSilenceSeconds)
{
    /// <summary>Below this pace the source is delivering the video slowed down.</summary>
    public const double MinPace = 0.9;
    /// <summary>A silence longer than this between two frames is an interruption.</summary>
    public const double MaxSilenceSeconds = 1.5;

    public bool IsComplete => Measured && Jumps.Count == 0 && Pace >= MinPace && LongestSilenceSeconds <= MaxSilenceSeconds;

    public static ContinuityResult Failed(string error) =>
        new(false, error, 0, 0, 0, 0, Array.Empty<ContinuityJump>(), 0, 0);

    /// <summary>Short description for the table of the test.</summary>
    public string Describe()
    {
        if (!Measured) return PerformanceText.NotChecked;
        if (IsComplete) return PerformanceText.Complete;
        if (Jumps.Count > 0)
            return TextLookup.Format(PerformanceText.JumpsMissing, Jumps.Count, TextLookup.Plural(Jumps.Count, PerformanceText.JumpOne, PerformanceText.JumpMany), MissingSeconds);
        if (Pace < MinPace)
            return TextLookup.Format(PerformanceText.SlowedDown, Pace * 100);
        return TextLookup.Format(PerformanceText.Interrupted, LongestSilenceSeconds);
    }
}

/// <summary>
/// Judges the continuity of a video stream from the times of its frames (those written
/// by the source in the RTP packets) and from the instant at which each one arrives. Only computation.
///
/// It is the method that found a real defect on a channel of the test system: the recorder
/// delivered that channel at 66% of real time and every 13 seconds jumped ahead by 4, without
/// the image showing anything strange.
/// </summary>
public sealed class ContinuityAnalyzer
{
    /// <summary>Unit of the RTP times for video.</summary>
    public const double ClockRate = 90000.0;
    /// <summary>
    /// Minimum step between two frames to speak of a jump. Even at 5 frames per second
    /// the normal step is 0.2 s; in addition at least four times the usual step is required.
    /// </summary>
    public const double MinJumpSeconds = 0.5;

    private readonly List<(uint Timestamp, double Arrival)> _frames = new();

    public int FrameCount => _frames.Count;

    public void AddFrame(uint rtpTimestamp, double arrivalSeconds) => _frames.Add((rtpTimestamp, arrivalSeconds));

    public ContinuityResult Build()
    {
        if (_frames.Count < 3)
            return ContinuityResult.Failed(PerformanceText.NoFramesArrived);

        // Steps between consecutive frames: the signed 32-bit difference survives the counter wrap-around
        var steps = new double[_frames.Count - 1];
        for (int i = 1; i < _frames.Count; i++)
            steps[i - 1] = unchecked((int)(_frames[i].Timestamp - _frames[i - 1].Timestamp)) / ClockRate;

        var ordinary = steps.Where(s => s > 0 && s < MinJumpSeconds).OrderBy(s => s).ToList();
        double usual = ordinary.Count > 0 ? ordinary[ordinary.Count / 2] : 0.04;
        double threshold = Math.Max(MinJumpSeconds, usual * 4);

        var jumps = new List<ContinuityJump>();
        double delivered = 0, missing = 0, longestSilence = 0;
        double start = _frames[0].Arrival;
        for (int i = 0; i < steps.Length; i++)
        {
            double at = _frames[i + 1].Arrival - start;
            longestSilence = Math.Max(longestSilence, _frames[i + 1].Arrival - _frames[i].Arrival);
            if (steps[i] > threshold)
            {
                jumps.Add(new ContinuityJump(at, steps[i] - usual));
                missing += steps[i] - usual;
                delivered += usual;
            }
            else if (steps[i] < 0)
            {
                // Times that go backwards: the stream restarted at the source
                jumps.Add(new ContinuityJump(at, 0));
                delivered += usual;
            }
            else
            {
                delivered += steps[i];
            }
        }

        double wall = _frames[^1].Arrival - start;
        if (wall <= 0)
            return ContinuityResult.Failed(PerformanceText.IntervalTooShort);

        return new ContinuityResult(true, null, _frames.Count, wall, (_frames.Count - 1) / wall,
            delivered / wall, jumps, missing, longestSilence);
    }
}

/// <summary>
/// Summary, in plain words, of how the checked streams arrived: title, what was seen
/// and what to try. It speaks only of the stretch between this PC and the source.
/// </summary>
public sealed record ContinuitySummary(bool AllComplete, string Headline, IReadOnlyList<string> Findings, IReadOnlyList<string> Suggestions)
{
    public static ContinuitySummary Build(IReadOnlyList<(string Name, ContinuityResult Result)> streams)
    {
        var measured = streams.Where(s => s.Result.Measured).ToList();
        var incomplete = measured.Where(s => !s.Result.IsComplete).ToList();
        int notChecked = streams.Count - measured.Count;
        var findings = new List<string>();
        var suggestions = new List<string>();

        if (measured.Count == 0)
        {
            findings.Add(PerformanceText.ArrivalNotChecked);
            return new ContinuitySummary(false, PerformanceText.HeadlineNotChecked, findings, suggestions);
        }

        string headline;
        if (incomplete.Count == 0)
        {
            headline = PerformanceText.HeadlineAllComplete;
            findings.Add(TextLookup.FormatCount(measured.Count, PerformanceText.AllCompleteFindingOne, PerformanceText.AllCompleteFindingMany));
        }
        else
        {
            headline = incomplete.Count == 1
                ? TextLookup.Format(PerformanceText.HeadlineOneIncomplete, measured.Count)
                : TextLookup.Format(PerformanceText.HeadlineSomeIncomplete, incomplete.Count, measured.Count);
            foreach (var (name, result) in incomplete)
                findings.Add(TextLookup.Format(PerformanceText.IncompleteStream, name, result.Describe()));
            findings.Add(PerformanceText.UpstreamFault);
            suggestions.Add(PerformanceText.SuggestRestartCamera);
        }

        if (notChecked > 0)
            findings.Add(TextLookup.FormatCount(notChecked, PerformanceText.StreamsNotCheckedOne, PerformanceText.StreamsNotCheckedMany));

        return new ContinuitySummary(incomplete.Count == 0, headline, findings, suggestions);
    }
}

/// <summary>
/// Opens for a few seconds one more RTSP session on the same address that a tile
/// is playing and reads only the times of the frames: it is the check "at the point where it
/// can be measured" for the stretch between this PC and the source. One session, always closed with
/// TEARDOWN; read only.
/// </summary>
public static class StreamContinuityProbe
{
    private const int ConnectTimeoutMs = 5000;
    private const int ResponseTimeoutMs = 5000;
    private const int TeardownQuietMs = 250;
    private const int TeardownTimeoutMs = 2000;

    /// <param name="url">Full RTSP address, with the credentials in the form rtsp://user:password@host.</param>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1502:Avoid excessive complexity", Justification = "Counted debt: method with too many branches, to be split")]
    public static ContinuityResult Run(string url, double seconds, CancellationToken token)
    {
        Uri uri;
        try { uri = new Uri(url); }
        catch (UriFormatException) { return ContinuityResult.Failed(PerformanceText.ProbeInvalidAddress); }

        var userInfo = Uri.UnescapeDataString(uri.UserInfo);
        string auth = "Authorization: Basic " + Convert.ToBase64String(
            Encoding.UTF8.GetBytes(userInfo.Contains(':', StringComparison.Ordinal) ? userInfo : userInfo + ":"));
        string requestUrl = RtspText.StripCredentials(url);

        var analyzer = new ContinuityAnalyzer();
        string? session = null;
        NetworkStream? stream = null;
        int cseq = 0;
        using var client = new TcpClient { ReceiveBufferSize = 1 << 20 };

        void Send(string method, string target, string extra = "")
        {
            cseq++;
            var text = $"{method} {target} RTSP/1.0\r\nCSeq: {cseq}\r\n{auth}\r\n" +
                       (session != null ? $"Session: {session}\r\n" : string.Empty) + extra + "\r\n";
            var bytes = Encoding.ASCII.GetBytes(text);
            stream!.Write(bytes, 0, bytes.Length);
        }

        try
        {
            if (!TcpConnect.TryOpen(client, uri.Host, uri.Port > 0 ? uri.Port : 554, ConnectTimeoutMs, token))
                return ContinuityResult.Failed(PerformanceText.ProbeNoAnswer);
            stream = client.GetStream();
            stream.ReadTimeout = ResponseTimeoutMs;
            stream.WriteTimeout = ResponseTimeoutMs;
            var reader = new RtspInterleavedReader(stream);

            Send("DESCRIBE", requestUrl, "Accept: application/sdp\r\n");
            var describe = reader.ReadResponse();
            if (!describe.StartsWith("RTSP/1.0 200", StringComparison.Ordinal))
                return ContinuityResult.Failed(TextLookup.Format(PerformanceText.ProbeRefused, RtspText.FirstLine(describe)));

            var baseMatch = Regex.Match(describe, @"Content-Base:\s*(\S+)", RegexOptions.IgnoreCase);
            var controlMatch = Regex.Match(describe, @"^m=video.*?^a=control:(\S+)", RegexOptions.Multiline | RegexOptions.Singleline);
            var baseUrl = baseMatch.Success ? baseMatch.Groups[1].Value : requestUrl;
            var control = controlMatch.Success ? controlMatch.Groups[1].Value : string.Empty;
            var trackUrl = control.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase) ? control
                : control.Length == 0 ? requestUrl
                : baseUrl.TrimEnd('/') + "/" + control;

            Send("SETUP", trackUrl, "Transport: RTP/AVP/TCP;unicast;interleaved=0-1\r\n");
            var setup = reader.ReadResponse();
            if (!setup.StartsWith("RTSP/1.0 200", StringComparison.Ordinal))
                return ContinuityResult.Failed(TextLookup.Format(PerformanceText.ProbeNotOpened, RtspText.FirstLine(setup)));
            var sm = Regex.Match(setup, @"Session:\s*([^\r\n;]+)");
            if (!sm.Success) return ContinuityResult.Failed(PerformanceText.ProbeIncompleteAnswer);
            session = sm.Groups[1].Value.Trim();

            Send("PLAY", requestUrl);
            var play = reader.ReadResponse();
            if (!play.StartsWith("RTSP/1.0 200", StringComparison.Ordinal))
                return ContinuityResult.Failed(TextLookup.Format(PerformanceText.ProbeNotStarted, RtspText.FirstLine(play)));

            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds && !token.IsCancellationRequested)
            {
                var packet = reader.ReadPacket(out int channel);
                if (packet == null) break;                                   // closed by the source
                // Channel 0 = video. The "marker" bit closes a frame
                if (channel == 0 && packet.Length >= 12 && (packet[1] & 0x80) != 0)
                    analyzer.AddFrame(BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(4, 4)), clock.Elapsed.TotalSeconds);
            }
            return analyzer.Build();
        }
        catch (OperationCanceledException)
        {
            return ContinuityResult.Failed(PerformanceText.ProbeCancelled);
        }
        catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or AggregateException)
        {
            // If something has already arrived, that is worth more than the error message
            return analyzer.FrameCount >= 3 ? analyzer.Build() : ContinuityResult.Failed(PerformanceText.ProbeConnectionLost);
        }
        finally
        {
            if (session != null && stream != null)
            {
                try
                {
                    stream.WriteTimeout = TeardownTimeoutMs;
                    Send("TEARDOWN", requestUrl);
                    Drain(stream);
                }
                catch (IOException) { /* the connection may already have dropped */ }
                catch (ObjectDisposedException) { }
            }
            try { client.Client?.Shutdown(SocketShutdown.Both); }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }
    }

    /// <summary>
    /// After the TEARDOWN it reads (discarding) until the source stops sending: closing with
    /// data still arriving, the session can stay counted on the device (see PROTOCOL.md).
    /// </summary>
    private static void Drain(NetworkStream stream)
    {
        var scratch = new byte[65536];
        long deadline = Environment.TickCount64 + TeardownTimeoutMs;
        stream.ReadTimeout = TeardownQuietMs;
        while (Environment.TickCount64 < deadline)
        {
            try
            {
                if (stream.Read(scratch, 0, scratch.Length) <= 0) return;
            }
            catch (IOException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.TimedOut })
            {
                return;
            }
        }
    }
}
