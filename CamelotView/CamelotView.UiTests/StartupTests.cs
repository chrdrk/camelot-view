using System.Text.RegularExpressions;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>Avvio con quattro telecamere sul finto registratore e chiusura.</summary>
public sealed class StartupTests(ITestOutputHelper output)
{
    [UiFact]
    public void All_avvio_i_flussi_partono_il_video_arriva_e_alla_chiusura_ogni_sessione_riceve_il_TEARDOWN()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();

        app.WaitForStreams(4);
        Assert.Equal(["Finta 1", "Finta 2", "Finta 3", "Finta 4"], app.TileNames());
        Assert.Contains("NVR 127.0.0.1", app.Text("ConnectionInfo"), StringComparison.Ordinal);

        // Con le risposte RTSP ma senza video il contatore resta n/n per circa 12 s e poi scende:
        // ancora 4/4 dopo 13 s vuol dire che il video arriva e viene decodificato
        Thread.Sleep(TimeSpan.FromSeconds(13));
        Assert.Equal((4, 4), app.StreamCount());
        Assert.DoesNotContain(app.FindAll("DisconnectedMessage"), e => e.IsShown());

        // Un flusso video principale per telecamera, più una sessione metadata (movimento) ciascuna
        Assert.Equal([1, 2, 3, 4], recorder.Rtsp.VideoPlays.Select(p => p.Channel).Order());
        Assert.All(recorder.Rtsp.VideoPlays, p => Assert.False(p.Sub));
        Assert.Equal(8, recorder.Rtsp.OpenSessions);

        app.CloseAndVerify();
        Assert.Equal(8, recorder.Rtsp.Count("TEARDOWN ricevuti"));
    }

    /// <summary>
    /// Al primo avvio le risoluzioni dei flussi non sono ancora in configurazione: il programma le
    /// misura da sé, una ventina di secondi dopo la partenza, con un player che non mostra niente.
    /// Quel player non deve aprire una finestra sua sul desktop.
    /// </summary>
    [UiFact]
    public void La_misura_delle_risoluzioni_al_primo_avvio_riesce_e_non_apre_finestre_sul_desktop()
    {
        using var recorder = new FakeRecorder();
        var config = TestConfig.For(recorder);
        foreach (var camera in config["cameras"]!.AsArray()) camera!.AsObject().Remove("detectedStreams");
        using var app = AppSession.Start(output, recorder, config);
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        var measured = new Regex(@"\[StreamEnumeration\] CH\d+ risoluzioni: main 640x360, sub 320x180");
        var stray = new HashSet<string>();
        Wait.For(() =>
        {
            stray.UnionWith(app.StrayVideoWindows());
            return app.Log.Matching(measured).Count == 4;
        }, TimeSpan.FromSeconds(90), () => $"misurate {app.Log.Matching(measured).Count} telecamere su 4");

        Assert.Empty(stray);
        Assert.Equal((4, 4), app.StreamCount());
        app.CloseAndVerify();
    }
}
