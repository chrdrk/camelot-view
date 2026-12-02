using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace CamelotView.UiTests.Fakes;

/// <summary>Size and distance between two key frames of a synthetic stream.</summary>
public sealed record StreamSpec(int Width, int Height, int Gop);

/// <summary>
/// The RTSP part of the fake recorder, listening on 127.0.0.1 only. Addresses like the
/// antsvision recorders: /chNN.264 (main) and /chNN_sub.264 (sub); video track
/// trackID=0 and ONVIF metadata track "?ctype=app106". Basic authentication. Synthetic, decodable
/// H.264 video (<see cref="H264Synth"/>) over RTP interleaved on the same connection.
/// The recordings (/recording and /recording_comb) are in FakeRtspServer.Playback.cs.
/// It counts the sessions started and those closed with or without TEARDOWN: this is where the tests learn whether
/// the program left sessions hanging.
/// </summary>
public sealed partial class FakeRtspServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly string _expectedAuth;
    private readonly Action<string> _log;
    private readonly Task _acceptLoop;
    private readonly ConcurrentDictionary<int, bool> _motion = new();
    private readonly ConcurrentQueue<(int Channel, bool Sub)> _videoPlays = new();
    private readonly ConcurrentDictionary<int, Task> _connections = new();
    private int _nextConn;
    private int _openConnections;
    private int _openSessions;
    private int _sessionsWithoutTeardown;

    public FakeRtspServer(string user, string password, int channels, Action<string> log)
    {
        _log = log;
        Channels = channels;
        _expectedAuth = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}"));
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(AcceptAsync);
    }

    public int Port { get; }

    /// <summary>Channels served (from 1); the others answer 404.</summary>
    public int Channels { get; set; }

    public int Fps { get; init; } = 25;
    public StreamSpec Main { get; init; } = new(640, 360, 25);
    public StreamSpec Sub { get; init; } = new(320, 180, 25);

    /// <summary>
    /// Requests received per method ("OPTIONS", "DESCRIBE", "SETUP", "PLAY", "TEARDOWN", …), plus:
    /// "401" and "404" (requests refused, the fast format included when it is off), "TEARDOWN received"
    /// (counted on arrival, before the answer, for live and playback sessions alike) and
    /// "without TEARDOWN" (playing sessions whose connection closed without one).
    /// </summary>
    public ConcurrentDictionary<string, int> Counts { get; } = new();

    public int OpenConnections => Volatile.Read(ref _openConnections);

    /// <summary>Sessions playing (after PLAY, before TEARDOWN or the closing of the connection).</summary>
    public int OpenSessions => Volatile.Read(ref _openSessions);

    /// <summary>Playing sessions that ended because the connection closed, without TEARDOWN.</summary>
    public int SessionsWithoutTeardown => Volatile.Read(ref _sessionsWithoutTeardown);

    public int Count(string key) => Counts.GetValueOrDefault(key);

    /// <summary>The video sessions started so far, in order: channel and stream (sub or not).</summary>
    public IReadOnlyList<(int Channel, bool Sub)> VideoPlays => [.. _videoPlays];

    /// <summary>
    /// Motion on a channel: while it is on, whoever has the metadata track of that channel receives one
    /// "State=true" event per second. Like the real devices, the end is never announced.
    /// </summary>
    public void SetMotion(int channel, bool active) => _motion[channel] = active;

    private void CountKey(string key) => Counts.AddOrUpdate(key, 1, (_, n) => n + 1);

    [GeneratedRegex(@"^/ch(\d{2})(_sub)?\.264", RegexOptions.CultureInvariant)]
    private static partial Regex LivePath();

    [GeneratedRegex(@"interleaved=(\d+)-(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex Interleaved();

    private sealed class Session
    {
        public string Id = "";
        public int Channel;
        public bool SubStream;
        public int? VideoRtp;
        public int? MetaRtp;
        public CancellationTokenSource? Playing;
        public Task? PlayTask;

        /// <summary>Playback of a recording (null for the live view).</summary>
        public FakePlayback? Playback;
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                int id = Interlocked.Increment(ref _nextConn);
                _connections[id] = Task.Run(() => ServeAsync(client, id));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // Shutdown of the fake recorder
        }
    }

    private async Task ServeAsync(TcpClient client, int id)
    {
        Interlocked.Increment(ref _openConnections);
        _log($"rtsp{id}: opened (open connections {OpenConnections})");
        using var owned = client;
        var stream = client.GetStream();
        var writer = new Writer(stream);
        // Block reads: when the client closes with unread data an RST arrives right after
        // the TEARDOWN, and the bytes not yet read from the socket would be lost
        var reader = new BufferedStream(stream, 65536);
        Session? session = null;
        string reason = "closed by the client";
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var request = await ReadRequestAsync(reader, _cts.Token);
                if (request == null) break;
                session = await HandleAsync(request.Value, session, writer, id);
                if (session is { Id: "closed" })
                {
                    // Fast playback: the connection stays open until the client closes it,
                    // to see whether it read to the end (see AwaitCloseAfterTeardownAsync)
                    reason = session.Playback is { Fast: true } fast
                        ? await AwaitCloseAfterTeardownAsync(reader, fast)
                        : "after the TEARDOWN";
                    session = null;
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            reason = $"interrupted ({ex.GetType().Name})";
        }
        finally
        {
            if (session?.Playing != null)
            {
                _log($"rtsp{id}: WARNING session CH{session.Channel} closed without TEARDOWN");
                Interlocked.Increment(ref _sessionsWithoutTeardown);
                CountKey("without TEARDOWN");
                session.Playback?.Ended(FakePlaybackEnd.ClosedWithoutTeardown);
                await StopPlayingAsync(session, id);
            }
            else if (session?.Playback is { End: FakePlaybackEnd.Open } neverPlayed)
            {
                neverPlayed.Ended(FakePlaybackEnd.ClosedWithoutTeardown);   // prepared (SETUP) and never started
            }
            Interlocked.Decrement(ref _openConnections);
            _log($"rtsp{id}: {reason} (open connections {OpenConnections})");
        }
    }

    /// <summary>Answers a request. Returns the session of the connection; Id "closed" after a TEARDOWN.</summary>
    private async Task<Session?> HandleAsync((string Method, string Url, Dictionary<string, string> Headers) request, Session? session, Writer writer, int id)
    {
        var (method, url, headers) = request;
        CountKey(method);
        string cseq = headers.GetValueOrDefault("cseq", "0");
        string path = PathOf(url);
        _log($"rtsp{id}: {method} {path}");

        if (method == "OPTIONS")
        {
            await writer.RespondAsync(200, "OK", cseq, "Public: OPTIONS, DESCRIBE, SETUP, PLAY, TEARDOWN, GET_PARAMETER\r\n");
            return session;
        }
        var refusal = Refusal(method, path, headers);
        if (refusal != null)
        {
            CountKey(refusal.Value.Status.ToString(CultureInfo.InvariantCulture));
            await writer.RespondAsync(refusal.Value.Status, refusal.Value.Reason, cseq, refusal.Value.Headers);
            return session;
        }
        var playback = PlaybackRequest.Parse(path) ?? session?.Playback?.Request;
        return playback != null
            ? await HandlePlaybackAsync(method, path, headers, playback, session, writer, id, cseq)
            : await HandleLiveAsync(method, url, path, headers, session, writer, id, cseq);
    }

    /// <summary>The requests of a live session (/chNN.264, /chNN_sub.264).</summary>
    private async Task<Session?> HandleLiveAsync(string method, string url, string path, Dictionary<string, string> headers, Session? session, Writer writer, int id, string cseq)
    {
        var m = LivePath().Match(path);
        int channel = m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        bool sub = m.Success && m.Groups[2].Success;

        switch (method)
        {
            case "DESCRIBE":
                var spec = sub ? Sub : Main;
                var synth = new H264Synth(spec.Width, spec.Height, Fps, channel);
                await writer.RespondAsync(200, "OK", cseq,
                    $"Content-Base: rtsp://127.0.0.1:{Port}{m.Value}/\r\nContent-Type: application/sdp\r\n", Sdp(synth));
                return session;
            case "SETUP":
                return await SetupAsync(session, url, headers, channel, sub, cseq, writer, id);
            case "PLAY":
                await PlayAsync(session, cseq, writer, id);
                return session;
            case "TEARDOWN":
                // Counted at once: LibVLC closes the connection without waiting for the answer
                CountKey("TEARDOWN received");
                await StopPlayingAsync(session, id);
                await writer.RespondAsync(200, "OK", cseq, session != null ? $"Session: {session.Id}\r\n" : "");
                return new Session { Id = "closed" };
            default: // GET_PARAMETER, SET_PARAMETER: keep the session alive
                await writer.RespondAsync(200, "OK", cseq, session != null ? $"Session: {session.Id}\r\n" : "");
                return session;
        }
    }

    /// <summary>Wrong credentials (401) or nonexistent channel (404); null if the request is to be served.</summary>
    private (int Status, string Reason, string Headers)? Refusal(string method, string path, Dictionary<string, string> headers)
    {
        if (headers.GetValueOrDefault("authorization") != _expectedAuth)
            return (401, "Unauthorized", "WWW-Authenticate: Basic realm=\"FakeNvr\"\r\n");
        if (method is not ("DESCRIBE" or "SETUP")) return null;
        var m = LivePath().Match(path);
        int channel = m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : PlaybackRequest.Parse(path)?.Channel ?? 0;
        return channel < 1 || channel > Channels ? (404, "Not Found", "") : null;
    }

    private async Task<Session> SetupAsync(Session? session, string url, Dictionary<string, string> headers, int channel, bool sub, string cseq, Writer writer, int id)
    {
        session ??= new Session
        {
            Id = Random.Shared.NextInt64(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture),
            Channel = channel,
            SubStream = sub
        };
        bool metadata = url.Contains("ctype=app106", StringComparison.Ordinal);
        var t = Interleaved().Match(headers.GetValueOrDefault("transport", ""));
        int rtp = t.Success ? int.Parse(t.Groups[1].Value, CultureInfo.InvariantCulture) : (session.VideoRtp ?? session.MetaRtp) != null ? 2 : 0;
        if (metadata) session.MetaRtp = rtp;
        else session.VideoRtp = rtp;
        await writer.RespondAsync(200, "OK", cseq,
            $"Session: {session.Id};timeout=60\r\nTransport: RTP/AVP/TCP;unicast;interleaved={rtp}-{rtp + 1}\r\n");
        _log($"rtsp{id}: SETUP CH{channel}{(sub ? " sub" : "")} {(metadata ? "metadata" : "video")} interleaved={rtp}");
        return session;
    }

    private async Task PlayAsync(Session? session, string cseq, Writer writer, int id)
    {
        if (session == null)
        {
            await writer.RespondAsync(454, "Session Not Found", cseq);
            return;
        }
        await writer.RespondAsync(200, "OK", cseq, $"Session: {session.Id}\r\nRange: npt=0.000-\r\n");
        if (session.Playing != null) return;

        session.Playing = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        Interlocked.Increment(ref _openSessions);
        if (session.VideoRtp != null) _videoPlays.Enqueue((session.Channel, session.SubStream));
        _log($"rtsp{id}: PLAY CH{session.Channel}{(session.SubStream ? " sub" : "")} video={(session.VideoRtp != null ? "yes" : "no")} " +
             $"metadata={(session.MetaRtp != null ? "yes" : "no")} (sessions playing {OpenSessions})");
        var token = session.Playing.Token;
        session.PlayTask = Task.Run(() => StreamAsync(session, writer, token));
    }

    private async Task StopPlayingAsync(Session? s, int id)
    {
        if (s?.Playing == null) return;
        await s.Playing.CancelAsync();
        if (s.PlayTask != null)
        {
            try { await s.PlayTask; }
            catch (OperationCanceledException) { /* intended end */ }
        }
        s.Playing.Dispose();
        s.Playing = null;
        Interlocked.Decrement(ref _openSessions);
        if (s.Playback != null) PlaybackStopped(s.Playback);
        _log($"rtsp{id}: end of playback CH{s.Channel} (sessions playing {OpenSessions})");
    }

    private string Sdp(H264Synth s)
    {
        string sprop = Convert.ToBase64String(s.Sps) + "," + Convert.ToBase64String(s.Pps);
        string profile = Convert.ToHexString(s.Sps, 1, 3);
        return "v=0\r\no=- 0 0 IN IP4 127.0.0.1\r\ns=FakeNvr\r\nc=IN IP4 0.0.0.0\r\nt=0 0\r\na=control:*\r\na=range:npt=0-\r\n" +
               "m=video 0 RTP/AVP 96\r\na=rtpmap:96 H264/90000\r\n" +
               $"a=fmtp:96 packetization-mode=1;profile-level-id={profile};sprop-parameter-sets={sprop}\r\n" +
               $"a=framerate:{Fps}\r\na=control:trackID=0\r\n" +
               "m=application 0 RTP/AVP 106\r\na=rtpmap:106 vnd.onvif.metadata/90000\r\na=control:?ctype=app106\r\n";
    }

    /// <summary>Sends the frames at the right pace and, if the channel has motion, one event per second.</summary>
    private async Task StreamAsync(Session s, Writer writer, CancellationToken token)
    {
        var spec = s.SubStream ? Sub : Main;
        var synth = new H264Synth(spec.Width, spec.Height, Fps, s.Channel);
        var clock = Stopwatch.StartNew();
        ushort seqV = (ushort)Random.Shared.Next(65536), seqM = (ushort)Random.Shared.Next(65536);
        uint ssrcV = (uint)Random.Shared.NextInt64(1, uint.MaxValue), ssrcM = (uint)Random.Shared.NextInt64(1, uint.MaxValue);
        int frame = 0, idrCount = 0, lastIdr = 0;
        long lastMetaMs = -10_000;
        try
        {
            while (!token.IsCancellationRequested)
            {
                long wait = frame * 1000L / Fps - clock.ElapsedMilliseconds;
                if (wait > 0) await Task.Delay((int)wait, token);
                uint ts = (uint)(frame * (90000L / Fps));

                if (s.VideoRtp is int vch)
                {
                    bool idr = frame % Math.Max(1, spec.Gop) == 0;
                    if (idr) lastIdr = frame;
                    // P frames with one row retransmitted: the bytes spread over all the
                    // frames as in a real stream (with everything in the key frame the "Performance
                    // test" sees almost empty seconds)
                    var nals = idr ? synth.IdrFrame(frame, idrCount++)
                                   : synth.RefreshFrame(frame % spec.Gop, lastIdr, frame % spec.Gop - 1);
                    for (int i = 0; i < nals.Count; i++)
                        foreach (var payload in Packetize(nals[i], 1400))
                        {
                            bool last = i == nals.Count - 1 && payload.Last;
                            await writer.PacketAsync(vch, Rtp(96, last, seqV++, ts, ssrcV, payload.Data), token);
                        }
                }

                if (s.MetaRtp is int mch && _motion.GetValueOrDefault(s.Channel))
                {
                    long ms = clock.ElapsedMilliseconds;
                    if (ms - lastMetaMs >= 1000)
                    {
                        await writer.PacketAsync(mch, Rtp(106, true, seqM++, ts, ssrcM, Encoding.UTF8.GetBytes(MotionXml())), token);
                        lastMetaMs = ms;
                    }
                }
                frame++;
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            // Connection closed by the client
        }
    }

    private static string MotionXml() =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><tt:MetadataStream xmlns:tt=\"http://www.onvif.org/ver10/schema\" xmlns:wsnt=\"http://docs.oasis-open.org/wsn/b-2\" xmlns:tns1=\"http://www.onvif.org/ver10/topics\">" +
        "<tt:Event><wsnt:NotificationMessage><wsnt:Topic Dialect=\"http://www.onvif.org/ver10/tev/topicExpression/ConcreteSet\">tns1:VideoSource/MotionAlarm</wsnt:Topic>" +
        "<wsnt:Message><tt:Message UtcTime=\"" + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) + "\" PropertyOperation=\"Changed\">" +
        "<tt:Source><tt:SimpleItem Name=\"Source\" Value=\"VideoSource_1\"/></tt:Source>" +
        "<tt:Data><tt:SimpleItem Name=\"State\" Value=\"true\"/></tt:Data></tt:Message></wsnt:Message></wsnt:NotificationMessage></tt:Event></tt:MetadataStream>";

    /// <summary>RFC 6184: single NAL unit if it fits, otherwise FU-A fragments.</summary>
    private static IEnumerable<(byte[] Data, bool Last)> Packetize(byte[] nal, int max)
    {
        if (nal.Length <= max)
        {
            yield return (nal, true);
            yield break;
        }
        byte indicator = (byte)((nal[0] & 0xE0) | 28);
        int type = nal[0] & 0x1F;
        int pos = 1;
        while (pos < nal.Length)
        {
            int n = Math.Min(max - 2, nal.Length - pos);
            bool start = pos == 1, end = pos + n == nal.Length;
            var p = new byte[n + 2];
            p[0] = indicator;
            p[1] = (byte)((start ? 0x80 : 0) | (end ? 0x40 : 0) | type);
            Buffer.BlockCopy(nal, pos, p, 2, n);
            pos += n;
            yield return (p, end);
        }
    }

    private static byte[] Rtp(int pt, bool marker, ushort seq, uint ts, uint ssrc, byte[] payload)
    {
        var p = new byte[12 + payload.Length];
        p[0] = 0x80;
        p[1] = (byte)(pt | (marker ? 0x80 : 0));
        p[2] = (byte)(seq >> 8);
        p[3] = (byte)seq;
        p[4] = (byte)(ts >> 24);
        p[5] = (byte)(ts >> 16);
        p[6] = (byte)(ts >> 8);
        p[7] = (byte)ts;
        p[8] = (byte)(ssrc >> 24);
        p[9] = (byte)(ssrc >> 16);
        p[10] = (byte)(ssrc >> 8);
        p[11] = (byte)ssrc;
        payload.CopyTo(p, 12);
        return p;
    }

    private static string PathOf(string url)
    {
        if (url == "*") return "*";
        try
        {
            var u = new Uri(url);
            return u.AbsolutePath + u.Query;
        }
        catch (UriFormatException)
        {
            return url;
        }
    }

    /// <summary>
    /// Reads an RTSP request. The client can send interleaved packets on the same connection
    /// ("$", channel, length: LibVLC's RTCP reports): they are skipped.
    /// </summary>
    private static async Task<(string Method, string Url, Dictionary<string, string> Headers)?> ReadRequestAsync(Stream stream, CancellationToken token)
    {
        var lines = await TextProtocol.ReadHeadAsync(stream, skipInterleaved: true, token);
        if (lines == null) return null;
        var first = lines[0].Split(' ');
        var headers = TextProtocol.Headers(lines);
        await TextProtocol.ReadBodyAsync(stream, headers, token);
        return (first[0], first.Length > 1 ? first[1] : "", headers);
    }

    private sealed class Writer(NetworkStream stream)
    {
        private readonly SemaphoreSlim _lock = new(1, 1);

        public Task RespondAsync(int status, string reason, string cseq, string headers = "", string body = "")
        {
            var text = $"RTSP/1.0 {status} {reason}\r\nCSeq: {cseq}\r\nServer: FakeNvr\r\n{headers}" +
                       (body.Length > 0 ? $"Content-Length: {Encoding.ASCII.GetByteCount(body)}\r\n" : "") + "\r\n" + body;
            return WriteAsync(Encoding.ASCII.GetBytes(text), CancellationToken.None);
        }

        public Task PacketAsync(int channel, byte[] packet, CancellationToken token)
        {
            var b = new byte[4 + packet.Length];
            b[0] = (byte)'$';
            b[1] = (byte)channel;
            b[2] = (byte)(packet.Length >> 8);
            b[3] = (byte)packet.Length;
            packet.CopyTo(b, 4);
            return WriteAsync(b, token);
        }

        private async Task WriteAsync(byte[] bytes, CancellationToken token)
        {
            await _lock.WaitAsync(token);
            try { await stream.WriteAsync(bytes, token); }
            finally { _lock.Release(); }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
        try
        {
            Task.WhenAll(_connections.Values.Append(_acceptLoop)).Wait(TimeSpan.FromSeconds(3));
        }
        catch (AggregateException)
        {
            // Connections interrupted by the shutdown: nothing to do
        }
        _cts.Dispose();
    }
}
