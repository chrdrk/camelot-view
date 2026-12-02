using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>
/// The Settings view: the fields show the configuration, "Cancel" does not touch the file, "Save"
/// changes only what was touched, the validations stop the save, and the commands that
/// read from the recorder (one login per command, one at a time).
/// </summary>
public sealed class SettingsTests(ITestOutputHelper output)
{
    private static void OpenSettings(AppSession app)
    {
        app.Find("NavSettings").Select();
        Wait.For(() => app.IsShown("SaveButton"), TimeSpan.FromSeconds(10), () => "the Settings view did not appear");
    }

    private static void Tab(AppSession app, string tabId)
    {
        app.Find(tabId).Select();
        Wait.For(() => app.Find(tabId).IsSelected(), TimeSpan.FromSeconds(5), () => $"the tab {tabId} did not open");
        app.Note($"tab {tabId}");
    }

    private static void BackToLive(AppSession app, string buttonId, int streams)
    {
        app.Find(buttonId).Invoke();
        Wait.For(() => app.IsShown("LayoutGridButton"), TimeSpan.FromSeconds(10), () => $"after {buttonId} the program did not go back to the live view");
        app.WaitForStreams(streams);
    }

    [UiFact]
    public void The_fields_show_the_configuration_and_Cancel_leaves_the_file_identical()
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

        // Dependent fields: time and shutdown can be touched only with the scheduled exit enabled
        Assert.False(app.Find("ScheduledExitTimeBox").IsEnabled());
        Assert.False(app.Find("ShutdownPcCheck").IsEnabled());
        Assert.Equal(app.Find("AutostartCheck").IsOn(), app.Find("AutostartDelayBox").IsEnabled());
        app.Find("ScheduledExitCheck").Toggle();
        Wait.For(() => app.Find("ScheduledExitTimeBox").IsEnabled() && app.Find("ShutdownPcCheck").IsEnabled(), TimeSpan.FromSeconds(5),
            () => "time and shutdown stay disabled with the scheduled exit enabled");

        // Changes, then "Cancel": the file does not change by one byte
        var before = File.ReadAllBytes(app.ConfigPath);
        app.Find("TitleBarAtBottomCheck").Toggle();
        Tab(app, "NvrTab");
        app.Find("NvrUserBox").SetValue("altro");
        BackToLive(app, "CancelButton", 4);
        Assert.Equal(before, File.ReadAllBytes(app.ConfigPath));

