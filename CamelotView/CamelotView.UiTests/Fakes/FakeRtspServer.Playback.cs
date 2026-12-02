using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace CamelotView.UiTests.Fakes;

/// <summary>
/// Playback of recordings in the fake recorder, like the antsvision recorders
/// (<c>docs/PROTOCOL.md</c>, "Playback of recordings via RTSP"):
/// <list type="bullet">
/// <item><c>/recording?…</c>: H.264 over RTP (type 96) in real time, duration declared in the SDP
/// (<c>a=range:npt=0-…</c>), seek with <c>PLAY Range: npt=…-</c>, pause with PAUSE.</item>
/// <item><c>/recording_comb?…</c>: the same video in the AntsComb container (type 110, extension
/// C4DB, 36-byte records), sent at the speed at which the client reads (TCP sets the pace),
/// from the key frame that precedes the start to half a second past the end, then silence.
/// <c>Scale</c>/<c>Speed</c> are ignored as on the real device. After the TEARDOWN it still sends
/// a few packets and keeps the connection open until the client closes it: a client
/// that closes without having read up to the silence produces a RESET, which is counted
/// (<see cref="FakePlaybackEnd.ResetAfterTeardown"/>).</item>
/// </list>
/// The video is the synthetic one of <see cref="H264Synth"/>, with the frame number counted from
/// midnight: a frame always has the same content, from whatever point playback starts.
/// </summary>
public sealed partial class FakeRtspServer
{
    /// <summary>Recording bytes per packet in the fast format (the real one goes up to 32,768).</summary>
    private const int CombChunk = 32000;

    private readonly Stopwatch _uptime = Stopwatch.StartNew();
    private readonly ConcurrentQueue<FakePlayback> _playbacks = new();
    private int _activePlaybacks;
    private int _peakPlaybacks;

    /// <summary>The playback sessions, in the order in which they were prepared (SETUP).</summary>
    public IReadOnlyList<FakePlayback> Playbacks => [.. _playbacks];

    /// <summary>Playbacks in progress (from the first PLAY to the closing).</summary>
    public int ActivePlaybacks => Volatile.Read(ref _activePlaybacks);

    /// <summary>The maximum of simultaneous playbacks since the last <see cref="ResetPeakPlaybacks"/>.</summary>
    public int PeakPlaybacks => Volatile.Read(ref _peakPlaybacks);

    public void ResetPeakPlaybacks() => Interlocked.Exchange(ref _peakPlaybacks, ActivePlaybacks);

    /// <summary>Packets the recorder still sends after answering the TEARDOWN of a fast playback.</summary>
    public int PacketsAfterTeardown { get; set; } = 16;

    /// <summary>
    /// False to imitate a recorder without the fast format: <c>/recording_comb</c> answers
    /// 404 to the DESCRIBE and the program must fall back on the real-time seek scan.
    /// </summary>
    public bool FastFormat { get; set; } = true;

    [GeneratedRegex(@"npt\s*=\s*([\d.]+)\s*-", RegexOptions.CultureInvariant)]
    private static partial Regex NptStart();

    private async Task<Session?> HandlePlaybackAsync(string method, string path, Dictionary<string, string> headers, PlaybackRequest request,
        Session? session, Writer writer, int id, string cseq)
    {
        switch (method)
        {
            case "DESCRIBE" when request.Fast && !FastFormat:
                CountKey("404");
                await writer.RespondAsync(404, "Not Found", cseq);
                return session;
            case "DESCRIBE":
                await writer.RespondAsync(200, "OK", cseq,
                    $"Content-Base: rtsp://127.0.0.1:{Port}{path}/\r\nContent-Type: application/sdp\r\n", PlaybackSdp(request));
                return session;
            case "SETUP":
                return await SetupPlaybackAsync(session, request, headers, writer, id, cseq);
            case "PLAY":
                await PlayPlaybackAsync(session, headers, writer, id, cseq);
                return session;
            case "PAUSE":
                if (session?.Playback is { } paused)
                {
                    await StopStreamingAsync(session);
                    paused.Paused();
                    _log($"rtsp{id}: PAUSE CH{paused.Channel} at {paused.PositionSeconds:F1} s");
                }
                await writer.RespondAsync(200, "OK", cseq, session != null ? $"Session: {session.Id}\r\n" : "");
                return session;
            case "TEARDOWN":
                return await TeardownPlaybackAsync(session, writer, id, cseq);
            default: // GET_PARAMETER: keeps the session alive
                await writer.RespondAsync(200, "OK", cseq, session != null ? $"Session: {session.Id}\r\n" : "");
                return session;
        }
    }

