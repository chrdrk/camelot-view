using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// Motion source based on the NVR's native events.
///
/// Every RTSP stream of the NVR exposes, besides the video, an
/// "application/vnd.onvif.metadata" track on which the camera's motion detection
/// engine publishes the events (ONVIF topic tns1:VideoSource/MotionAlarm).
/// For each channel this source opens an RTSP session that requests ONLY the
/// metadata track (no video → minimal footprint, zero decoding) and translates
/// the events into <see cref="IMotionSource.MotionStateChanged"/>.
///
/// Protocol details (verified on the hardware):
///   - RTSP Basic authentication (NOT Digest), empty realm
///   - control of the metadata track: "?ctype=app106"
///   - RTP/AVP/TCP interleaved transport (data on channel 0)
///   - session timeout 60s → a periodic keep-alive (GET_PARAMETER) is needed
///   - the track transmits ONLY on state transitions (silence at rest)
/// </summary>
public sealed class MetadataMotionSource : IMotionSource
{
    private readonly AppConfig _config;
    private readonly object _lock = new();
    private readonly Dictionary<int, Worker> _workers = new();
    private volatile bool _running;

    // The NVR/camera signals motion with repeated MotionAlarm State=true events
    // while the motion is active, but NEVER sends an explicit State=false at the end
    // of the motion (verified on the hardware). So we turn it off by timeout: if no new
    // "true" arrives within MotionCooldownMs, we consider the motion over.
    private const int MotionCooldownMs = 4_000;
    private readonly Dictionary<int, long> _lastMotionTick = new(); // last "true" per channel
    private System.Threading.Timer? _cooldownTimer;