        // And when reopening, the fields are the ones from before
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
    public void Save_changes_only_the_fields_touched_and_the_validations_stop_the_save()
    {
        var startup = StartupShortcut();
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        // A first "Save" without changes brings the file into the program's form: it is the reference
        OpenSettings(app);
        BackToLive(app, "SaveButton", 4);
        var reference = TestConfig.Read(app.ConfigPath);
        Assert.Equal(1, reference["version"]?.GetValue<int>());

        OpenSettings(app);
        Tab(app, "StartupTab");
        app.Find("TitleBarAtBottomCheck").Toggle();
        app.Find("ScheduledExitCheck").Toggle();

        // Invalid time: error on screen, "Save" does not leave the Settings
        app.Find("ScheduledExitTimeBox").SetValue("25:99");
        Wait.For(() => app.IsShown("ScheduledExitError"), TimeSpan.FromSeconds(5), () => "no error for the time «25:99»");
        Tab(app, "NvrTab");
        app.Find("SaveButton").Invoke();
        Wait.For(() => app.Find("StartupTab").IsSelected(), TimeSpan.FromSeconds(5), () => "«Save» with the wrong time does not bring back to the tab of the time");
        Assert.True(app.IsShown("SaveButton"));
        Assert.True(app.IsShown("ScheduledExitError"));

        // A time twelve hours away: the exit cannot fire during the test
        var time = DateTime.Now.AddHours(12).ToString("HH:mm", CultureInfo.InvariantCulture);
        app.Find("ScheduledExitTimeBox").SetValue(time);
        Wait.For(() => !app.IsShown("ScheduledExitError"), TimeSpan.FromSeconds(5), () => "the error stays with a valid time");

        // Start with Windows delay out of range: the maximum (600) is saved. The start with
        // Windows check box goes back to how it was before the save: the shortcut in the Windows
        // Startup folder is not touched
        var autostart = app.Find("AutostartCheck");
        bool wasOn = autostart.IsOn();
        autostart.SetChecked(true);
        Wait.For(() => app.Find("AutostartDelayBox").IsEnabled(), TimeSpan.FromSeconds(5), () => "the delay stays disabled with start with Windows checked");
        app.Find("AutostartDelayBox").SetValue("999");
        app.Find("AutostartCheck").SetChecked(wasOn);

        // Invalid direct address: error in the Cameras tab
        Tab(app, "CamerasTab");
        app.Find("DirectIp2").SetValue("non è un indirizzo");
        app.Find("SaveButton").Invoke();
        Wait.For(() => app.IsShown("CameraDirectError"), TimeSpan.FromSeconds(5), () => "no error for the invalid direct address");
        Assert.Contains("CH2", app.Text("CameraDirectError"), StringComparison.Ordinal);
        Assert.True(app.Find("CamerasTab").IsSelected());
        app.Find("DirectIp2").SetValue("");

        BackToLive(app, "SaveButton", 4);
        var saved = TestConfig.Read(app.ConfigPath);
        // The encrypted password changes at every save (DPAPI adds a random value)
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

    /// <summary>The Windows start-up shortcut: the tests must never change it.</summary>
    private static (bool Exists, DateTime Written) StartupShortcut()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "CamelotView.lnk");
        return File.Exists(path) ? (true, File.GetLastWriteTimeUtc(path)) : (false, default);
    }

    /// <summary>
    /// Recorder with five channels, three with a camera; the program knows three of them, of which one
    /// is no longer on the recorder, one with the default name and one with a name chosen by hand.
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
    public void Test_connection_and_Refresh_from_recorder_resync_the_list_with_one_login_each()
    {
        var (recorder, config) = RecorderAndOutdatedList();
        using var fake = recorder;
        using var app = AppSession.Start(output, recorder, config);
        app.WaitForMainWindow();
        app.WaitForStreams(3);
        OpenSettings(app);
        Tab(app, "NvrTab");

        // One command at a time: while the test is running the commands towards the recorder are disabled
        recorder.Web.ResponseDelay = TimeSpan.FromMilliseconds(300);
        app.Find("TestConnectionButton").Invoke();
        Wait.For(() => !app.Find("TestConnectionButton").IsEnabled(), TimeSpan.FromSeconds(5), () => "«Test connection» stays enabled during the test");
        Assert.False(app.Find("DiagnosticsButton").IsEnabled());
        Wait.For(() => app.Find("TestConnectionButton").IsEnabled() && app.Text("TestResultText").Contains("Video del canale", StringComparison.Ordinal),
            TimeSpan.FromSeconds(30), () => $"outcome of the test: «{app.Text("TestResultText")}»");
        recorder.Web.ResponseDelay = TimeSpan.Zero;

        var result = app.Text("TestResultText");
        app.Note($"Test connection: {result}");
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

        // Something changes on the recorder: a name, and one more camera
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
        Wait.For(() => !app.Find("SyncFromRecorderButton").IsEnabled(), TimeSpan.FromSeconds(5), () => "«Refresh from recorder» stays enabled during the read");
        Wait.For(() => app.Find("SyncFromRecorderButton").IsEnabled() && app.Text("CameraDirectInfo").Contains("Aggiunte", StringComparison.Ordinal),
            TimeSpan.FromSeconds(30), () => $"outcome: «{app.Text("CameraDirectInfo")}»");
        recorder.Web.ResponseDelay = TimeSpan.Zero;
        var sync = app.Text("CameraDirectInfo");
        app.Note($"Refresh from recorder: {sync}");
        Assert.Contains("Aggiunte: CH5 «Retro»", sync, StringComparison.Ordinal);
        Assert.Contains("Nomi aggiornati: CH4 «Garage nuovo»", sync, StringComparison.Ordinal);
        Assert.Contains("Vale da «Salva»", sync, StringComparison.Ordinal);
        Assert.NotNull(app.TryFind("DirectIp5"));
        Assert.Equal(2, recorder.Web.Logins);

        // "Cancel": nothing of what was read enters the configuration
        BackToLive(app, "CancelButton", 3);
        Assert.Equal([(1, "Ingresso"), (2, "Il mio cortile"), (4, "Garage")], Cameras(app));

        app.CloseAndVerify();
    }
}
