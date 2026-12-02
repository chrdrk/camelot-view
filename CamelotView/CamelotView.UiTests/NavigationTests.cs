using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>Il passaggio fra le viste: uscendo dal vivo i flussi si chiudono, tornando ripartono tutti.</summary>
public sealed class NavigationTests(ITestOutputHelper output)
{
    private const int VkF1 = 0x70;
    private const int VkF2 = 0x71;
    private const int VkF3 = 0x72;
    private const int VkF4 = 0x73;
    private const int VkF5 = 0x74;

    [UiFact]
    public void Live_Registrazioni_Dispositivo_Impostazioni_e_ritorno_con_i_pulsanti()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        GoTo(app, "NavRecordings", "TodayButton");
        // Le altre viste non hanno bisogno dei flussi: tutte le sessioni (video e movimento) chiuse con il TEARDOWN
        Wait.For(() => recorder.Rtsp.OpenSessions == 0, TimeSpan.FromSeconds(10), () => $"sessioni ancora aperte: {recorder.Rtsp.OpenSessions}");
        Assert.Equal(0, recorder.Rtsp.SessionsWithoutTeardown);
        Assert.False(app.IsShown("LayoutGridButton"));

        GoTo(app, "NavDevice", "GlobalStatusText");
        Wait.For(() => app.Text("GlobalStatusText").StartsWith("Aggiornato", StringComparison.Ordinal), TimeSpan.FromSeconds(20),
            () => $"pagina Dispositivo: «{app.Text("GlobalStatusText")}»");

        GoTo(app, "NavSettings", "SaveButton");

        GoTo(app, "NavLayouts", "NewLayoutButton");

        GoTo(app, "NavLive", "LayoutGridButton");
        app.WaitForStreams(4);
        Assert.Equal(8, recorder.Rtsp.VideoPlays.Count);
        Assert.Equal(["Finta 1", "Finta 2", "Finta 3", "Finta 4"], app.TileNames());

        app.CloseAndVerify();
    }

    [UiFact]
    public void I_tasti_F1_F5_cambiano_vista_anche_con_la_finestra_in_secondo_piano()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        PressAndExpect(app, VkF2, "NavRecordings");
        PressAndExpect(app, VkF4, "NavDevice");
        PressAndExpect(app, VkF3, "NavSettings");
        PressAndExpect(app, VkF5, "NavLayouts");
        PressAndExpect(app, VkF1, "NavLive");
        app.WaitForStreams(4);

        app.CloseAndVerify();
    }

    private static void GoTo(AppSession app, string navId, string controlOfTheView)
    {
        app.Find(navId).Select();
        Wait.For(() => app.IsShown(controlOfTheView), TimeSpan.FromSeconds(10), () => $"dopo {navId} il controllo «{controlOfTheView}» non è a video");
        Assert.True(app.Find(navId).IsSelected());
        app.Note($"vista {navId}");
    }

    private static void PressAndExpect(AppSession app, int key, string navId)
    {
        app.PressKey(key);
        Wait.For(() => app.Find(navId).IsSelected(), TimeSpan.FromSeconds(5), () => $"il tasto 0x{key:X2} non ha portato a {navId}");
        app.Note($"tasto 0x{key:X2}: {navId}");
    }
}
