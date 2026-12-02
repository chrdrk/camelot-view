using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using CamelotView.Localization;
using LibVLCSharp.Shared;

namespace CamelotView.Services;

/// <summary>
/// An RTSP session on the <c>recording_comb</c> path: it downloads the recording in the
/// AntsComb container (which the recorder sends with no speed limit), extracts
/// the H.264 from it and offers it to LibVLC as a source (<see cref="Input"/>), packaged
/// in MPEG-TS with the true time of every frame.
///
/// The pace is set by the reader: LibVLC takes the data at the speed at which it
/// plays it (x2, x4, x8…); when the internal queue is full this class stops
/// reading from the socket and TCP slows the recorder down. So no speed command
/// towards the device is needed, and the device ignores them anyway.
///
/// One session = one RTSP connection on the device: it must always be closed with
/// <see cref="Dispose"/>, which sends the TEARDOWN.
/// </summary>
public sealed class FastPlaybackSession : IDisposable
{
    private const int MaxQueuedBytes = 6 * 1024 * 1024;   // about 12 s of main stream at x1
    private const int ConnectTimeoutMs = 4000;
    private const int ResponseTimeoutMs = 5000;
    private const int IdleEndMs = 5000;                    // recorder silence = end of the data
    private const uint DuplicateWindow = 2000;             // frames backwards considered a repetition
    private const int PollMs = 400;                       // how often the network thread rechecks for closing
    private const int KeepAliveMs = 25000;
    private const int TeardownTimeoutMs = 1500;
    private const int TeardownQuietMs = 250;               // silence after the TEARDOWN that counts as "session closed"

    private readonly string _requestUrl;      // without credentials
    private readonly string _authHeader;
    private readonly string _host;
    private readonly int _port;
    private readonly DateTime _stopTime;

    private readonly object _lock = new();
    private readonly Queue<AntsCombFrame> _queue = new();
    private int _queuedBytes;
    private AntsCombFrame _current;           // frame LibVLC is reading
    private int _currentOffset;
    private bool _hasCurrent;
    private bool _completed;                  // the recorder has finished (or the session dropped)
    private bool _aborted;                    // the reader wants no more data
    private DateTime? _lastPulledTime;
    private long _bytesPulled;
    private int _framesSeen;

    // Packaging in TS: the PTS is the recorder's 90 kHz timestamp, shifted to
    // start from PtsOrigin on the first frame
    private const long PtsOrigin = 180000;
    private readonly H264TsMuxer _muxer = new();
    private uint _firstTs;
    private long _lastPts = -1;
    private DateTime? _firstFrameTime;

    private readonly CancellationTokenSource _cts = new();
    private Thread? _thread;
    private TcpClient? _client;
    private bool _disposed;

    /// <summary>Source to pass to <c>new Media(libVLC, session.Input, …)</c>.</summary>
    public MediaInput Input { get; }

    /// <summary>Error that closed the session, if there was one.</summary>
    public string? Error { get; private set; }

    /// <summary>True while the connection with the recorder is up.</summary>
    public bool IsConnected { get; private set; }

    /// <summary>Bytes of H.264 extracted so far (for the log).</summary>
    public long TotalBytes { get; private set; }

    /// <param name="url">Full <c>recording_comb</c> URL, with the credentials in the form rtsp://user:password@host.</param>
    /// <param name="stopTime">End of the requested interval (recorder's local time).</param>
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
    /// Recording instant of the session's first frame: it is the zero point of the
    /// times given to LibVLC, hence "position = this instant + time reported by the player".
    /// </summary>
    public DateTime? FirstFrameTime
    {
        get { lock (_lock) return _firstFrameTime; }
    }

    /// <summary>Recording instant of the last frame delivered to LibVLC.</summary>
    public DateTime? LastPulledTime
    {
        get { lock (_lock) return _lastPulledTime; }
    }