    private async Task<Session> SetupPlaybackAsync(Session? session, PlaybackRequest request, Dictionary<string, string> headers, Writer writer, int id, string cseq)
    {
        if (session == null)
        {
            var playback = new FakePlayback(id, request, Fps);
            session = new Session
            {
                Id = Random.Shared.NextInt64(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture),
                Channel = request.Channel,
                SubStream = request.SubStream,
                Playback = playback,
            };
            _playbacks.Enqueue(playback);
        }
        var t = Interleaved().Match(headers.GetValueOrDefault("transport", ""));
        int rtp = t.Success ? int.Parse(t.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        session.VideoRtp = rtp;
        await writer.RespondAsync(200, "OK", cseq,
            $"Session: {session.Id};timeout=60\r\nTransport: RTP/AVP/TCP;unicast;interleaved={rtp}-{rtp + 1}\r\n");
        _log($"rtsp{id}: SETUP playback {session.Playback!}");
        return session;
    }

    private async Task PlayPlaybackAsync(Session? session, Dictionary<string, string> headers, Writer writer, int id, string cseq)
    {
        if (session?.Playback is not { } playback)
        {
            await writer.RespondAsync(454, "Session Not Found", cseq);
            return;
        }
        await StopStreamingAsync(session);

        var range = NptStart().Match(headers.GetValueOrDefault("range", ""));
        double? npt = range.Success ? double.Parse(range.Groups[1].Value, CultureInfo.InvariantCulture) : null;
        playback.Played(npt);
        // The fast format always starts from the beginning of the interval; the real-time one from the
        // requested point or, without Range, from where it had stopped (resume after a pause)
        double from = Math.Clamp(playback.Fast ? 0 : npt ?? playback.PositionSeconds, 0, playback.Request.DurationSeconds);
        long first = playback.FrameOf(playback.Request.Start) + (long)Math.Round(from * Fps);
        if (playback.Fast) first -= first % Math.Max(1, (playback.SubStream ? Sub : Main).Gop);   // previous key frame

        if (session.Playing == null) StartCounting(session, playback);
        await writer.RespondAsync(200, "OK", cseq,
            $"Session: {session.Id}\r\nRange: npt={from.ToString("F3", CultureInfo.InvariantCulture)}-{playback.Request.DurationSeconds.ToString("F3", CultureInfo.InvariantCulture)}\r\n" +
            $"RTP-Info: url=trackID=0;seq={playback.Seq};rtptime={Timestamp(first)}\r\n");

        playback.Streaming = CancellationTokenSource.CreateLinkedTokenSource(session.Playing!.Token);
        var token = playback.Streaming.Token;
        _log($"rtsp{id}: PLAY playback CH{playback.Channel} from {from:F1} s (Range {(npt.HasValue ? npt.Value.ToString("F1", CultureInfo.InvariantCulture) : "missing")}; " +
             $"playbacks in progress {ActivePlaybacks})");
        session.PlayTask = Task.Run(() => playback.Fast
            ? StreamCombAsync(session, playback, writer, first, token)
            : StreamRealTimeAsync(session, playback, writer, first, token));
    }

    /// <summary>From the first PLAY the session counts among the open ones and among the playbacks in progress.</summary>
    private void StartCounting(Session session, FakePlayback playback)
    {
        session.Playing = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        Interlocked.Increment(ref _openSessions);
        int active = Interlocked.Increment(ref _activePlaybacks);
        int peak;
        while (active > (peak = Volatile.Read(ref _peakPlaybacks)) && Interlocked.CompareExchange(ref _peakPlaybacks, active, peak) != peak)
        {
            // Another connection updated the maximum in the meantime: try again
        }
        playback.Opened = _uptime.Elapsed;
    }

    /// <summary>Called by StopPlayingAsync: the session is no longer playing.</summary>
    private void PlaybackStopped(FakePlayback playback)
    {
        Interlocked.Decrement(ref _activePlaybacks);
        playback.Closed = _uptime.Elapsed;
    }

    /// <summary>Stops sending frames without closing the session (pause, seek).</summary>
    private static async Task StopStreamingAsync(Session session)
    {
        var playback = session.Playback!;
        if (playback.Streaming == null) return;
        await playback.Streaming.CancelAsync();
        if (session.PlayTask != null) await session.PlayTask;
        playback.Streaming.Dispose();
        playback.Streaming = null;
    }

    private async Task<Session> TeardownPlaybackAsync(Session? session, Writer writer, int id, string cseq)
    {
        CountKey("TEARDOWN received");
        var playback = session?.Playback;
        if (session != null && playback != null)
        {
            playback.Ended(FakePlaybackEnd.Teardown);
            await StopStreamingAsync(session);
            await StopPlayingAsync(session, id);
        }
        try
        {
            await writer.RespondAsync(200, "OK", cseq, session != null ? $"Session: {session.Id}\r\n" : "");
        }
        catch (Exception ex) when (playback is { Fast: true } && ex is IOException or SocketException or ObjectDisposedException)
        {
            // The client has already closed: with data arriving the closing is a RESET
            playback.Ended(FakePlaybackEnd.ResetAfterTeardown);
            _log($"rtsp{id}: WARNING connection closed by the client before the answer to the TEARDOWN ({ex.GetType().Name})");
            return new Session { Id = "closed", Playback = playback };
        }
        if (playback is { Fast: true }) await SendTailAsync(playback, writer, id);
        return new Session { Id = "closed", Playback = playback };
    }

    /// <summary>
    /// The real recorder, on the fast format, still has data in flight when it answers the
    /// TEARDOWN: here they are imitated with a few filler packets.
    /// </summary>
    private async Task SendTailAsync(FakePlayback playback, Writer writer, int id)
    {
        try
        {
            var filler = new byte[CombChunk - CombChunk % 36];
            for (int i = 0; i < PacketsAfterTeardown; i++)
                await writer.PacketAsync(0, CombRtp(filler, true, true, playback.Seq++), CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            playback.Ended(FakePlaybackEnd.ResetAfterTeardown);
            _log($"rtsp{id}: WARNING data after the TEARDOWN refused: the client closed without reading ({ex.GetType().Name})");
        }
    }

    /// <summary>
    /// After the TEARDOWN of a fast playback it waits for the client to close: gracefully (it read
    /// everything, then closed) or with a RESET (it closed with data still to read).
    /// </summary>
    private async Task<string> AwaitCloseAfterTeardownAsync(Stream reader, FakePlayback playback)
    {
        if (playback.End == FakePlaybackEnd.ResetAfterTeardown) return "RESET after the TEARDOWN";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var scratch = new byte[4096];
        try
        {
            while (await reader.ReadAsync(scratch, timeout.Token) > 0)
            {
                // The client should not send anything else: it is read and the closing is awaited
            }
            playback.Ended(FakePlaybackEnd.TeardownAndDrained);
            return "closed by the client after the TEARDOWN, read to the end";
        }
        catch (OperationCanceledException)
        {
            playback.Ended(FakePlaybackEnd.LeftOpenAfterTeardown);
            _log($"rtsp{playback.Connection}: WARNING connection not closed by the client after the TEARDOWN");
            return "closed by the fake recorder: the client was not closing";
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            playback.Ended(FakePlaybackEnd.ResetAfterTeardown);
            _log($"rtsp{playback.Connection}: WARNING RESET after the TEARDOWN: the client closed without reading up to the silence");
            return "RESET after the TEARDOWN";
        }
    }

    // ------------------------------------------------------------------ sending

    private uint Timestamp(long frame) => unchecked((uint)(frame * (90000L / Fps)));

    /// <summary>Real time: one frame every 1/fps seconds up to the end of the interval, then silence.</summary>
    private async Task StreamRealTimeAsync(Session s, FakePlayback p, Writer writer, long first, CancellationToken token)
    {
        var frames = new FrameSource(p, p.SubStream ? Sub : Main, Fps, first);
        long last = p.FrameOf(p.Request.Stop);
        var clock = Stopwatch.StartNew();
        try
        {
            for (long f = first; f <= last && !token.IsCancellationRequested; f++)
            {
                long wait = (f - first) * 1000 / Fps - clock.ElapsedMilliseconds;
                if (wait > 0) await Task.Delay((int)wait, token);
                var nals = frames.Nals(f);
                // No token on the write: a packet interrupted halfway would ruin the
                // connection, which after a pause or a seek is still needed
                for (int i = 0; i < nals.Count; i++)
                    foreach (var payload in Packetize(nals[i], 1400))
                        await writer.PacketAsync(s.VideoRtp ?? 0, Rtp(96, i == nals.Count - 1 && payload.Last, p.Seq++, Timestamp(f), p.Ssrc, payload.Data), CancellationToken.None);
                p.FrameSent(f);
            }
        }
        catch (OperationCanceledException)
        {
            // Pause, seek or TEARDOWN
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            // Connection closed by the client
        }
    }

    /// <summary>Fast format: all the frames in a row, at the pace at which the client reads, then silence.</summary>
    private async Task StreamCombAsync(Session s, FakePlayback p, Writer writer, long first, CancellationToken token)
    {
        var spec = p.SubStream ? Sub : Main;
        var frames = new FrameSource(p, spec, Fps, first);
        long last = p.FrameOf(p.Request.Stop) + Fps / 2;
        try
        {
            for (long f = first; f <= last && !token.IsCancellationRequested; f++)
            {
                var record = CombRecord(p, spec, f, frames.IsKey(f), AnnexB(frames.Nals(f)));
                for (int offset = 0; offset < record.Length && !token.IsCancellationRequested; offset += CombChunk)
                {
                    int n = Math.Min(CombChunk, record.Length - offset);
                    var packet = CombRtp(record.AsSpan(offset, n), offset == 0, offset + n == record.Length, p.Seq++);
                    await writer.PacketAsync(s.VideoRtp ?? 0, packet, CancellationToken.None);
                }
                p.FrameSent(f);
            }
            await Task.Delay(Timeout.Infinite, token);
        }
        catch (OperationCanceledException)
        {
            // TEARDOWN
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            // Connection closed by the client
        }
    }

    private static byte[] AnnexB(List<byte[]> nals)
    {
        var data = new byte[nals.Sum(n => n.Length + 4)];
        int pos = 0;
        foreach (var nal in nals)
        {
            data[pos + 3] = 1;                     // 00 00 00 01
            nal.CopyTo(data, pos + 4);
            pos += nal.Length + 4;
        }
        return data;
    }

    /// <summary>An AntsComb record: 36-byte little-endian header and the frame data.</summary>
    private static byte[] CombRecord(FakePlayback p, StreamSpec spec, long frame, bool key, byte[] data)
    {
        uint type = p.SubStream ? (key ? 18u : 19u) : (key ? 1u : 9u);
        var time = p.TimeOf(frame);
        long ticks = (time - DateTime.UnixEpoch).Ticks;
        var r = new byte[36 + data.Length];
        r[2] = 0x01; r[3] = 0xAB;
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(4), type);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(8), (uint)frame);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(12), (uint)(ticks / TimeSpan.TicksPerSecond));
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(16), (uint)(ticks % TimeSpan.TicksPerSecond / 10));
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(20), (uint)data.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(24), (ushort)spec.Width);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(26), (ushort)spec.Height);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(28), 8);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(32), unchecked((uint)(frame * (90000L / p.Fps))));
        data.CopyTo(r, 36);
        return r;
    }

    /// <summary>RTP packet of the fast format: C4DB extension of 4 words, type 110, timestamp 0.</summary>
    private static byte[] CombRtp(ReadOnlySpan<byte> payload, bool firstOfFrame, bool lastOfFrame, ushort seq)
    {
        var p = new byte[12 + 20 + payload.Length];
        p[0] = 0x90;
        p[1] = (byte)(110 | (lastOfFrame ? 0x80 : 0));
        BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(2), seq);
        p[12] = 0xC4; p[13] = 0xDB; p[15] = 0x04;
        p[16] = (byte)(lastOfFrame ? 0x80 : firstOfFrame ? 0x40 : 0x00);
        p[17] = 0x01; p[18] = 0x04;
        payload.CopyTo(p.AsSpan(32));
        return p;
    }

    private string PlaybackSdp(PlaybackRequest r)
    {
        string head = "v=0\r\no=- 0 0 IN IP4 127.0.0.1\r\ns=FakeNvr playback\r\nc=IN IP4 0.0.0.0\r\nt=0 0\r\na=control:*\r\n" +
                      $"a=range:npt=0-{r.DurationSeconds.ToString("F3", CultureInfo.InvariantCulture)}\r\n";
        if (r.Fast)
            return head + "m=video 0 RTP/AVP 110\r\na=rtpmap:110 AntsComb/90000\r\na=control:trackID=0\r\n";
        var spec = r.SubStream ? Sub : Main;
        var synth = new H264Synth(spec.Width, spec.Height, Fps, r.Channel);
        string sprop = Convert.ToBase64String(synth.Sps) + "," + Convert.ToBase64String(synth.Pps);
        return head + "m=video 0 RTP/AVP 96\r\na=rtpmap:96 H264/90000\r\n" +
               $"a=fmtp:96 packetization-mode=1;profile-level-id={Convert.ToHexString(synth.Sps, 1, 3)};sprop-parameter-sets={sprop}\r\n" +
               $"a=framerate:{Fps}\r\na=control:trackID=0\r\n";
    }

    /// <summary>
    /// The synthetic frames of a playback: a key frame every <see cref="StreamSpec.Gop"/>
    /// frames starting from the first one sent (after a seek it restarts from a key frame),
    /// predicted in between; the content depends only on the number counted from midnight.
    /// </summary>
    private sealed class FrameSource(FakePlayback playback, StreamSpec spec, int fps, long first)
    {
        private readonly H264Synth _synth = new(spec.Width, spec.Height, fps, playback.Channel);
        private readonly long _first = first;
        private readonly int _gop = Math.Max(1, spec.Gop);
        private long _lastKey = first;
        private int _keys;

        public bool IsKey(long frame) => (frame - _first) % _gop == 0;

        public List<byte[]> Nals(long frame)
        {
            if (IsKey(frame))
            {
                _lastKey = frame;
                return _synth.IdrFrame((int)frame, _keys++);
            }
            int k = (int)(frame - _lastKey);
            return _synth.RefreshFrame(k, (int)_lastKey, k - 1);
        }
    }
}
