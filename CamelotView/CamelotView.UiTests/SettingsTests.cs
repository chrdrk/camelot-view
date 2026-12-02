using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>
/// La vista Impostazioni: i campi mostrano la configurazione, «Annulla» non tocca il file, «Salva»
/// cambia solo ciò che è stato toccato, le convalide fermano il salvataggio, e i comandi che
/// leggono dal registratore (un accesso per comando, uno alla volta).
/// </summary>
public sealed class SettingsTests(ITestOutputHelper output)
{
    private static void OpenSettings(AppSession app)
    {
        app.Find("NavSettings").Select();
        Wait.For(() => app.IsShown("SaveButton"), TimeSpan.FromSeconds(10), () => "la vista Impostazioni non è comparsa");
    }

    private static void Tab(AppSession app, string tabId)
    {
        app.Find(tabId).Select();
        Wait.For(() => app.Find(tabId).IsSelected(), TimeSpan.FromSeconds(5), () => $"la scheda {tabId} non si è aperta");
        app.Note($"scheda {tabId}");
    }

    private static void BackToLive(AppSession app, string buttonId, int streams)
    {
        app.Find(buttonId).Invoke();
        Wait.For(() => app.IsShown("LayoutGridButton"), TimeSpan.FromSeconds(10), () => $"dopo {buttonId} il programma non è tornato al dal vivo");
        app.WaitForStreams(streams);
    }

    [UiFact]
    public void I_campi_mostrano_la_configurazione_e_Annulla_lascia_il_file_identico()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        OpenSettings(app);

        Assert.Equal("127.0.0.1", app.Text("NvrIpBox"));
        Assert.Equal(recorder.Rtsp.Port.ToString(CultureInfo.InvariantCulture), app.Text("NvrRtspPortBox"));
        Assert.Equal(recorder.Web.Port.ToString(CultureInfo.InvariantCulture), app.Text("NvrHttpPortBox"));
        Assert.Equal("prova", app.Text("NvrUserBox"));
        Assert.Equal("4", app.Text("ChannelCountBox"));

        Tab(app, "CamerasTab");
        for (int ch = 1; ch <= 4; ch++) Assert.Equal("", app.Text($"DirectIp{ch}"));

        Tab(app, "MotionTab");
        Assert.StartsWith("NVR", app.Find("MotionModeCombo").SelectedText(), StringComparison.Ordinal);
        Assert.False(app.Find("MotionSoundCheck").IsOn());

        Tab(app, "StartupTab");
        Assert.Equal("30", app.Text("AutostartDelayBox"));
        Assert.False(app.Find("StartFullscreenCheck").IsOn());
        Assert.False(app.Find("TitleBarAtBottomCheck").IsOn());
        Assert.True(app.Find("HardwareDecodingCheck").IsOn());
        Assert.False(app.Find("ScheduledExitCheck").IsOn());
        Assert.Equal("23:00", app.Text("ScheduledExitTimeBox"));

        // Campi dipendenti: orario e spegnimento si possono toccare solo con la chiusura programmata attiva
        Assert.False(app.Find("ScheduledExitTimeBox").IsEnabled());
        Assert.False(app.Find("ShutdownPcCheck").IsEnabled());
        Assert.Equal(app.Find("AutostartCheck").IsOn(), app.Find("AutostartDelayBox").IsEnabled());
        app.Find("ScheduledExitCheck").Toggle();
        Wait.For(() => app.Find("ScheduledExitTimeBox").IsEnabled() && app.Find("ShutdownPcCheck").IsEnabled(), TimeSpan.FromSeconds(5),
            () => "orario e spegnimento restano disattivati con la chiusura programmata attiva");

        // Modifiche, poi «Annulla»: il file non cambia di un byte
        var before = File.ReadAllBytes(app.ConfigPath);
        app.Find("TitleBarAtBottomCheck").Toggle();
        Tab(app, "NvrTab");
        app.Find("NvrUserBox").SetValue("altro");
        BackToLive(app, "CancelButton", 4);
        Assert.Equal(before, File.ReadAllBytes(app.ConfigPath));

        // E riaprendo, i campi sono quelli di prima
        OpenSettings(app);
        Tab(app, "NvrTab");
        Assert.Equal("prova", app.Text("NvrUserBox"));
        Tab(app, "StartupTab");
        Assert.False(app.Find("TitleBarAtBottomCheck").IsOn());
        Assert.False(app.Find("ScheduledExitCheck").IsOn());
        BackToLive(app, "CancelButton", 4);