    /// <summary>Opens the connection on a dedicated thread. Errors end up in <see cref="Error"/>.</summary>
    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "FastPlayback" };
        _thread.Start();
    }

    /// <summary>
    /// Waits for the first frame. Returns false if the session does not start within the given time
    /// (the reason, if known, is in <see cref="Error"/>).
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
    /// Unblocks the reader right away (LibVLC receives end of stream). It must be called BEFORE
    /// stopping the player: a blocked read would prevent LibVLC from stopping.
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
    /// Closes the connection with the recorder (TEARDOWN) leaving LibVLC what is
    /// already queued: it is used for long pauses, so as not to keep a session busy.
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

    // ---- network thread -----------------------------------------------------------

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1502:Avoid excessive complexity", Justification = "Counted debt: method with too many branches, to be split")]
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

            // No "Range: npt=0-": on this path the recorder treats it as a seek,
            // that is it sends the first second and a half, starts over and sends it again
            Send("PLAY", _requestUrl);
            var play = reader.ReadResponse();
            if (!play.StartsWith("RTSP/1.0 200", StringComparison.Ordinal))
                throw new InvalidOperationException($"PLAY: {RtspText.FirstLine(play)}");

            IsConnected = true;
            Pump(reader, () => Send("GET_PARAMETER", _requestUrl), token);
        }
        catch (OperationCanceledException) { /* closing requested */ }
        catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or InvalidOperationException or AggregateException)
        {
            if (!_cts.IsCancellationRequested)
            {
                Error = ex is AggregateException agg ? agg.GetBaseException().Message : ex.Message;
                Log.Warning("FastPlayback", $"Session interrupted: {Error}");
            }
        }
        finally
        {
            IsConnected = false;
            if (session != null && stream != null)
            {
                // TEARDOWN: frees the session on the device right away
                try
                {
                    stream.WriteTimeout = TeardownTimeoutMs;
                    Send("TEARDOWN", _requestUrl);
                    DrainAfterTeardown(stream);
                }
                catch (IOException) { /* the socket may already have dropped */ }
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
            Log.Info("FastPlayback", $"Session closed, {TotalBytes / 1024} kB of video");
        }
    }

    /// <summary>
    /// After the TEARDOWN it keeps reading (discarding) until the recorder stops
    /// sending, and only then lets the connection close.
    ///
    /// On this path the recorder pushes data at full speed: if the connection is closed
    /// right away, with data still arriving, the close goes out as a RESET and the TEARDOWN may
    /// never be processed. The session then stays counted on the device until its
    /// timeout (about a minute) and, after a few playbacks closed this way, the
    /// recorder accepts new sessions but no longer sends anything. Observed
    /// on the IPNVR116D: 16 sessions opened and closed in 25 seconds blocked it.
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
                if (stream.Read(scratch, 0, scratch.Length) <= 0) return;   // closed by the recorder
            }
            catch (IOException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.TimedOut })
            {
                return;                                                      // silence: it has stopped sending
            }
        }
    }

    /// <summary>Reads the packets, extracts the frames and queues them while there is room.</summary>
    private void Pump(RtspInterleavedReader reader, Action keepAlive, CancellationToken token)
    {
        var demuxer = new AntsCombDemuxer();
        long lastKeepAlive = Environment.TickCount64;
        long lastData = Environment.TickCount64;
        uint lastNumber = 0;
        bool hasLast = false;
        // Short reads: the thread must notice a requested close quickly, so that it
        // sends the TEARDOWN itself instead of having the socket closed under its feet
        reader.Stream.ReadTimeout = PollMs;

        while (!token.IsCancellationRequested)
        {
            byte[]? packet;
            try
            {
                packet = reader.ReadPacket(out int channel);
                if (packet == null) return;                 // connection closed by the recorder
                lastData = Environment.TickCount64;
                if (channel != 0) continue;                 // RTCP
            }
            catch (IOException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.TimedOut })
            {
                // The reader's state stays valid: a half-arrived packet is completed on the next round
                if (Environment.TickCount64 - lastData >= IdleEndMs) return;   // the recorder has finished
                continue;
            }

            demuxer.PushRtpPacket(packet);
            while (demuxer.TryReadFrame(out var frame))
            {
                // Defense against a stream that restarts slightly further back: the frames already
                // delivered (same sequence number) would be a jump backwards on screen
                if (hasLast && frame.Number <= lastNumber && lastNumber - frame.Number < DuplicateWindow)
                    continue;
                lastNumber = frame.Number;
                hasLast = true;
                if (!Enqueue(frame, token)) return;
                if (frame.Time >= _stopTime) return;        // past the requested end
            }

            lastData = Environment.TickCount64;             // time spent with the queue full is not silence
            if (Environment.TickCount64 - lastKeepAlive > KeepAliveMs)
            {
                keepAlive();
                lastKeepAlive = Environment.TickCount64;
            }
        }
    }

    /// <summary>Queues a frame, waiting if the queue is full. False if the session must be closed.</summary>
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
            // Signed 32-bit difference: it survives the counter wrapping around. The PTS must
            // never go backwards, otherwise LibVLC discards the frames.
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

    /// <summary>Read by LibVLC: copies the TS stream into its buffer. 0 = end of stream.</summary>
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
                Monitor.PulseAll(_lock);          // there is room in the queue again
            }
            return n;
        }
    }

    /// <summary>
    /// LibVLC source fed by the session's queue.
    ///
    /// It declares itself seekable even though it is not: for a source provided by the
    /// application, LibVLC paces the reading (and accepts pause and speed
    /// changes) only if a seek function exists; without one, it reads everything at
    /// full speed as it would with a live stream. The only "seek" accepted is the one
    /// to the point where it already is.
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
            size = ulong.MaxValue;      // length not known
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
