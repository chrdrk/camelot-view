using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using CamelotView.Localization;
using LibVLCSharp.Shared;

namespace CamelotView.Services;

/// <summary>
/// Una sessione RTSP sul path <c>recording_comb</c>: scarica la registrazione nel
/// contenitore AntsComb (che il registratore invia senza limite di velocità), ne
/// estrae l'H.264 e lo offre a LibVLC come sorgente (<see cref="Input"/>), impacchettato
/// in MPEG-TS con il tempo vero di ogni fotogramma.
///
/// Il ritmo lo decide chi legge: LibVLC prende i dati alla velocità a cui li
/// riproduce (x2, x4, x8…); quando la coda interna è piena questa classe smette di
/// leggere dal socket e il TCP rallenta il registratore. Non serve quindi nessun
/// comando di velocità verso il dispositivo, che comunque li ignora.
///
/// Una sessione = una connessione RTSP sul dispositivo: va sempre chiusa con
/// <see cref="Dispose"/>, che invia il TEARDOWN.
/// </summary>
public sealed class FastPlaybackSession : IDisposable
{
    private const int MaxQueuedBytes = 6 * 1024 * 1024;   // circa 12 s di flusso principale a x1
    private const int ConnectTimeoutMs = 4000;
    private const int ResponseTimeoutMs = 5000;
    private const int IdleEndMs = 5000;                    // silenzio del registratore = fine dei dati
    private const uint DuplicateWindow = 2000;             // fotogrammi all'indietro considerati ripetizione
    private const int PollMs = 400;                       // ogni quanto il thread di rete ricontrolla la chiusura
    private const int KeepAliveMs = 25000;
    private const int TeardownTimeoutMs = 1500;
    private const int TeardownQuietMs = 250;               // silenzio dopo il TEARDOWN che vale come «sessione chiusa»

    private readonly string _requestUrl;      // senza credenziali
    private readonly string _authHeader;
    private readonly string _host;
    private readonly int _port;
    private readonly DateTime _stopTime;

    private readonly object _lock = new();
    private readonly Queue<AntsCombFrame> _queue = new();
    private int _queuedBytes;
    private AntsCombFrame _current;           // fotogramma che LibVLC sta leggendo
    private int _currentOffset;
    private bool _hasCurrent;
    private bool _completed;                  // il registratore ha finito (o la sessione è caduta)
    private bool _aborted;                    // chi legge non vuole più dati
    private DateTime? _lastPulledTime;
    private long _bytesPulled;
    private int _framesSeen;

    // Impacchettamento in TS: il PTS è il timestamp a 90 kHz del registratore, riportato a
    // partire da PtsOrigin sul primo fotogramma
    private const long PtsOrigin = 180000;
    private readonly H264TsMuxer _muxer = new();
    private uint _firstTs;
    private long _lastPts = -1;
    private DateTime? _firstFrameTime;

    private readonly CancellationTokenSource _cts = new();
    private Thread? _thread;
    private TcpClient? _client;
    private bool _disposed;

    /// <summary>Sorgente da passare a <c>new Media(libVLC, session.Input, …)</c>.</summary>
    public MediaInput Input { get; }

    /// <summary>Errore che ha chiuso la sessione, se c'è stato.</summary>
    public string? Error { get; private set; }

    /// <summary>True finché la connessione con il registratore è in piedi.</summary>
    public bool IsConnected { get; private set; }

    /// <summary>Byte di H.264 estratti finora (per il log).</summary>
    public long TotalBytes { get; private set; }

    /// <param name="url">URL <c>recording_comb</c> completo, con le credenziali nella forma rtsp://utente:password@host.</param>
    /// <param name="stopTime">Fine dell'intervallo richiesto (ora locale del registratore).</param>
    public FastPlaybackSession(string url, DateTime stopTime)
    {
        var uri = new Uri(url);
        _host = uri.Host;
        _port = uri.Port > 0 ? uri.Port : 554;
        _stopTime = stopTime;
        var userInfo = Uri.UnescapeDataString(uri.UserInfo);
        _authHeader = "Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(userInfo.Contains(':', StringComparison.Ordinal) ? userInfo : userInfo + ":"));
        _requestUrl = RtspText.StripCredentials(url);
        Input = new QueueInput(this);
    }

    /// <summary>
    /// Istante di registrazione del primo fotogramma della sessione: è il punto zero dei
    /// tempi dati a LibVLC, quindi «posizione = questo istante + tempo riportato dal player».
    /// </summary>
    public DateTime? FirstFrameTime
    {
        get { lock (_lock) return _firstFrameTime; }
    }

