using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// Sorgente movimento basata sugli eventi nativi dell'NVR.
///
/// Ogni stream RTSP dell'NVR espone, oltre al video, una traccia
/// "application/vnd.onvif.metadata" su cui il motore di motion detection della
/// telecamera pubblica gli eventi (topic ONVIF tns1:VideoSource/MotionAlarm).
/// Questa sorgente apre, per ogni canale, una sessione RTSP che richiede SOLO la
/// traccia metadata (nessun video → footprint minimo, zero decodifica) e traduce
/// gli eventi in <see cref="IMotionSource.MotionStateChanged"/>.
///
/// Dettagli del protocollo (verificati sull'hardware):
///   - autenticazione RTSP Basic (NON Digest), realm vuoto
///   - control della traccia metadata: "?ctype=app106"
///   - trasporto RTP/AVP/TCP interleaved (dati sul canale 0)
///   - timeout sessione 60s → serve keep-alive periodico (GET_PARAMETER)
///   - la traccia trasmette SOLO sulle transizioni di stato (silenzio a riposo)
/// </summary>
public sealed class MetadataMotionSource : IMotionSource
{
    private readonly AppConfig _config;
    private readonly object _lock = new();
    private readonly Dictionary<int, Worker> _workers = new();
    private volatile bool _running;

    // L'NVR/telecamera segnala il movimento con eventi MotionAlarm State=true ripetuti
    // mentre il movimento è attivo, ma NON invia mai un esplicito State=false a fine
    // movimento (verificato sull'hardware). Quindi spegniamo noi per timeout: se non
    // arriva un nuovo "true" entro MotionCooldownMs, consideriamo il movimento finito.
    private const int MotionCooldownMs = 4_000;
    private readonly Dictionary<int, long> _lastMotionTick = new(); // ultimo "true" per canale
    private System.Threading.Timer? _cooldownTimer;

    // Letti per ogni read del socket: tengono i worker reattivi alla cancellazione
    // e permettono il keep-alive senza bloccare indefinitamente sul silenzio
    private const int ReadTimeoutMs = 500;
    private const int KeepAliveIntervalMs = 25_000;   // < timeout sessione (60s)
    private const int TeardownTimeoutMs = 1_000;
    private const int StopJoinTimeoutMs = 4_000;

    public event EventHandler<MotionEventArgs>? MotionStateChanged;

    public MetadataMotionSource(AppConfig config)
    {
        _config = config;
    }

    public void Start(IEnumerable<int> channels)
    {
        lock (_lock)
        {
            if (_running)
            {
                Log.Info("MetadataMotion", "Start ignorato: già in esecuzione");
                return;
            }

            var list = channels.Distinct().ToArray();
            if (list.Length == 0)
            {
                Log.Info("MetadataMotion", "Nessun canale da monitorare");
                return;
            }

            _running = true;
            foreach (var ch in list)
            {
                var worker = new Worker(ch);
                worker.Task = Task.Run(() => ChannelLoop(ch, worker), worker.Cts.Token);
                _workers[ch] = worker;
            }

            // Timer di auto-reset: ogni secondo spegne i canali senza nuovi "true" recenti
            _cooldownTimer = new System.Threading.Timer(OnCooldownTick, null, 1000, 1000);

            Log.Info("MetadataMotion", $"Avviato monitoraggio metadata per {list.Length} canali");
        }
    }

    public void Stop()
    {
        Worker[] workers;
        lock (_lock)
        {
            if (!_running) return;
            _running = false;
            workers = _workers.Values.ToArray();
            _workers.Clear();
            _lastMotionTick.Clear();
        }

        _cooldownTimer?.Dispose();
        _cooldownTimer = null;

        // Segnala la cancellazione: i worker escono dalla read entro ReadTimeoutMs,
        // inviano il TEARDOWN (libera lo slot di connessione sul dispositivo) e terminano.
        foreach (var w in workers)
            w.Cts.Cancel();

        // Attesa limitata: garantisce che le vecchie sessioni siano chiuse prima di
        // un'eventuale nuova Start (evita di raddoppiare le connessioni sull'NVR).
        try
        {
            Task.WaitAll(workers.Where(w => w.Task != null).Select(w => w.Task!).ToArray(), StopJoinTimeoutMs);
        }
        catch (AggregateException)
        {
            // Le eccezioni dei worker (socket chiusi, cancellazione) sono attese
        }

        foreach (var w in workers)
            w.Dispose();

        Log.Info("MetadataMotion", "Monitoraggio fermato");
    }

