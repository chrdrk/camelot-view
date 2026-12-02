using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>Com'è andata la richiesta di descrizione di un flusso video.</summary>
public enum VideoCheckOutcome
{
    /// <summary>Il dispositivo descrive un flusso video a quell'indirizzo.</summary>
    Ok,

    /// <summary>La porta RTSP non risponde.</summary>
    Unreachable,

    /// <summary>Nome utente o password rifiutati.</summary>
    WrongCredentials,

    /// <summary>Il dispositivo non ha niente a quell'indirizzo: il modello di indirizzo non è il suo.</summary>
    WrongAddress,

    /// <summary>Chiede un tipo di accesso che questa prova non usa (il lettore video invece sì).</summary>
    OtherAuthentication,

    /// <summary>Risposta che non si sa interpretare.</summary>
    Unexpected
}

/// <summary>Cosa dichiara il dispositivo per un indirizzo video.</summary>
public sealed record VideoCheck(VideoCheckOutcome Outcome, string Codec = "", bool HasAudio = false, bool HasMotionEvents = false, string Detail = "")
{
    public bool Answers => Outcome == VideoCheckOutcome.Ok;
}

/// <summary>
/// Verifica del collegamento video prima di usarlo: chiede al dispositivo la descrizione del
/// flusso (RTSP DESCRIBE) e dice se l'indirizzo è giusto e che tracce ci sono. Serve alle prove
/// di connessione, così chi configura sa subito se il modello di indirizzo scelto è quello del
/// suo dispositivo, invece di scoprirlo dai riquadri neri.
///
/// È una richiesta sola e non apre una sessione sul dispositivo (la sessione nasce con SETUP):
/// non c'è niente da chiudere e non occupa uno dei pochi posti disponibili.
/// </summary>
public static partial class VideoConnectionCheck
{
    private const int TimeoutMs = 4000;

    [GeneratedRegex(@"^m=video[^\n]*\n(?:(?!m=)[^\n]*\n)*?a=rtpmap:\d+\s+([A-Za-z0-9.\-]+)/", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex VideoCodecPattern();

    /// <summary>Interpreta la risposta del dispositivo a un DESCRIBE. Solo testo, nessuna rete.</summary>
    public static VideoCheck ParseDescribeResponse(string response)
    {
        var firstLine = response.Split('\n')[0].Trim();
        var parts = firstLine.Split(' ', 3);
        if (parts.Length < 2 || !parts[0].StartsWith("RTSP/", StringComparison.OrdinalIgnoreCase))
            return new VideoCheck(VideoCheckOutcome.Unexpected, Detail: "la porta non parla RTSP");

        switch (parts[1])
        {
            case "200":
                var text = response.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
                if (!text.Contains("\nm=video", StringComparison.Ordinal))
                    return new VideoCheck(VideoCheckOutcome.Unexpected, Detail: "risponde, ma senza una traccia video");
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
                return new VideoCheck(VideoCheckOutcome.Unexpected, Detail: $"risposta «{firstLine}»");
        }
    }

    /// <summary>Chiede al dispositivo la descrizione del flusso a quell'indirizzo (rtsp://utente:password@host…).</summary>
    public static VideoCheck Describe(string url, CancellationToken token)
    {
        Uri uri;
        try { uri = new Uri(url); }
        catch (UriFormatException) { return new VideoCheck(VideoCheckOutcome.Unexpected, Detail: "indirizzo non valido"); }
        if (string.IsNullOrEmpty(uri.Host)) return new VideoCheck(VideoCheckOutcome.Unexpected, Detail: "indirizzo non valido");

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

    /// <summary>Intestazioni più corpo, se dichiarato. Si ferma a 64 kB: una descrizione è molto più corta.</summary>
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

    /// <summary>La frase per l'utente, dai due esiti (flusso principale e secondario) di un canale.</summary>
    public static string Summarize(int channel, VideoCheck main, VideoCheck sub)
    {
        if (!main.Answers)
            return $"Video del canale {channel}: non risponde, {Reason(main)}.";

        var codec = main.Codec.Length > 0 ? $" ({main.Codec})" : string.Empty;
        var secondary = sub.Answers ? " e anche il secondario" : $"; il secondario no, {Reason(sub)}";
        var motion = main.HasMotionEvents
            ? "presenti"
            : "non dichiarati (resta il rilevamento sull'immagine)";
        return $"Video del canale {channel}: il flusso principale risponde{codec}{secondary}. " +
               $"Eventi di movimento: {motion}. Audio: {(main.HasAudio ? "presente" : "assente")}.";
    }

    private static string Reason(VideoCheck check) => check.Outcome switch
    {
        VideoCheckOutcome.Unreachable => "la porta RTSP non è raggiungibile",
        VideoCheckOutcome.WrongCredentials => "nome utente o password rifiutati",
        VideoCheckOutcome.WrongAddress => "il dispositivo non riconosce questo indirizzo: prova un'altra marca nell'elenco",
        VideoCheckOutcome.OtherAuthentication => "il dispositivo chiede un tipo di accesso che questa prova non usa (il video potrebbe funzionare lo stesso)",
        _ => check.Detail.Length > 0 ? check.Detail : "risposta non riconosciuta"
    };

    /// <summary>
    /// Verifica i due flussi di un canale con le impostazioni date (indirizzo, porta, credenziali
    /// e modelli di indirizzo) e ritorna la frase per l'utente.
    /// </summary>
    public static Task<string> CheckAsync(AppConfig settings, int channel, CancellationToken token) => Task.Run(() =>
    {
        var main = Describe(settings.GetRtspUrl(channel, StreamQuality.MainStream), token);
        // Se il principale non risponde per rete o credenziali, il secondario direbbe lo stesso
        var sub = main.Outcome is VideoCheckOutcome.Unreachable or VideoCheckOutcome.WrongCredentials
            ? main
            : Describe(settings.GetRtspUrl(channel, StreamQuality.SubStream), token);
        Log.Info("VideoCheck", $"CH{channel}: principale {main.Outcome} {main.Codec}, secondario {sub.Outcome}, " +
                          $"movimento {main.HasMotionEvents}, audio {main.HasAudio}");
        return Summarize(channel, main, sub);
    }, token);
}
