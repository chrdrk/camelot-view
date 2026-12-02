using System.Text;
using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Le sessioni RTSP che il programma apre a mano, provate contro un finto registratore su questo
/// PC: apertura, lettura e soprattutto chiusura. I dispositivi veri reggono poche sessioni
/// insieme, quindi una sessione lasciata aperta è un difetto che si paga dopo: qui si verifica
/// che ogni sessione aperta riceva il suo TEARDOWN.
/// </summary>
public class RtspSessionTests
{
    private const string BasicAuth = "Basic dXRlbnRlOnNlZ3JldG8=";   // utente:segreto

    private static AppConfig ConfigFor(FakeRtspRecorder recorder) => new()
    {
        Nvr = new NvrConfig { Ip = "127.0.0.1", Port = recorder.Port, Username = recorder.Username, Password = recorder.Password }
    };

    /// <summary>Fotogrammi video a 25 al secondo: un pacchetto per fotogramma, con il segno di fine fotogramma.</summary>
    private static async Task SendVideoAsync(FakeRtspRecorder.Connection connection, CancellationToken token)
    {
        for (int i = 0; !token.IsCancellationRequested; i++)
        {
            await connection.SendPacketAsync(0, FakeRtspRecorder.Rtp(96, marker: true, i, (uint)(i * 3600), new byte[200]));
            await Task.Delay(40, token);
        }
    }

    private static string MotionDocument(bool state) =>
        "<tt:MetadataStream xmlns:tt=\"http://www.onvif.org/ver10/schema\"><tt:Event><wsnt:NotificationMessage>" +
        "<wsnt:Topic>tns1:VideoSource/MotionAlarm</wsnt:Topic><wsnt:Message><tt:Message><tt:Data>" +
        $"<tt:SimpleItem Name=\"State\" Value=\"{(state ? "true" : "false")}\"/>" +
        "</tt:Data></tt:Message></wsnt:Message></wsnt:NotificationMessage></tt:Event></tt:MetadataStream>";

    private static void AssertNoCredentialsInRequests(FakeRtspRecorder recorder)
    {
        Assert.All(recorder.Requests, r =>
        {
            Assert.Equal(BasicAuth, r.Header("Authorization"));           // le credenziali viaggiano nell'intestazione
            Assert.DoesNotContain("segreto", r.Url, StringComparison.Ordinal);   // mai nell'indirizzo della richiesta
            Assert.DoesNotContain("@", r.Url, StringComparison.Ordinal);
        });
    }

    // ---------------------------------------------------------------- controllo dei flussi in arrivo

    [Fact]
    public void Il_controllo_del_flusso_misura_e_chiude_la_sessione()
    {
        using var recorder = new FakeRtspRecorder { OnPlay = SendVideoAsync, PacketsAfterTeardown = 3 };

        var result = StreamContinuityProbe.Run(recorder.Url(), seconds: 1.2, CancellationToken.None);

        Assert.True(result.Measured, result.Error);
        Assert.InRange(result.Frames, 15, 40);
        Assert.InRange(result.FramesPerSecond, 18, 30);
        Assert.Equal(["DESCRIBE", "SETUP", "PLAY", "TEARDOWN"], recorder.Methods);
        Assert.Equal(FakeRtspRecorder.SessionId, recorder.Requests[^1].Header("Session"));
        Assert.EndsWith("/trackID=0", recorder.Requests[1].Url, StringComparison.Ordinal);   // la traccia video dichiarata
        AssertNoCredentialsInRequests(recorder);
    }

    [Fact]
    public void Un_indirizzo_che_il_dispositivo_non_conosce_non_apre_nessuna_sessione()
    {
        using var recorder = new FakeRtspRecorder { DescribeStatus = 404 };

        var result = StreamContinuityProbe.Run(recorder.Url(), seconds: 1, CancellationToken.None);

        Assert.False(result.Measured);
        Assert.Contains("404", result.Error, StringComparison.Ordinal);
        Assert.Equal(["DESCRIBE"], recorder.Methods);     // niente SETUP: niente da chiudere
    }

    [Fact]
    public void Con_la_password_sbagliata_il_controllo_si_ferma_alla_prima_risposta()
    {
        using var recorder = new FakeRtspRecorder();

        var result = StreamContinuityProbe.Run(recorder.Url(password: "sbagliata"), seconds: 1, CancellationToken.None);

        Assert.False(result.Measured);
        Assert.Contains("401", result.Error, StringComparison.Ordinal);
        Assert.Equal(["DESCRIBE"], recorder.Methods);
    }

    [Fact]
    public void Un_dispositivo_che_cade_a_metà_dà_comunque_un_esito()
    {
        // Mezzo secondo di video, poi il collegamento cade: vale ciò che è arrivato fin lì
        using var recorder = new FakeRtspRecorder
        {
            OnPlay = async (connection, token) =>
            {
                for (int i = 0; i < 12; i++)
                {
                    await connection.SendPacketAsync(0, FakeRtspRecorder.Rtp(96, marker: true, i, (uint)(i * 3600), new byte[100]));
                    await Task.Delay(40, token);
                }
                connection.Drop();
            }
        };

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = StreamContinuityProbe.Run(recorder.Url(), seconds: 10, CancellationToken.None);

        Assert.True(result.Measured, result.Error);
        Assert.Equal(12, result.Frames);
        Assert.True(watch.Elapsed.TotalSeconds < 5, $"ci ha messo {watch.Elapsed.TotalSeconds:F1} s");   // non aspetta i 10 secondi
    }