    /// <summary>
    /// No-op: con la sorgente metadata la sensibilità/zona vive sulla telecamera
    /// (configurabile via ONVIF), non lato applicazione.
    /// </summary>
    public void SetChannelSensitivity(int channel, double sensitivity) { }

    public void Dispose()
    {
        Stop();
    }

    // ---- Worker per-canale ---------------------------------------------------

    private sealed class Worker : IDisposable
    {
        public readonly int Channel;
        public readonly CancellationTokenSource Cts = new();
        public Task? Task;
        public Worker(int channel) => Channel = channel;
        public void Dispose() => Cts.Dispose();
    }

    /// <summary>
    /// Ciclo di vita della sessione metadata di un canale, con riconnessione
    /// a backoff progressivo finché non viene richiesta la cancellazione.
    /// </summary>
    private void ChannelLoop(int channel, Worker worker)
    {
        var token = worker.Cts.Token;
        int attempt = 0;

        while (!token.IsCancellationRequested)
        {
            try
            {
                RunSession(channel, token);
                attempt = 0; // sessione terminata normalmente (cancellazione)
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) break;
                attempt++;
                int delay = attempt switch { 1 => 5, 2 => 15, 3 => 30, _ => 60 };
                Log.Warning("MetadataMotion", $"CH{channel}: sessione caduta ({ex.GetType().Name}), " +
                                  $"riconnessione tra {delay}s (tentativo {attempt})");
                WaitCancelable(delay * 1000, token);
            }
        }
    }

    private static void WaitCancelable(int ms, CancellationToken token)
    {
        try { token.WaitHandle.WaitOne(ms); } catch (ObjectDisposedException) { }
    }

    /// <summary>
    /// Apre la sessione (DESCRIBE/SETUP/PLAY), legge la traccia metadata fino a
    /// cancellazione o errore, e in ogni caso invia il TEARDOWN.
    /// </summary>
    private void RunSession(int channel, CancellationToken token)
    {
        var baseUrl = RtspText.StripCredentials(_config.GetRtspUrl(channel, StreamQuality.MainStream));
        var setupUrl = baseUrl + "?ctype=app106";
        var authHeader = "Authorization: Basic " +
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_config.Nvr.Username}:{_config.Nvr.Password}"));

        // NVR, oppure la telecamera stessa se il canale ha il collegamento diretto
        var source = _config.ResolveSource(channel);
        var host = source.Host;
        var port = source.Port;

        using var client = new TcpClient();
        if (!TcpConnect.TryOpen(client, host, port, 5000, token))
            throw new TimeoutException("Connessione RTSP non riuscita");

        using var stream = client.GetStream();
        stream.ReadTimeout = ReadTimeoutMs;
        int cseq = 0;
        string? session = null;

        // Buffer condiviso per l'intera sessione: ReadRtspResponse consuma dal fronte
        // solo la risposta RTSP e lascia eventuali byte già letti (es. i primi frame
        // interleaved arrivati nello stesso segmento TCP del 200 OK del PLAY), che
        // ReadLoop continuerà a processare → nessun evento perso al confine
        var sessionBuffer = new List<byte>(8192);

        void Send(string method, string url, string extra = "")
        {
            cseq++;
            var req = $"{method} {url} RTSP/1.0\r\nCSeq: {cseq}\r\n{authHeader}\r\n{extra}\r\n";
            var bytes = Encoding.ASCII.GetBytes(req);
            stream.Write(bytes, 0, bytes.Length);
        }

        // --- DESCRIBE: alcuni server lo esigono prima del SETUP ---
        Send("DESCRIBE", baseUrl, "Accept: application/sdp\r\n");
        var describe = ReadRtspResponse(stream, sessionBuffer, token);
        if (!describe.StartsWith("RTSP/1.0 200", StringComparison.Ordinal))
            throw new InvalidOperationException($"DESCRIBE: {RtspText.FirstLine(describe)}");

        // --- SETUP della sola traccia metadata, interleaved sul canale 0/1 ---
        Send("SETUP", setupUrl, "Transport: RTP/AVP/TCP;unicast;interleaved=0-1\r\n");
        var setup = ReadRtspResponse(stream, sessionBuffer, token);
        if (!setup.StartsWith("RTSP/1.0 200", StringComparison.Ordinal))
            throw new InvalidOperationException($"SETUP: {RtspText.FirstLine(setup)}");
        var sm = Regex.Match(setup, @"Session:\s*([^\r\n;]+)");
        if (!sm.Success)
            throw new InvalidOperationException("SETUP senza Session header");
        session = sm.Groups[1].Value.Trim();

        // --- PLAY ---
        Send("PLAY", baseUrl, $"Session: {session}\r\n");
        var play = ReadRtspResponse(stream, sessionBuffer, token);
        if (!play.StartsWith("RTSP/1.0 200", StringComparison.Ordinal))
            throw new InvalidOperationException($"PLAY: {RtspText.FirstLine(play)}");

        Log.Info("MetadataMotion", $"CH{channel}: sessione metadata attiva su {(source.IsDirect ? "telecamera" : "NVR")} {host} (assumo nessun movimento all'avvio)");

        try
        {
            ReadLoop(channel, stream, sessionBuffer, () => Send("GET_PARAMETER", baseUrl, $"Session: {session}\r\n"), token);
        }
        finally
        {
            // TEARDOWN best-effort: libera subito lo slot di connessione sul dispositivo
            if (session != null)
            {
                try
                {
                    stream.WriteTimeout = TeardownTimeoutMs;
                    Send("TEARDOWN", baseUrl, $"Session: {session}\r\n");
                }
                catch (Exception ex) when (ExpectedFailures.IsNetwork(ex)) { /* il socket potrebbe già essere caduto */ }
            }
            // Se questo canale era segnato "in movimento", lo azzeriamo: la
            // chiusura della sessione non deve lasciare il bordo rosso bloccato.
            RaiseIfChanged(channel, false);
        }
    }

    // ---- Lettura e demux RTSP/RTP-interleaved --------------------------------

    private readonly Dictionary<int, bool> _lastState = new();

    /// <summary>
    /// Legge dal socket il flusso misto di frame RTP interleaved (prefisso '$')
    /// e risposte RTSP (alle keep-alive), estraendo gli eventi di movimento.
    /// </summary>
    private void ReadLoop(int channel, NetworkStream stream, List<byte> buffer, Action sendKeepAlive, CancellationToken token)
    {
        var tmp = new byte[8192];
        var xml = new StringBuilder();
        var lastKeepAlive = Environment.TickCount64;

        // Processa subito eventuali frame già nel buffer (arrivati col 200 OK del PLAY)
        DrainBuffer(channel, buffer, xml);

        while (!token.IsCancellationRequested)
        {
            // Keep-alive periodico (la sessione scade dopo 60s di silenzio)
            if (Environment.TickCount64 - lastKeepAlive >= KeepAliveIntervalMs)
            {
                sendKeepAlive();
                lastKeepAlive = Environment.TickCount64;
            }

            int read;
            try
            {
                read = stream.Read(tmp, 0, tmp.Length);
            }
            catch (IOException)
            {
                // Timeout di lettura: nessun dato (normale a riposo) → continua il ciclo
                continue;
            }
            if (read == 0)
                throw new IOException("Connessione chiusa dal server");

            for (int i = 0; i < read; i++) buffer.Add(tmp[i]);
            DrainBuffer(channel, buffer, xml);
        }

        token.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Passa i byte arrivati a <see cref="MotionMetadataParser"/> e applica gli eventi trovati.
    /// L'evento è attribuito al canale della SESSIONE, non al VideoSourceToken contenuto nel
    /// documento, perché la sessione RTSP è già specifica del canale.
    /// </summary>
    private void DrainBuffer(int channel, List<byte> buffer, StringBuilder xml)
    {
        var states = new List<bool>();
        MotionMetadataParser.Drain(buffer, xml, states);

        foreach (var isMotion in states)
        {
            // Ogni "true" rinnova il movimento; il timer di cooldown lo spegnerà quando
            // gli eventi smettono di arrivare (l'NVR non manda un "false" esplicito)
            if (isMotion)
            {
                lock (_lock) { _lastMotionTick[channel] = Environment.TickCount64; }
            }

            RaiseIfChanged(channel, isMotion);
        }
    }

    /// <summary>
    /// Spegne i canali per cui non arrivano nuovi eventi "true" da più di
    /// MotionCooldownMs: è il nostro "fine movimento", dato che l'NVR non lo segnala.
    /// </summary>
    private void OnCooldownTick(object? state)
    {
        if (!_running) return;

        var now = Environment.TickCount64;
        List<int> toClear = new();
        lock (_lock)
        {
            foreach (var kvp in _lastMotionTick)
            {
                if (_lastState.GetValueOrDefault(kvp.Key) && now - kvp.Value > MotionCooldownMs)
                    toClear.Add(kvp.Key);
            }
        }

        // Notifica fuori dal lock (RaiseIfChanged riprende il lock internamente)
        foreach (var ch in toClear)
            RaiseIfChanged(ch, false);
    }

    /// <summary>
    /// Solleva MotionStateChanged solo se lo stato del canale è cambiato davvero,
    /// e solo se la sorgente è ancora attiva (evita eventi dopo Stop()).
    /// </summary>
    private void RaiseIfChanged(int channel, bool isMotion)
    {
        lock (_lock)
        {
            if (_lastState.TryGetValue(channel, out var prev) && prev == isMotion)
                return;
            _lastState[channel] = isMotion;
        }

        if (!_running && isMotion) return; // non riaccendere il motion dopo lo stop

        Log.Info("MetadataMotion", $"CH{channel}: motion={(isMotion ? "ON" : "OFF")}");
        MotionStateChanged?.Invoke(this, new MotionEventArgs(channel, isMotion));
    }

    // ---- Helper di rete/parsing ----------------------------------------------

    /// <summary>
    /// Legge una risposta RTSP completa (headers + eventuale body) prima dell'inizio
    /// del flusso interleaved. Consuma dal fronte del buffer condiviso SOLO la risposta,
    /// lasciando eventuali byte successivi (frame interleaved) per ReadLoop.
    /// </summary>
    private static string ReadRtspResponse(NetworkStream stream, List<byte> buffer, CancellationToken token)
    {
        var tmp = new byte[2048];
        int deadline = Environment.TickCount + 5000;

        while (Environment.TickCount < deadline)
        {
            token.ThrowIfCancellationRequested();

            // Prova a estrarre una risposta completa da quanto già presente nel buffer
            int headerEnd = MotionMetadataParser.IndexOfCrlfCrlf(buffer);
            if (headerEnd >= 0)
            {
                var header = Encoding.ASCII.GetString(buffer.GetRange(0, headerEnd).ToArray());
                int contentLength = MotionMetadataParser.ParseContentLength(header);
                long total = (long)headerEnd + 4 + contentLength;
                if (buffer.Count >= total)
                {
                    var resp = Encoding.ASCII.GetString(buffer.GetRange(0, (int)total).ToArray());
                    buffer.RemoveRange(0, (int)total);
                    return resp;
                }
            }

            int read;
            try { read = stream.Read(tmp, 0, tmp.Length); }
            catch (IOException) { continue; } // timeout breve: riprova entro la deadline
            if (read == 0) break;
            for (int i = 0; i < read; i++) buffer.Add(tmp[i]);
        }

        // Deadline scaduta: ritorna quanto raccolto (il chiamante fallirà il check 200 e riconnetterà)
        return Encoding.ASCII.GetString(buffer.ToArray());
    }
}
