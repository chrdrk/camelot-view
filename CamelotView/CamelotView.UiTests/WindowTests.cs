using System.Globalization;
using System.Text.RegularExpressions;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>Tutto schermo e chiusura programmata.</summary>
public sealed class WindowTests(ITestOutputHelper output)
{
    private const int VkEscape = 0x1B;
    private const int VkF11 = 0x7A;

    [UiFact]
    public void Tutto_schermo_si_apre_dal_pulsante_e_da_F11_si_chiude_con_Esc_e_F11_senza_riaprire_i_flussi()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        app.Find("FullscreenWindowButton").Invoke();
        ExpectFullscreen(app, true);
        app.PressKey(VkEscape);
        ExpectFullscreen(app, false);

        app.PressKey(VkF11);
        ExpectFullscreen(app, true);
        app.PressKey(VkF11);
        ExpectFullscreen(app, false);

        app.WaitForStreams(4);
        Assert.Equal(4, recorder.Rtsp.VideoPlays.Count);
        Assert.Equal(2, app.Log.Matching(new Regex("Modalità tutto schermo attivata")).Count);
        Assert.Equal(2, app.Log.Matching(new Regex("Modalità tutto schermo disattivata")).Count);
        app.CloseAndVerify();
    }

    /// <summary>A tutto schermo barre e comandi spariscono; restano solo i riquadri.</summary>
    private static void ExpectFullscreen(AppSession app, bool on)
    {
        Wait.For(() => app.IsShown("LayoutGridButton") != on && app.IsShown("ConnectionInfo") != on && app.IsShown("NavLive") != on,
            TimeSpan.FromSeconds(5), () => on ? "le barre restano a video" : "le barre non sono tornate");
        Assert.Equal(4, app.TileNames().Count);
        app.Note(on ? "tutto schermo" : "finestra normale");
    }

    [UiFact]
    public void La_chiusura_programmata_avvisa_e_poi_chiude_il_programma_con_tutti_i_TEARDOWN()
    {
        using var recorder = new FakeRecorder();
        var config = TestConfig.For(recorder);
        // Il minuto pieno successivo, ad almeno 40 s: il programma controlla ogni 30 s, e al primo
        // controllo l'orario deve essere ancora nel futuro perché compaia l'avviso
        var now = DateTime.Now;
        var target = now.Date.AddHours(now.Hour).AddMinutes(now.Minute + 1);
        if (target - now < TimeSpan.FromSeconds(40)) target = target.AddMinutes(1);
        var time = target.ToString("HH:mm", CultureInfo.InvariantCulture);
        config["scheduledExit"] = new System.Text.Json.Nodes.JsonObject { ["enabled"] = true, ["time"] = time, ["shutdownPc"] = false };
        Assert.False(config["scheduledExit"]?["shutdownPc"]?.GetValue<bool>());

        using var app = AppSession.Start(output, recorder, config);
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        app.Note($"chiusura programmata alle {time}");

        app.VerifyExitedByItself(target - DateTime.Now + TimeSpan.FromSeconds(45));
        Assert.Single(app.Log.Matching(new Regex($"Avviso: chiusura programmata alle {time}")));
        Assert.Single(app.Log.Matching(new Regex(@"Ora programmata .* raggiunta: chiusura pulita dell'applicazione \(spegni PC: False\)")));
        Assert.Empty(app.Log.Matching(new Regex("Spegnimento PC")));
        Assert.Equal(8, recorder.Rtsp.Count("TEARDOWN ricevuti"));
    }
}