    // ---------------------------------------------------------------- eventi di movimento

    [Fact]
    public async Task Un_evento_di_movimento_arriva_al_programma_e_la_sessione_viene_chiusa()
    {
        using var recorder = new FakeRtspRecorder
        {
            OnPlay = async (connection, token) =>
            {
                await Task.Delay(100, token);
                var document = Encoding.UTF8.GetBytes(MotionDocument(true));
                await connection.SendPacketAsync(1, new byte[20]);                                         // controllo: da ignorare
                await connection.SendPacketAsync(0, FakeRtspRecorder.Rtp(106, marker: true, 1, 0, document));
            }
        };
        var events = new List<(int Channel, bool Motion)>();
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using (var source = new MetadataMotionSource(ConfigFor(recorder)))
        {
            source.MotionStateChanged += (_, e) =>
            {
                lock (events) events.Add((e.Channel, e.IsMotionDetected));
                if (e.IsMotionDetected) first.TrySetResult();
            };
            source.Start([3]);

            Assert.Same(first.Task, await Task.WhenAny(first.Task, Task.Delay(5000)));
            source.Stop();
        }
        await recorder.WaitForAsync("TEARDOWN");

        Assert.Contains((3, true), events);          // l'evento è del canale della sessione
        Assert.Equal((3, false), events[^1]);        // alla chiusura il movimento non resta acceso
        Assert.Equal(["DESCRIBE", "SETUP", "PLAY", "TEARDOWN"], recorder.Methods.Where(m => m != "GET_PARAMETER"));
        Assert.EndsWith("/ch03.264?ctype=app106", recorder.Requests[1].Url, StringComparison.Ordinal);   // solo la traccia degli eventi
        Assert.Equal(FakeRtspRecorder.SessionId, recorder.Requests[^1].Header("Session"));
        AssertNoCredentialsInRequests(recorder);
    }

    [Fact]
    public async Task Fermare_e_riavviare_non_lascia_sessioni_aperte()
    {
        using var recorder = new FakeRtspRecorder();
        using var source = new MetadataMotionSource(ConfigFor(recorder));

        for (int round = 0; round < 3; round++)
        {
            source.Start([1, 2]);
            Assert.Equal((round + 1) * 2, await recorder.WaitForAsync("PLAY", (round + 1) * 2));   // due sessioni aperte in questo giro
            source.Stop();
        }

        Assert.Equal(6, await recorder.WaitForAsync("TEARDOWN", 6));      // tante chiusure quante aperture
        Assert.Equal(6, recorder.Methods.Count(m => m == "PLAY"));
    }

    // ---------------------------------------------------------------- verifica del collegamento video

    [Fact]
    public void La_verifica_del_video_legge_cosa_dichiara_il_dispositivo_senza_aprire_sessioni()
    {
        using var recorder = new FakeRtspRecorder();

        var check = VideoConnectionCheck.Describe(recorder.Url(), CancellationToken.None);

        Assert.Equal(VideoCheckOutcome.Ok, check.Outcome);
        Assert.Equal("H264", check.Codec);
        Assert.True(check.HasMotionEvents);
        Assert.False(check.HasAudio);
        Assert.Equal(["DESCRIBE"], recorder.Methods);        // una richiesta sola: niente da chiudere
        AssertNoCredentialsInRequests(recorder);
    }

    [Fact]
    public void La_verifica_del_video_distingue_i_motivi_del_rifiuto()
    {
        using var unknown = new FakeRtspRecorder { DescribeStatus = 404 };
        using var recorder = new FakeRtspRecorder { WithMetadataTrack = false };

        Assert.Equal(VideoCheckOutcome.WrongAddress, VideoConnectionCheck.Describe(unknown.Url(), CancellationToken.None).Outcome);
        Assert.Equal(VideoCheckOutcome.WrongCredentials, VideoConnectionCheck.Describe(recorder.Url(password: "sbagliata"), CancellationToken.None).Outcome);
        Assert.False(VideoConnectionCheck.Describe(recorder.Url(), CancellationToken.None).HasMotionEvents);
    }
}

/// <summary>
/// Nessuno in ascolto: su Windows un tentativo verso una porta chiusa di questo PC dura un paio
/// di secondi, quindi questi casi stanno in una classe a sé e girano in parallelo agli altri.
/// </summary>
public class RtspUnreachableTests
{
    private static string ClosedPortUrl()
    {
        using var recorder = new FakeRtspRecorder();
        return $"rtsp://utente:segreto@127.0.0.1:{recorder.Port}/ch01.264";   // alla fine del blocco la porta è chiusa
    }

    [Fact]
    public void Se_nessuno_ascolta_su_quella_porta_il_controllo_lo_dice_senza_restare_appeso()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = StreamContinuityProbe.Run(ClosedPortUrl(), seconds: 1, CancellationToken.None);

        Assert.False(result.Measured);
        Assert.True(watch.Elapsed.TotalSeconds < 8, $"ci ha messo {watch.Elapsed.TotalSeconds:F1} s");
    }
}

/// <summary>Come sopra, per la verifica del collegamento video.</summary>
public class RtspUnreachableVideoCheckTests
{
    [Fact]
    public void La_verifica_del_video_dice_che_la_porta_non_risponde()
    {
        int port;
        using (var recorder = new FakeRtspRecorder()) port = recorder.Port;

        var check = VideoConnectionCheck.Describe($"rtsp://utente:segreto@127.0.0.1:{port}/ch01.264", CancellationToken.None);

        Assert.Equal(VideoCheckOutcome.Unreachable, check.Outcome);
    }
}