        app.CloseAndVerify();
    }

    [UiFact]
    public void Salva_cambia_solo_i_campi_toccati_e_le_convalide_fermano_il_salvataggio()
    {
        var startup = StartupShortcut();
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        // Un primo «Salva» senza modifiche porta il file nella forma del programma: è il riferimento
        OpenSettings(app);
        BackToLive(app, "SaveButton", 4);
        var reference = TestConfig.Read(app.ConfigPath);
        Assert.Equal(1, reference["version"]?.GetValue<int>());

        OpenSettings(app);
        Tab(app, "StartupTab");
        app.Find("TitleBarAtBottomCheck").Toggle();
        app.Find("ScheduledExitCheck").Toggle();

        // Orario non valido: errore a video, «Salva» non esce dalle impostazioni
        app.Find("ScheduledExitTimeBox").SetValue("25:99");
        Wait.For(() => app.IsShown("ScheduledExitError"), TimeSpan.FromSeconds(5), () => "nessun errore per l'orario «25:99»");
        Tab(app, "NvrTab");
        app.Find("SaveButton").Invoke();
        Wait.For(() => app.Find("StartupTab").IsSelected(), TimeSpan.FromSeconds(5), () => "«Salva» con l'orario sbagliato non riporta alla scheda dell'orario");
        Assert.True(app.IsShown("SaveButton"));
        Assert.True(app.IsShown("ScheduledExitError"));

        // Un orario lontano dodici ore: la chiusura non può scattare durante la prova
        var time = DateTime.Now.AddHours(12).ToString("HH:mm", CultureInfo.InvariantCulture);
        app.Find("ScheduledExitTimeBox").SetValue(time);
        Wait.For(() => !app.IsShown("ScheduledExitError"), TimeSpan.FromSeconds(5), () => "l'errore resta con un orario valido");

        // Ritardo dell'avvio automatico fuori intervallo: si salva il massimo (600). La casella
        // dell'avvio automatico torna com'era prima del salvataggio: il collegamento in Esecuzione
        // automatica di Windows non viene toccato
        var autostart = app.Find("AutostartCheck");
        bool wasOn = autostart.IsOn();
        autostart.SetChecked(true);
        Wait.For(() => app.Find("AutostartDelayBox").IsEnabled(), TimeSpan.FromSeconds(5), () => "il ritardo resta disattivato con l'avvio automatico spuntato");
        app.Find("AutostartDelayBox").SetValue("999");
        app.Find("AutostartCheck").SetChecked(wasOn);

        // Indirizzo diretto non valido: errore nella scheda Telecamere
        Tab(app, "CamerasTab");
        app.Find("DirectIp2").SetValue("non è un indirizzo");
        app.Find("SaveButton").Invoke();
        Wait.For(() => app.IsShown("CameraDirectError"), TimeSpan.FromSeconds(5), () => "nessun errore per l'indirizzo diretto non valido");
        Assert.Contains("CH2", app.Text("CameraDirectError"), StringComparison.Ordinal);
        Assert.True(app.Find("CamerasTab").IsSelected());
        app.Find("DirectIp2").SetValue("");

        BackToLive(app, "SaveButton", 4);
        var saved = TestConfig.Read(app.ConfigPath);
        // La password cifrata cambia a ogni salvataggio (DPAPI aggiunge un valore casuale)
        var differences = TestConfig.Differences(reference, saved, "window", "nvr.passwordProtected");
        Assert.Equal(
            [
                "titleBarAtBottom: false → true",
                "autostartDelaySeconds: 30 → 600",
                "scheduledExit.enabled: false → true",
                $"scheduledExit.time: \"23:00\" → \"{time}\"",
            ],
            differences);
        Assert.Equal(startup, StartupShortcut());

        app.CloseAndVerify();
    }

    /// <summary>Il collegamento dell'avvio automatico di Windows: le prove non devono mai cambiarlo.</summary>
    private static (bool Exists, DateTime Written) StartupShortcut()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "CamelotView.lnk");
        return File.Exists(path) ? (true, File.GetLastWriteTimeUtc(path)) : (false, default);
    }

    /// <summary>
    /// Registratore con cinque canali, tre con telecamera; il programma ne conosce tre, di cui uno
    /// non c'è più sul registratore, uno con il nome di serie e uno con un nome scelto a mano.
    /// </summary>
    private static (FakeRecorder Recorder, JsonObject Config) RecorderAndOutdatedList()
    {
        var recorder = new FakeRecorder(new FakeRecorderModel(
        [
            new FakeChannel(1, "Ingresso", FakeRecorderModel.DocumentationAddress(11)),
            new FakeChannel(2, "Cortile", FakeRecorderModel.DocumentationAddress(12)),
            new FakeChannel(3, "", null),
            new FakeChannel(4, "Garage", FakeRecorderModel.DocumentationAddress(14)),
            new FakeChannel(5, "", null),
        ]));
        var mine = TestConfig.Camera(2, "Il mio cortile", 1);
        mine["recorderName"] = "Cortile";
        var config = TestConfig.Build(recorder.Rtsp.Port, recorder.Web.Port, recorder.UserName, recorder.Password,
            [TestConfig.Camera(1, "Camera 1", 0), mine, TestConfig.Camera(3, "Camera 3", 2)]);
        return (recorder, config);
    }

    private static List<(int Channel, string Name)> Cameras(AppSession app) =>
        [.. (TestConfig.Read(app.ConfigPath)["cameras"]?.AsArray() ?? []).Select(c => (c!["channel"]!.GetValue<int>(), c["name"]!.GetValue<string>()))];

    [UiFact]
    public void Test_connessione_e_Aggiorna_dal_registratore_riallineano_l_elenco_con_un_accesso_ciascuno()
    {
        var (recorder, config) = RecorderAndOutdatedList();
        using var fake = recorder;
        using var app = AppSession.Start(output, recorder, config);
        app.WaitForMainWindow();
        app.WaitForStreams(3);
        OpenSettings(app);
        Tab(app, "NvrTab");

        // Un comando alla volta: mentre la prova è in corso i comandi verso il registratore sono spenti
        recorder.Web.ResponseDelay = TimeSpan.FromMilliseconds(300);
        app.Find("TestConnectionButton").Invoke();
        Wait.For(() => !app.Find("TestConnectionButton").IsEnabled(), TimeSpan.FromSeconds(5), () => "«Test connessione» resta attivo durante la prova");
        Assert.False(app.Find("DiagnosticsButton").IsEnabled());
        Wait.For(() => app.Find("TestConnectionButton").IsEnabled() && app.Text("TestResultText").Contains("Video del canale", StringComparison.Ordinal),
            TimeSpan.FromSeconds(30), () => $"esito della prova: «{app.Text("TestResultText")}»");
        recorder.Web.ResponseDelay = TimeSpan.Zero;

        var result = app.Text("TestResultText");
        app.Note($"Test connessione: {result}");
        Assert.StartsWith("Connesso", result, StringComparison.Ordinal);
        Assert.Contains("5 canali, 3 con telecamera", result, StringComparison.Ordinal);
        Assert.Contains("Aggiunte: CH4 «Garage»", result, StringComparison.Ordinal);
        Assert.Contains("Tolte, perché sul registratore non hanno più una telecamera: CH3", result, StringComparison.Ordinal);
        Assert.Contains("Nomi aggiornati: CH1 «Ingresso»", result, StringComparison.Ordinal);
        Assert.DoesNotContain("CH2 «Cortile»", result, StringComparison.Ordinal);
        Assert.Contains("Video del canale 1: il flusso principale risponde (H264) e anche il secondario. Eventi di movimento: presenti.", result, StringComparison.Ordinal);
        Assert.Equal(1, recorder.Web.Logins);
        Assert.Equal("3", app.Text("ChannelCountBox"));

        Tab(app, "CamerasTab");
        Assert.NotNull(app.TryFind("DirectIp4"));
        Assert.Null(app.TryFind("DirectIp3"));

        BackToLive(app, "SaveButton", 3);
        Assert.Equal([(1, "Ingresso"), (2, "Il mio cortile"), (4, "Garage")], Cameras(app));

        // Sul registratore cambia qualcosa: un nome e una telecamera in più
        recorder.Model.SetChannels(
        [
            new FakeChannel(1, "Ingresso", FakeRecorderModel.DocumentationAddress(11)),
            new FakeChannel(2, "Cortile", FakeRecorderModel.DocumentationAddress(12)),
            new FakeChannel(4, "Garage nuovo", FakeRecorderModel.DocumentationAddress(14)),
            new FakeChannel(5, "Retro", FakeRecorderModel.DocumentationAddress(15)),
        ]);
        recorder.ChannelsChanged();

        OpenSettings(app);
        Tab(app, "CamerasTab");
        recorder.Web.ResponseDelay = TimeSpan.FromMilliseconds(300);
        app.Find("SyncFromRecorderButton").Invoke();
        Wait.For(() => !app.Find("SyncFromRecorderButton").IsEnabled(), TimeSpan.FromSeconds(5), () => "«Aggiorna dal registratore» resta attivo durante la lettura");
        Wait.For(() => app.Find("SyncFromRecorderButton").IsEnabled() && app.Text("CameraDirectInfo").Contains("Aggiunte", StringComparison.Ordinal),
            TimeSpan.FromSeconds(30), () => $"esito: «{app.Text("CameraDirectInfo")}»");
        recorder.Web.ResponseDelay = TimeSpan.Zero;
        var sync = app.Text("CameraDirectInfo");
        app.Note($"Aggiorna dal registratore: {sync}");
        Assert.Contains("Aggiunte: CH5 «Retro»", sync, StringComparison.Ordinal);
        Assert.Contains("Nomi aggiornati: CH4 «Garage nuovo»", sync, StringComparison.Ordinal);
        Assert.Contains("Vale da «Salva»", sync, StringComparison.Ordinal);
        Assert.NotNull(app.TryFind("DirectIp5"));
        Assert.Equal(2, recorder.Web.Logins);

        // «Annulla»: niente di quello che è stato letto entra nella configurazione
        BackToLive(app, "CancelButton", 3);
        Assert.Equal([(1, "Ingresso"), (2, "Il mio cortile"), (4, "Garage")], Cameras(app));

        app.CloseAndVerify();
    }
}
