using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace CamelotView.UiTests.Fakes;

/// <summary>
/// La riproduzione delle registrazioni nel finto registratore, come i registratori antsvision
/// (<c>docs/PROTOCOLLO.md</c>, «Riproduzione delle registrazioni via RTSP»):
/// <list type="bullet">
/// <item><c>/recording?…</c>: H.264 su RTP (tipo 96) a tempo reale, durata dichiarata nell'SDP
/// (<c>a=range:npt=0-…</c>), salto con <c>PLAY Range: npt=…-</c>, pausa con PAUSE.</item>
/// <item><c>/recording_comb?…</c>: lo stesso video nel contenitore AntsComb (tipo 110, estensione
/// C4DB, record di 36 byte), mandato alla velocità a cui il client legge (il ritmo lo dà il TCP),
/// dal fotogramma chiave che precede l'inizio a mezzo secondo oltre la fine, poi silenzio.
/// <c>Scale</c>/<c>Speed</c> vengono ignorati come sul dispositivo vero. Dopo il TEARDOWN manda
/// ancora qualche pacchetto e tiene aperto il collegamento finché il client lo chiude: un client
/// che chiude senza aver letto fino al silenzio produce un RESET, che viene contato
/// (<see cref="FakePlaybackEnd.ResetAfterTeardown"/>).</item>
/// </list>
/// Il video è quello sintetico di <see cref="H264Synth"/>, con il numero del fotogramma dalla
/// mezzanotte: un fotogramma ha sempre lo stesso contenuto, da qualunque punto si parta.
/// </summary>
public sealed partial class FakeRtspServer
{
    /// <summary>Byte di registrazione per pacchetto nel formato veloce (il vero arriva fino a 32.768).</summary>
    private const int CombChunk = 32000;

    private readonly Stopwatch _uptime = Stopwatch.StartNew();
    private readonly ConcurrentQueue<FakePlayback> _playbacks = new();
    private int _activePlaybacks;
    private int _peakPlaybacks;

    /// <summary>Le sessioni di riproduzione, nell'ordine in cui sono state preparate (SETUP).</summary>
    public IReadOnlyList<FakePlayback> Playbacks => [.. _playbacks];

    /// <summary>Riproduzioni in corso (dal primo PLAY alla chiusura).</summary>
    public int ActivePlaybacks => Volatile.Read(ref _activePlaybacks);

    /// <summary>Il massimo di riproduzioni contemporanee dall'ultimo <see cref="ResetPeakPlaybacks"/>.</summary>
    public int PeakPlaybacks => Volatile.Read(ref _peakPlaybacks);

    public void ResetPeakPlaybacks() => Interlocked.Exchange(ref _peakPlaybacks, ActivePlaybacks);

    /// <summary>Pacchetti che il registratore manda ancora dopo aver risposto al TEARDOWN di una riproduzione veloce.</summary>
    public int PacketsAfterTeardown { get; set; } = 16;