    /// <summary>Istante di registrazione dell'ultimo fotogramma consegnato a LibVLC.</summary>
    public DateTime? LastPulledTime
    {
        get { lock (_lock) return _lastPulledTime; }
    }

    /// <summary>Apre la connessione in un thread dedicato. Gli errori finiscono in <see cref="Error"/>.</summary>
    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "FastPlayback" };
        _thread.Start();
    }

    /// <summary>
    /// Aspetta il primo fotogramma. Ritorna false se la sessione non parte entro il tempo dato
    /// (il motivo, se noto, è in <see cref="Error"/>).
    /// </summary>
    public bool WaitForFirstFrame(int timeoutMs)
    {
        lock (_lock)
        {
            int deadline = Environment.TickCount + timeoutMs;
            while (_framesSeen == 0 && !_completed && !_aborted)
            {
                int left = deadline - Environment.TickCount;
                if (left <= 0) break;
                Monitor.Wait(_lock, left);
            }
            return _framesSeen > 0;
        }
    }

    /// <summary>
    /// Sblocca subito chi sta leggendo (LibVLC riceve fine flusso). Va chiamato PRIMA di
    /// fermare il player: una lettura bloccata impedirebbe a LibVLC di fermarsi.
    /// </summary>
    public void Abort()
    {
        lock (_lock)
        {
            _aborted = true;
            Monitor.PulseAll(_lock);
        }
    }

    /// <summary>
    /// Chiude la connessione con il registratore (TEARDOWN) lasciando a LibVLC ciò che
    /// è già in coda: serve per le pause lunghe, per non tenere occupata una sessione.
    /// </summary>
    public void CloseNetwork()
    {
        try { _cts.Cancel(); } catch (ObjectDisposedException) { }
        lock (_lock) Monitor.PulseAll(_lock);
        _thread?.Join(TeardownTimeoutMs + 1500);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Abort();
        CloseNetwork();
        try { _client?.Dispose(); } catch (IOException) { }
        _cts.Dispose();
        Input.Dispose();
    }

    // ---- thread di rete -----------------------------------------------------------

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1502:Avoid excessive complexity", Justification = "Debito contato: metodo con troppi rami, da spezzare")]
    private void Run()
    {
        string? session = null;
        NetworkStream? stream = null;
        int cseq = 0;

        void Send(string method, string url, string extra = "")
        {
            cseq++;
            var text = $"{method} {url} RTSP/1.0\r\nCSeq: {cseq}\r\n{_authHeader}\r\n" +
                       (session != null ? $"Session: {session}\r\n" : string.Empty) + extra + "\r\n";
            var bytes = Encoding.ASCII.GetBytes(text);
            stream!.Write(bytes, 0, bytes.Length);
        }

        try
        {
            var token = _cts.Token;
            _client = new TcpClient { ReceiveBufferSize = 1 << 20 };
            if (!TcpConnect.TryOpen(_client, _host, _port, ConnectTimeoutMs, token))
                throw new TimeoutException(RecordingsText.RtspConnectionFailed);
            stream = _client.GetStream();
            stream.ReadTimeout = ResponseTimeoutMs;
            stream.WriteTimeout = ResponseTimeoutMs;

            var reader = new RtspInterleavedReader(stream);

            Send("DESCRIBE", _requestUrl, "Accept: application/sdp\r\n");
            var describe = reader.ReadResponse();
            if (!describe.StartsWith("RTSP/1.0 200", StringComparison.Ordinal))
                throw new InvalidOperationException($"DESCRIBE: {RtspText.FirstLine(describe)}");
            if (!describe.Contains("AntsComb", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(RecordingsText.AntsCombNotOffered);

            var baseMatch = Regex.Match(describe, @"Content-Base:\s*(\S+)", RegexOptions.IgnoreCase);
            var controlMatch = Regex.Match(describe, @"^m=video.*?^a=control:(\S+)", RegexOptions.Multiline | RegexOptions.Singleline);
            var baseUrl = baseMatch.Success ? baseMatch.Groups[1].Value : _requestUrl;
            var control = controlMatch.Success ? controlMatch.Groups[1].Value : string.Empty;
            var trackUrl = control.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase) ? control
                : control.Length == 0 ? _requestUrl
                : baseUrl.TrimEnd('/') + "/" + control;

            Send("SETUP", trackUrl, "Transport: RTP/AVP/TCP;unicast;interleaved=0-1\r\n");
            var setup = reader.ReadResponse();
            if (!setup.StartsWith("RTSP/1.0 200", StringComparison.Ordinal))
                throw new InvalidOperationException($"SETUP: {RtspText.FirstLine(setup)}");
            var sm = Regex.Match(setup, @"Session:\s*([^\r\n;]+)");
            if (!sm.Success) throw new InvalidOperationException(RecordingsText.SetupWithoutSession);
            session = sm.Groups[1].Value.Trim();

            // Niente «Range: npt=0-»: su questo path il registratore lo tratta come un salto,
            // cioè manda il primo secondo e mezzo, ricomincia da capo e lo rimanda
            Send("PLAY", _requestUrl);
            var play = reader.ReadResponse();
            if (!play.StartsWith("RTSP/1.0 200", StringComparison.Ordinal))
                throw new InvalidOperationException($"PLAY: {RtspText.FirstLine(play)}");

            IsConnected = true;
            Pump(reader, () => Send("GET_PARAMETER", _requestUrl), token);
        }
        catch (OperationCanceledException) { /* chiusura richiesta */ }
        catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or InvalidOperationException or AggregateException)
        {
            if (!_cts.IsCancellationRequested)
            {
                Error = ex is AggregateException agg ? agg.GetBaseException().Message : ex.Message;
                Log.Warning("FastPlayback", $"Sessione interrotta: {Error}");
            }
        }
        finally
        {
            IsConnected = false;
            if (session != null && stream != null)
            {
                // TEARDOWN: libera subito la sessione sul dispositivo
                try
                {
                    stream.WriteTimeout = TeardownTimeoutMs;
                    Send("TEARDOWN", _requestUrl);
                    DrainAfterTeardown(stream);
                }
                catch (IOException) { /* il socket potrebbe già essere caduto */ }
                catch (ObjectDisposedException) { }
            }
            try { _client?.Client.Shutdown(SocketShutdown.Both); }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            try { _client?.Close(); } catch (IOException) { }
            lock (_lock)
            {
                _completed = true;
                Monitor.PulseAll(_lock);
            }
            Log.Info("FastPlayback", $"Sessione chiusa, {TotalBytes / 1024} kB di video");
        }
    }

    /// <summary>
    /// Dopo il TEARDOWN continua a leggere (scartando) finché il registratore smette di
    /// inviare, e solo allora lascia chiudere il collegamento.
    ///
    /// Su questo path il registratore spinge dati alla massima velocità: se si chiude
    /// subito, con dati ancora in arrivo, la chiusura parte come RESET e il TEARDOWN può
    /// non essere mai elaborato. La sessione allora resta contata sul dispositivo fino al
    /// suo timeout (un minuto circa) e, dopo poche riproduzioni chiuse così, il
    /// registratore accetta le nuove sessioni ma non manda più nulla. Osservato
    /// sull'IPNVR116D: 16 sessioni aperte e chiuse in 25 secondi lo hanno bloccato.
    /// </summary>
    private static void DrainAfterTeardown(NetworkStream stream)
    {
        var scratch = new byte[65536];
        long deadline = Environment.TickCount64 + TeardownTimeoutMs;
        stream.ReadTimeout = TeardownQuietMs;
        while (Environment.TickCount64 < deadline)
        {
            try
            {
                if (stream.Read(scratch, 0, scratch.Length) <= 0) return;   // chiuso dal registratore
            }
            catch (IOException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.TimedOut })
            {
                return;                                                      // silenzio: ha smesso di inviare
            }
        }
    }

    /// <summary>Legge i pacchetti, estrae i fotogrammi e li mette in coda finché c'è posto.</summary>
    private void Pump(RtspInterleavedReader reader, Action keepAlive, CancellationToken token)
    {
        var demuxer = new AntsCombDemuxer();
        long lastKeepAlive = Environment.TickCount64;
        long lastData = Environment.TickCount64;
        uint lastNumber = 0;
        bool hasLast = false;
        // Letture brevi: il thread deve accorgersi presto di una chiusura richiesta, per
        // mandare il TEARDOWN lui stesso invece di farsi chiudere il socket sotto i piedi
        reader.Stream.ReadTimeout = PollMs;

        while (!token.IsCancellationRequested)
        {
            byte[]? packet;
            try
            {
                packet = reader.ReadPacket(out int channel);
                if (packet == null) return;                 // connessione chiusa dal registratore
                lastData = Environment.TickCount64;
                if (channel != 0) continue;                 // RTCP
            }
            catch (IOException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.TimedOut })
            {
                // Lo stato del lettore resta valido: un pacchetto arrivato a metà si completa al giro dopo
                if (Environment.TickCount64 - lastData >= IdleEndMs) return;   // il registratore ha finito
                continue;
            }

            demuxer.PushRtpPacket(packet);
            while (demuxer.TryReadFrame(out var frame))
            {
                // Difesa da un flusso che riparte poco più indietro: i fotogrammi già
                // consegnati (stesso numero progressivo) sarebbero un salto all'indietro a schermo
                if (hasLast && frame.Number <= lastNumber && lastNumber - frame.Number < DuplicateWindow)
                    continue;
                lastNumber = frame.Number;
                hasLast = true;
                if (!Enqueue(frame, token)) return;
                if (frame.Time >= _stopTime) return;        // oltre la fine richiesta
            }

            lastData = Environment.TickCount64;             // il tempo passato in coda piena non è silenzio
            if (Environment.TickCount64 - lastKeepAlive > KeepAliveMs)
            {
                keepAlive();
                lastKeepAlive = Environment.TickCount64;
            }
        }
    }

    /// <summary>Accoda un fotogramma, aspettando se la coda è piena. False se la sessione va chiusa.</summary>
    private bool Enqueue(AntsCombFrame frame, CancellationToken token)
    {
        lock (_lock)
        {
            while (_queuedBytes >= MaxQueuedBytes && !_aborted && !token.IsCancellationRequested)
                Monitor.Wait(_lock, 500);
            if (_aborted || token.IsCancellationRequested) return false;

            if (_framesSeen == 0)
            {
                _firstTs = frame.Timestamp90k;
                _firstFrameTime = frame.Time;
            }
            // Differenza a 32 bit con segno: regge il riavvolgimento del contatore. Il PTS non
            // deve mai tornare indietro, altrimenti LibVLC scarta i fotogrammi.
            long pts = PtsOrigin + (int)(frame.Timestamp90k - _firstTs);
            if (pts <= _lastPts) pts = _lastPts + 1;
            _lastPts = pts;
            TotalBytes += frame.Data.Length;
            frame = frame with { Data = _muxer.Mux(frame.Data, pts, frame.IsKeyFrame) };

            _queue.Enqueue(frame);
            _queuedBytes += frame.Data.Length;
            _framesSeen++;
            Monitor.PulseAll(_lock);
            return true;
        }
    }

    /// <summary>Lettura da parte di LibVLC: copia il flusso TS nel suo buffer. 0 = fine flusso.</summary>
    private int Read(IntPtr buffer, int length)
    {
        lock (_lock)
        {
            while (true)
            {
                if (_aborted) return 0;
                if (_hasCurrent || _queue.Count > 0) break;
                if (_completed) return 0;
                Monitor.Wait(_lock, 500);
            }

            if (!_hasCurrent)
            {
                _current = _queue.Dequeue();
                _currentOffset = 0;
                _hasCurrent = true;
            }

            int n = Math.Min(length, _current.Data.Length - _currentOffset);
            Marshal.Copy(_current.Data, _currentOffset, buffer, n);
            _currentOffset += n;
            _bytesPulled += n;
            if (_currentOffset >= _current.Data.Length)
            {
                _queuedBytes -= _current.Data.Length;
                _lastPulledTime = _current.Time;
                _hasCurrent = false;
                _current = default;
                Monitor.PulseAll(_lock);          // c'è di nuovo posto in coda
            }
            return n;
        }
    }

    /// <summary>
    /// Sorgente LibVLC alimentata dalla coda della sessione.
    ///
    /// Si dichiara riposizionabile anche se non lo è: per una sorgente fornita
    /// dall'applicazione LibVLC regola il ritmo di lettura (e accetta pausa e cambio di
    /// velocità) solo se esiste una funzione di riposizionamento; senza, legge tutto alla
    /// massima velocità come farebbe con una diretta. L'unico «salto» accettato è quello
    /// sul punto in cui si è già.
    /// </summary>
    private sealed class QueueInput : MediaInput
    {
        private readonly FastPlaybackSession _owner;

        public QueueInput(FastPlaybackSession owner)
        {
            _owner = owner;
            CanSeek = true;
        }

        public override bool Open(out ulong size)
        {
            size = ulong.MaxValue;      // lunghezza non nota
            return true;
        }

        public override int Read(IntPtr buf, uint len) => _owner.Read(buf, (int)Math.Min(len, int.MaxValue));

        public override bool Seek(ulong offset)
        {
            lock (_owner._lock) return (long)offset == _owner._bytesPulled;
        }

        public override void Close() { }
    }
}
