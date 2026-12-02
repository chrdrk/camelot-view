using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace CamelotView.Services;

/// <summary>Un punto in cui il video ricevuto salta in avanti: lì mancano dei fotogrammi.</summary>
public sealed record ContinuityJump(double AtSeconds, double MissingSeconds);

/// <summary>
/// Com'è arrivato un flusso a questo PC in un intervallo di controllo. Dice <b>se</b> il
/// flusso arriva intero, non perché: il difetto, se c'è, sta nella sorgente a cui il
/// programma è collegato o più a monte.
/// </summary>
/// <param name="Pace">Secondi di video consegnati per ogni secondo d'orologio, salti esclusi:
/// 1 = in tempo reale, 0,66 = la sorgente lo manda rallentato.</param>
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
    /// <summary>Sotto questo ritmo la sorgente sta consegnando il video rallentato.</summary>
    public const double MinPace = 0.9;
    /// <summary>Un silenzio più lungo di così fra due fotogrammi è un'interruzione.</summary>
    public const double MaxSilenceSeconds = 1.5;

    public bool IsComplete => Measured && Jumps.Count == 0 && Pace >= MinPace && LongestSilenceSeconds <= MaxSilenceSeconds;

    public static ContinuityResult Failed(string error) =>
        new(false, error, 0, 0, 0, 0, Array.Empty<ContinuityJump>(), 0, 0);

    /// <summary>Descrizione breve per la tabella della prova.</summary>
    public string Describe()
    {
        var culture = CultureInfo.CurrentCulture;
        if (!Measured) return "non controllato";
        if (IsComplete) return "completo";
        if (Jumps.Count > 0)
            return string.Create(culture, $"{Jumps.Count} {(Jumps.Count == 1 ? "salto" : "salti")}, mancano {MissingSeconds:0.#} s");
        if (Pace < MinPace)
            return string.Create(culture, $"rallentato ({Pace * 100:0}%)");
        return string.Create(culture, $"interruzione di {LongestSilenceSeconds:0.#} s");
    }
}

/// <summary>
/// Giudica la continuità di un flusso video dai tempi dei suoi fotogrammi (quelli scritti
/// dalla sorgente nei pacchetti RTP) e dall'istante in cui ciascuno arriva. Solo calcolo.
///
/// È il metodo che ha trovato un difetto vero su un canale dell'impianto di prova: il registratore
/// consegnava quel canale al 66% del tempo reale e ogni 13 secondi saltava avanti di 4, senza
/// che l'immagine mostrasse nulla di strano.
/// </summary>
public sealed class ContinuityAnalyzer
{
    /// <summary>Unità dei tempi RTP per il video.</summary>
    public const double ClockRate = 90000.0;
    /// <summary>
    /// Passo minimo fra due fotogrammi per parlare di salto. Anche a 5 fotogrammi al secondo
    /// il passo normale è 0,2 s; in più si chiede almeno quattro volte il passo abituale.
    /// </summary>
    public const double MinJumpSeconds = 0.5;

    private readonly List<(uint Timestamp, double Arrival)> _frames = new();

    public int FrameCount => _frames.Count;

    public void AddFrame(uint rtpTimestamp, double arrivalSeconds) => _frames.Add((rtpTimestamp, arrivalSeconds));

    public ContinuityResult Build()
    {
        if (_frames.Count < 3)
            return ContinuityResult.Failed("Non sono arrivati fotogrammi");

        // Passi fra fotogrammi consecutivi: la differenza a 32 bit con segno regge il giro del contatore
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
                // Tempi che tornano indietro: il flusso è ripartito alla sorgente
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
            return ContinuityResult.Failed("Intervallo di controllo troppo breve");

        return new ContinuityResult(true, null, _frames.Count, wall, (_frames.Count - 1) / wall,
            delivered / wall, jumps, missing, longestSilence);
    }
}