    /// <summary>
    /// Falso per imitare un registratore senza il formato veloce: <c>/recording_comb</c> risponde
    /// 404 al DESCRIBE e il programma deve ripiegare sulla scansione a salti a tempo reale.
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
                    _log($"rtsp{id}: PAUSE CH{paused.Channel} a {paused.PositionSeconds:F1} s");
                }
                await writer.RespondAsync(200, "OK", cseq, session != null ? $"Session: {session.Id}\r\n" : "");
                return session;
            case "TEARDOWN":
                return await TeardownPlaybackAsync(session, writer, id, cseq);
            default: // GET_PARAMETER: tiene viva la sessione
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
        _log($"rtsp{id}: SETUP riproduzione {session.Playback!}");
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
        // Il formato veloce parte sempre dall'inizio dell'intervallo; quello a tempo reale dal
        // punto chiesto o, senza Range, da dove si era fermato (ripresa dopo una pausa)
        double from = Math.Clamp(playback.Fast ? 0 : npt ?? playback.PositionSeconds, 0, playback.Request.DurationSeconds);
        long first = playback.FrameOf(playback.Request.Start) + (long)Math.Round(from * Fps);
        if (playback.Fast) first -= first % Math.Max(1, (playback.SubStream ? Sub : Main).Gop);   // fotogramma chiave precedente

        if (session.Playing == null) StartCounting(session, playback);
        await writer.RespondAsync(200, "OK", cseq,
            $"Session: {session.Id}\r\nRange: npt={from.ToString("F3", CultureInfo.InvariantCulture)}-{playback.Request.DurationSeconds.ToString("F3", CultureInfo.InvariantCulture)}\r\n" +
            $"RTP-Info: url=trackID=0;seq={playback.Seq};rtptime={Timestamp(first)}\r\n");

        playback.Streaming = CancellationTokenSource.CreateLinkedTokenSource(session.Playing!.Token);
        var token = playback.Streaming.Token;
        _log($"rtsp{id}: PLAY riproduzione CH{playback.Channel} da {from:F1} s (Range {(npt.HasValue ? npt.Value.ToString("F1", CultureInfo.InvariantCulture) : "assente")}; " +
             $"riproduzioni in corso {ActivePlaybacks})");
        session.PlayTask = Task.Run(() => playback.Fast
            ? StreamCombAsync(session, playback, writer, first, token)
            : StreamRealTimeAsync(session, playback, writer, first, token));
    }

    /// <summary>Dal primo PLAY la sessione conta fra quelle aperte e fra le riproduzioni in corso.</summary>
    private void StartCounting(Session session, FakePlayback playback)
    {
        session.Playing = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        Interlocked.Increment(ref _openSessions);
        int active = Interlocked.Increment(ref _activePlaybacks);
        int peak;
        while (active > (peak = Volatile.Read(ref _peakPlaybacks)) && Interlocked.CompareExchange(ref _peakPlaybacks, active, peak) != peak)
        {
            // Un altro collegamento ha aggiornato il massimo nel frattempo: si riprova
        }
        playback.Opened = _uptime.Elapsed;
    }

    /// <summary>Chiamato da StopPlayingAsync: la sessione non è più in riproduzione.</summary>
    private void PlaybackStopped(FakePlayback playback)
    {
        Interlocked.Decrement(ref _activePlaybacks);
        playback.Closed = _uptime.Elapsed;
    }

    /// <summary>Ferma l'invio dei fotogrammi senza chiudere la sessione (pausa, salto).</summary>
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
        CountKey("TEARDOWN ricevuti");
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
            // Il client ha già chiuso: con dati in arrivo la chiusura è un RESET
            playback.Ended(FakePlaybackEnd.ResetAfterTeardown);
            _log($"rtsp{id}: ATTENZIONE collegamento chiuso dal client prima della risposta al TEARDOWN ({ex.GetType().Name})");
            return new Session { Id = "closed", Playback = playback };
        }
        if (playback is { Fast: true }) await SendTailAsync(playback, writer, id);
        return new Session { Id = "closed", Playback = playback };
    }

    /// <summary>
    /// Il registratore vero, sul formato veloce, ha ancora dati in viaggio quando risponde al
    /// TEARDOWN: qui li si imita con qualche pacchetto di riempitivo.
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
            _log($"rtsp{id}: ATTENZIONE dati dopo il TEARDOWN rifiutati: il client ha chiuso senza leggere ({ex.GetType().Name})");
        }
    }

    /// <summary>
    /// Dopo il TEARDOWN di una riproduzione veloce aspetta che il client chiuda: con garbo (ha letto
    /// tutto, poi ha chiuso) o con un RESET (ha chiuso con dati ancora da leggere).
    /// </summary>
    private async Task<string> AwaitCloseAfterTeardownAsync(Stream reader, FakePlayback playback)
    {
        if (playback.End == FakePlaybackEnd.ResetAfterTeardown) return "RESET dopo il TEARDOWN";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var scratch = new byte[4096];
        try
        {
            while (await reader.ReadAsync(scratch, timeout.Token) > 0)
            {
                // Il client non dovrebbe mandare altro: lo si legge e si aspetta la chiusura
            }
            playback.Ended(FakePlaybackEnd.TeardownAndDrained);
            return "chiuso dal client dopo il TEARDOWN, letto fino in fondo";
        }
        catch (OperationCanceledException)
        {
            playback.Ended(FakePlaybackEnd.LeftOpenAfterTeardown);
            _log($"rtsp{playback.Connection}: ATTENZIONE collegamento non chiuso dal client dopo il TEARDOWN");
            return "chiuso dal finto registratore: il client non chiudeva";
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            playback.Ended(FakePlaybackEnd.ResetAfterTeardown);
            _log($"rtsp{playback.Connection}: ATTENZIONE RESET dopo il TEARDOWN: il client ha chiuso senza leggere fino al silenzio");
            return "RESET dopo il TEARDOWN";
        }
    }

    // ------------------------------------------------------------------ invio

    private uint Timestamp(long frame) => unchecked((uint)(frame * (90000L / Fps)));

    /// <summary>A tempo reale: un fotogramma ogni 1/fps secondi fino alla fine dell'intervallo, poi silenzio.</summary>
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
                // Senza gettone sulla scrittura: un pacchetto interrotto a metà rovinerebbe il
                // collegamento, che dopo una pausa o un salto continua a servire
                for (int i = 0; i < nals.Count; i++)
                    foreach (var payload in Packetize(nals[i], 1400))
                        await writer.PacketAsync(s.VideoRtp ?? 0, Rtp(96, i == nals.Count - 1 && payload.Last, p.Seq++, Timestamp(f), p.Ssrc, payload.Data), CancellationToken.None);
                p.FrameSent(f);
            }
        }
        catch (OperationCanceledException)
        {
            // Pausa, salto o TEARDOWN
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            // Collegamento chiuso dal client
        }
    }

    /// <summary>Formato veloce: tutti i fotogrammi di fila, al ritmo a cui il client legge, poi silenzio.</summary>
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
            // Collegamento chiuso dal client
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

    /// <summary>Un record AntsComb: intestazione di 36 byte little-endian e i dati del fotogramma.</summary>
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

    /// <summary>Pacchetto RTP del formato veloce: estensione C4DB di 4 parole, tipo 110, tempo 0.</summary>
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
    /// I fotogrammi sintetici di una riproduzione: chiave ogni <see cref="StreamSpec.Gop"/>
    /// fotogrammi a partire dal primo mandato (dopo un salto si riparte da un fotogramma chiave),
    /// predetti in mezzo; il contenuto dipende solo dal numero dalla mezzanotte.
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