    // Used for every read of the socket: they keep the workers responsive to cancellation
    // and allow the keep-alive without blocking indefinitely on silence
    private const int ReadTimeoutMs = 500;
    private const int KeepAliveIntervalMs = 25_000;   // < session timeout (60s)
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
                Log.Info("MetadataMotion", "Start ignored: already running");
                return;
            }

            var list = channels.Distinct().ToArray();
            if (list.Length == 0)
            {
                Log.Info("MetadataMotion", "No channel to monitor");
                return;
            }

            _running = true;
            foreach (var ch in list)
            {
                var worker = new Worker(ch);
                worker.Task = Task.Run(() => ChannelLoop(ch, worker), worker.Cts.Token);
                _workers[ch] = worker;
            }

            // Auto-reset timer: every second it turns off the channels without recent new "true"s
            _cooldownTimer = new System.Threading.Timer(OnCooldownTick, null, 1000, 1000);

            Log.Info("MetadataMotion", $"Metadata monitoring started for {list.Length} channels");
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

        // Signals the cancellation: the workers leave the read within ReadTimeoutMs,
        // send the TEARDOWN (frees the connection slot on the device) and terminate.
        foreach (var w in workers)
            w.Cts.Cancel();

        // Bounded wait: guarantees that the old sessions are closed before
        // a possible new Start (avoids doubling the connections on the NVR).
        try
        {
            Task.WaitAll(workers.Where(w => w.Task != null).Select(w => w.Task!).ToArray(), StopJoinTimeoutMs);
        }
        catch (AggregateException)
        {
            // The workers' exceptions (closed sockets, cancellation) are expected
        }

        foreach (var w in workers)
            w.Dispose();

        Log.Info("MetadataMotion", "Monitoring stopped");
    }

    /// <summary>
    /// No-op: with the metadata source the sensitivity/zone lives on the camera
    /// (configurable via ONVIF), not on the application side.
    /// </summary>
    public void SetChannelSensitivity(int channel, double sensitivity) { }

    public void Dispose()
    {
        Stop();
    }

    // ---- Per-channel worker ---------------------------------------------------

    private sealed class Worker : IDisposable
    {
        public readonly int Channel;
        public readonly CancellationTokenSource Cts = new();
        public Task? Task;
        public Worker(int channel) => Channel = channel;
        public void Dispose() => Cts.Dispose();
    }

    /// <summary>
    /// Life cycle of a channel's metadata session, with reconnection
    /// at progressive backoff until cancellation is requested.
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
                attempt = 0; // session ended normally (cancellation)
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
                Log.Warning("MetadataMotion", $"CH{channel}: session dropped ({ex.GetType().Name}), " +
                                  $"reconnecting in {delay}s (attempt {attempt})");
                WaitCancelable(delay * 1000, token);
            }
        }
    }

    private static void WaitCancelable(int ms, CancellationToken token)
    {
        try { token.WaitHandle.WaitOne(ms); } catch (ObjectDisposedException) { }
    }

    /// <summary>
    /// Opens the session (DESCRIBE/SETUP/PLAY), reads the metadata track until
    /// cancellation or error, and in any case sends the TEARDOWN.
    /// </summary>
    private void RunSession(int channel, CancellationToken token)
    {
        var baseUrl = RtspText.StripCredentials(_config.GetRtspUrl(channel, StreamQuality.MainStream));
        var setupUrl = baseUrl + "?ctype=app106";
        var authHeader = "Authorization: Basic " +
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_config.Nvr.Username}:{_config.Nvr.Password}"));

        // NVR, or the camera itself if the channel has the direct connection
        var source = _config.ResolveSource(channel);
        var host = source.Host;
        var port = source.Port;

        using var client = new TcpClient();
        if (!TcpConnect.TryOpen(client, host, port, 5000, token))
            throw new TimeoutException("RTSP connection failed");

        using var stream = client.GetStream();
        stream.ReadTimeout = ReadTimeoutMs;
        int cseq = 0;
        string? session = null;

        // Buffer shared by the whole session: ReadRtspResponse consumes from the front
        // only the RTSP response and leaves any bytes already read (e.g. the first interleaved
        // frames arrived in the same TCP segment as the PLAY's 200 OK), which
        // ReadLoop will go on processing → no event lost at the boundary
        var sessionBuffer = new List<byte>(8192);

        void Send(string method, string url, string extra = "")
        {
            cseq++;
            var req = $"{method} {url} RTSP/1.0\r\nCSeq: {cseq}\r\n{authHeader}\r\n{extra}\r\n";
            var bytes = Encoding.ASCII.GetBytes(req);
            stream.Write(bytes, 0, bytes.Length);
        }

        // --- DESCRIBE: some servers require it before the SETUP ---
        Send("DESCRIBE", baseUrl, "Accept: application/sdp\r\n");
        var describe = ReadRtspResponse(stream, sessionBuffer, token);
        if (!describe.StartsWith("RTSP/1.0 200", StringComparison.Ordinal))
            throw new InvalidOperationException($"DESCRIBE: {RtspText.FirstLine(describe)}");

        // --- SETUP of the metadata track only, interleaved on channel 0/1 ---
        Send("SETUP", setupUrl, "Transport: RTP/AVP/TCP;unicast;interleaved=0-1\r\n");
        var setup = ReadRtspResponse(stream, sessionBuffer, token);
        if (!setup.StartsWith("RTSP/1.0 200", StringComparison.Ordinal))
            throw new InvalidOperationException($"SETUP: {RtspText.FirstLine(setup)}");
        var sm = Regex.Match(setup, @"Session:\s*([^\r\n;]+)");
        if (!sm.Success)
            throw new InvalidOperationException("SETUP without Session header");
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
            // Best-effort TEARDOWN: frees the connection slot on the device immediately
            if (session != null)
            {
                try
                {
                    stream.WriteTimeout = TeardownTimeoutMs;
                    Send("TEARDOWN", baseUrl, $"Session: {session}\r\n");
                }
                catch (Exception ex) when (ExpectedFailures.IsNetwork(ex)) { /* the socket may already have dropped */ }
            }
            // If this channel was marked "in motion", we reset it: closing
            // the session must not leave the red border stuck.
            RaiseIfChanged(channel, false);
        }
    }

    // ---- RTSP/RTP-interleaved reading and demux --------------------------------

    private readonly Dictionary<int, bool> _lastState = new();

    /// <summary>
    /// Reads from the socket the mixed stream of interleaved RTP frames ('$' prefix)
    /// and RTSP responses (to the keep-alives), extracting the motion events.
    /// </summary>
    private void ReadLoop(int channel, NetworkStream stream, List<byte> buffer, Action sendKeepAlive, CancellationToken token)
    {
        var tmp = new byte[8192];
        var xml = new StringBuilder();
        var lastKeepAlive = Environment.TickCount64;

        // Processes right away any frames already in the buffer (arrived with the PLAY's 200 OK)
        DrainBuffer(channel, buffer, xml);

        while (!token.IsCancellationRequested)
        {
            // Periodic keep-alive (the session expires after 60s of silence)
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
                // Read timeout: no data (normal at rest) → continue the loop
                continue;
            }
            if (read == 0)
                throw new IOException("Connection closed by the server");

            for (int i = 0; i < read; i++) buffer.Add(tmp[i]);
            DrainBuffer(channel, buffer, xml);
        }

        token.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Passes the bytes that arrived to <see cref="MotionMetadataParser"/> and applies the events found.
    /// The event is attributed to the channel of the SESSION, not to the VideoSourceToken contained in
    /// the document, because the RTSP session is already specific to the channel.
    /// </summary>
    private void DrainBuffer(int channel, List<byte> buffer, StringBuilder xml)
    {
        var states = new List<bool>();
        MotionMetadataParser.Drain(buffer, xml, states);

        foreach (var isMotion in states)
        {
            // Every "true" renews the motion; the cooldown timer will turn it off when
            // the events stop arriving (the NVR does not send an explicit "false")
            if (isMotion)
            {
                lock (_lock) { _lastMotionTick[channel] = Environment.TickCount64; }
            }

            RaiseIfChanged(channel, isMotion);
        }
    }

    /// <summary>
    /// Turns off the channels for which no new "true" events have arrived for more than
    /// MotionCooldownMs: it is our "end of motion", since the NVR does not signal it.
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

        // Notifies outside the lock (RaiseIfChanged takes the lock again internally)
        foreach (var ch in toClear)
            RaiseIfChanged(ch, false);
    }

    /// <summary>
    /// Raises MotionStateChanged only if the channel's state has really changed,
    /// and only if the source is still active (avoids events after Stop()).
    /// </summary>
    private void RaiseIfChanged(int channel, bool isMotion)
    {
        lock (_lock)
        {
            if (_lastState.TryGetValue(channel, out var prev) && prev == isMotion)
                return;
            _lastState[channel] = isMotion;
        }

        if (!_running && isMotion) return; // do not turn motion back on after the stop

        Log.Info("MetadataMotion", $"CH{channel}: motion={(isMotion ? "ON" : "OFF")}");
        MotionStateChanged?.Invoke(this, new MotionEventArgs(channel, isMotion));
    }

    // ---- Network/parsing helpers ----------------------------------------------

    /// <summary>
    /// Reads a complete RTSP response (headers + optional body) before the start
    /// of the interleaved stream. Consumes from the front of the shared buffer ONLY the response,
    /// leaving any following bytes (interleaved frames) for ReadLoop.
    /// </summary>
    private static string ReadRtspResponse(NetworkStream stream, List<byte> buffer, CancellationToken token)
    {
        var tmp = new byte[2048];
        int deadline = Environment.TickCount + 5000;

        while (Environment.TickCount < deadline)
        {
            token.ThrowIfCancellationRequested();

            // Tries to extract a complete response from what is already in the buffer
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
            catch (IOException) { continue; } // short timeout: retry within the deadline
            if (read == 0) break;
            for (int i = 0; i < read; i++) buffer.Add(tmp[i]);
        }

        // Deadline expired: returns what was collected (the caller will fail the 200 check and reconnect)
        return Encoding.ASCII.GetString(buffer.ToArray());
    }
}
