using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// La sessione della riproduzione veloce contro un finto registratore: riceve i fotogrammi nel
/// formato AntsComb, non scarica più di quanto viene consumato e, comunque finisca, chiude la
/// sessione con TEARDOWN. Senza LibVLC: qui si prova il lato di rete, non la riproduzione.
/// </summary>
public class FastPlaybackSessionTests
{
    private const string AntsComb = "110 AntsComb/90000";
    private static readonly DateTime FarStop = new(2100, 1, 1);

    /// <summary>Fotogrammi a raffica, come il registratore che manda senza limite di velocità.</summary>
    private static Task SendFramesAsync(FakeRtspRecorder.Connection connection, CancellationToken token) =>
        SendFramesAsync(connection, frameBytes: 900, token);

    private static async Task SendFramesAsync(FakeRtspRecorder.Connection connection, int frameBytes, CancellationToken token)
    {
        var data = AntsCombDemuxerTests.Bytes(frameBytes, 7);
        for (uint i = 0; !token.IsCancellationRequested; i++)
        {
            var record = AntsCombDemuxerTests.Record(
                i % 25 == 0 ? AntsCombDemuxerTests.KeyMain : AntsCombDemuxerTests.DeltaMain, i, data,
                seconds: 1_795_770_055 + i / 25, micros: i % 25 * 40_000);
            await connection.SendPacketAsync(0, AntsCombDemuxerTests.Rtp(record, 110, (ushort)i));
            if (i % 10 == 9) await Task.Delay(1, token);
        }
    }

    private static string RecordingUrl(FakeRtspRecorder recorder) =>
        recorder.Url("/recording_comb?ch=1&stream=0&start=20250102100000&stop=20250102110000");

    [Fact]
    public async Task La_sessione_riceve_i_fotogrammi_e_alla_fine_chiude_con_TEARDOWN()
    {
        using var recorder = new FakeRtspRecorder { VideoFormat = AntsComb, OnPlay = SendFramesAsync, PacketsAfterTeardown = 5 };

        using (var session = new FastPlaybackSession(RecordingUrl(recorder), FarStop))
        {
            session.Start();

            Assert.True(session.WaitForFirstFrame(5000), session.Error);
            Assert.True(session.IsConnected);
            Assert.NotNull(session.FirstFrameTime);
            Assert.True(session.TotalBytes > 0);
        }

        Assert.Equal(1, await recorder.WaitForAsync("TEARDOWN"));
        Assert.Equal(["DESCRIBE", "SETUP", "PLAY", "TEARDOWN"], recorder.Methods.Where(m => m != "GET_PARAMETER"));
        Assert.Equal(FakeRtspRecorder.SessionId, recorder.Requests[^1].Header("Session"));
        Assert.All(recorder.Requests, r => Assert.DoesNotContain("segreto", r.Url, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Se_nessuno_consuma_il_video_la_sessione_smette_di_scaricare_ma_si_chiude_lo_stesso()
    {
        // È ciò che dà il ritmo alla riproduzione veloce: il registratore manda a raffica e la
        // sessione legge dal collegamento solo quanto il lettore video le chiede
        // Fotogrammi grossi, così la coda della sessione (qualche megabyte) si riempie in un attimo
        using var recorder = new FakeRtspRecorder
        {
            VideoFormat = AntsComb,
            OnPlay = (connection, token) => SendFramesAsync(connection, frameBytes: 60_000, token)
        };
        var session = new FastPlaybackSession(RecordingUrl(recorder), FarStop);
        session.Start();
        Assert.True(session.WaitForFirstFrame(5000), session.Error);

        await Task.Delay(1500);
        long afterFirstWait = session.TotalBytes;
        await Task.Delay(500);
        long afterSecondWait = session.TotalBytes;

        var watch = System.Diagnostics.Stopwatch.StartNew();
        session.Dispose();

        Assert.Equal(afterFirstWait, afterSecondWait);                       // fermo: la coda è piena
        Assert.InRange(afterFirstWait, 1_000_000, 20_000_000);              // si è riempita, e lì si è fermata
        Assert.Equal(1, await recorder.WaitForAsync("TEARDOWN"));
        Assert.True(watch.Elapsed.TotalSeconds < 4, $"chiusura in {watch.Elapsed.TotalSeconds:F1} s");
    }

    [Fact]
    public async Task Un_dispositivo_senza_il_formato_veloce_viene_riconosciuto_senza_aprire_sessioni()
    {
        using var recorder = new FakeRtspRecorder();          // dichiara solo H.264

        using var session = new FastPlaybackSession(RecordingUrl(recorder), FarStop);
        session.Start();

        Assert.False(session.WaitForFirstFrame(3000));
        Assert.Contains("AntsComb", session.Error, StringComparison.Ordinal);
        await Task.Delay(200);
        Assert.Equal(["DESCRIBE"], recorder.Methods);        // nessun SETUP: niente da chiudere
    }

    [Fact]
    public async Task Un_registratore_che_cade_a_metà_lascia_un_errore_leggibile()
    {
        using var recorder = new FakeRtspRecorder
        {
            VideoFormat = AntsComb,
            OnPlay = async (connection, token) =>
            {
                var record = AntsCombDemuxerTests.Record(AntsCombDemuxerTests.KeyMain, 0, AntsCombDemuxerTests.Bytes(900, 1));
                await connection.SendPacketAsync(0, AntsCombDemuxerTests.Rtp(record));
                await Task.Delay(100, token);
                connection.Drop();
            }
        };

        using var session = new FastPlaybackSession(RecordingUrl(recorder), FarStop);
        session.Start();
        Assert.True(session.WaitForFirstFrame(5000), session.Error);

        var deadline = Environment.TickCount64 + 5000;
        while (session.IsConnected && Environment.TickCount64 < deadline) await Task.Delay(20);

        Assert.False(session.IsConnected);
    }
}