/// <summary>
/// Riepilogo, in chiaro, di come sono arrivati i flussi controllati: titolo, cosa si è visto
/// e cosa provare. Parla solo del tratto fra questo PC e la sorgente.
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
        var culture = CultureInfo.CurrentCulture;

        if (measured.Count == 0)
        {
            findings.Add("Non è stato possibile controllare come arrivano i flussi: la sorgente non ha aperto le sessioni di controllo.");
            return new ContinuitySummary(false, "Flussi in arrivo: non controllati", findings, suggestions);
        }

        string headline;
        if (incomplete.Count == 0)
        {
            headline = "Flussi in arrivo: tutti completi";
            findings.Add(string.Create(culture, $"I flussi arrivano interi a questo PC: nessun salto e nessun rallentamento su {measured.Count} telecamere."));
        }
        else
        {
            headline = incomplete.Count == 1
                ? string.Create(culture, $"Flussi in arrivo: 1 su {measured.Count} incompleto")
                : string.Create(culture, $"Flussi in arrivo: {incomplete.Count} su {measured.Count} incompleti");
            foreach (var (name, result) in incomplete)
                findings.Add(string.Create(culture, $"«{name}» arriva incompleta a questo PC, {result.Describe()}: al video mancano pezzi già all'arrivo, anche se l'immagine sembra normale."));
            findings.Add("Il difetto è a monte: nella sorgente a cui il programma è collegato (registratore o telecamera) o prima. Questo PC non c'entra, e da qui non si può dire dove nasce.");
            suggestions.Add("Per i flussi incompleti: riavvia la telecamera interessata e ripeti la prova; se il flusso passa dal registratore, l'IP diretto lo salta.");
        }

        if (notChecked > 0)
            findings.Add(string.Create(culture, $"{notChecked} flussi non controllati: la sorgente non ha aperto una sessione in più."));

        return new ContinuitySummary(incomplete.Count == 0, headline, findings, suggestions);
    }
}

/// <summary>
/// Apre per qualche secondo una sessione RTSP in più sullo stesso indirizzo che un riquadro
/// sta riproducendo e legge solo i tempi dei fotogrammi: è il controllo «nel punto dove si
/// può misurare» per il tratto fra questo PC e la sorgente. Una sessione, sempre chiusa con
/// TEARDOWN; sola lettura.
/// </summary>
public static class StreamContinuityProbe
{
    private const int ConnectTimeoutMs = 5000;
    private const int ResponseTimeoutMs = 5000;
    private const int TeardownQuietMs = 250;
    private const int TeardownTimeoutMs = 2000;

    /// <param name="url">Indirizzo RTSP completo, con le credenziali nella forma rtsp://utente:password@host.</param>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1502:Avoid excessive complexity", Justification = "Debito contato: metodo con troppi rami, da spezzare")]
    public static ContinuityResult Run(string url, double seconds, CancellationToken token)
    {
        Uri uri;
        try { uri = new Uri(url); }
        catch (UriFormatException) { return ContinuityResult.Failed("Indirizzo del flusso non valido"); }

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
                return ContinuityResult.Failed("La sorgente non risponde");
            stream = client.GetStream();
            stream.ReadTimeout = ResponseTimeoutMs;
            stream.WriteTimeout = ResponseTimeoutMs;
            var reader = new RtspInterleavedReader(stream);

            Send("DESCRIBE", requestUrl, "Accept: application/sdp\r\n");
            var describe = reader.ReadResponse();
            if (!describe.StartsWith("RTSP/1.0 200", StringComparison.Ordinal))
                return ContinuityResult.Failed("La sorgente ha rifiutato la richiesta: " + RtspText.FirstLine(describe));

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
                return ContinuityResult.Failed("La sorgente non ha aperto il flusso: " + RtspText.FirstLine(setup));
            var sm = Regex.Match(setup, @"Session:\s*([^\r\n;]+)");
            if (!sm.Success) return ContinuityResult.Failed("Risposta della sorgente incompleta");
            session = sm.Groups[1].Value.Trim();

            Send("PLAY", requestUrl);
            var play = reader.ReadResponse();
            if (!play.StartsWith("RTSP/1.0 200", StringComparison.Ordinal))
                return ContinuityResult.Failed("La sorgente non ha avviato il flusso: " + RtspText.FirstLine(play));

            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds && !token.IsCancellationRequested)
            {
                var packet = reader.ReadPacket(out int channel);
                if (packet == null) break;                                   // chiuso dalla sorgente
                // Canale 0 = video. Il bit «marker» chiude un fotogramma
                if (channel == 0 && packet.Length >= 12 && (packet[1] & 0x80) != 0)
                    analyzer.AddFrame(BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(4, 4)), clock.Elapsed.TotalSeconds);
            }
            return analyzer.Build();
        }
        catch (OperationCanceledException)
        {
            return ContinuityResult.Failed("Controllo annullato");
        }
        catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or AggregateException)
        {
            // Se qualcosa è già arrivato, vale più quello che il messaggio d'errore
            return analyzer.FrameCount >= 3 ? analyzer.Build() : ContinuityResult.Failed("Collegamento interrotto");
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
                catch (IOException) { /* il collegamento potrebbe già essere caduto */ }
                catch (ObjectDisposedException) { }
            }
            try { client.Client?.Shutdown(SocketShutdown.Both); }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }
    }

    /// <summary>
    /// Dopo il TEARDOWN legge (scartando) finché la sorgente smette di inviare: chiudendo con
    /// dati ancora in arrivo la sessione può restare contata sul dispositivo (vedi PROTOCOLLO.md).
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
