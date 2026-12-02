using System.ComponentModel;
using System.IO;
using System.Text.Json;
using CamelotView.Models;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// The Settings commands that talk to the recorder ("Test connection", "NVR diagnostics",
/// "Refresh from recorder") and the "direct IPs", with the real model and the real session
/// toward the fake recorder (<see cref="FakeNvrWeb"/>: cameras on channels 1 "Ingresso" and
/// 2 "Cortile", channels 3 and 4 free). The tests run on a single thread, as on the
/// interface (<see cref="UiThread"/>).
/// </summary>
public class SettingsRecorderCommandsTests
{
    /// <summary>The resync expected from the test list (CH1 "Camera 1", CH3 "Vecchia" without a direct IP).</summary>
    private const string ExpectedPlan =
        "Aggiunte: CH2 «Cortile». Tolte, perché sul registratore non hanno più una telecamera: CH3. Nomi aggiornati: CH1 «Ingresso».";

    /// <summary>The test configuration with channel 3 without a direct IP: it is free on the recorder, so it gets removed.</summary>
    private static AppConfig Config()
    {
        var config = FakeSettingsEffects.Config();
        config.Cameras[1].Name = "Vecchia";
        config.Cameras[1].RecorderName = string.Empty;
        config.Cameras[1].DirectIp = string.Empty;
        return config;
    }

    private static (FakeSettingsEffects Effects, SettingsViewModel Model) Open(AppConfig config)
    {
        var effects = new FakeSettingsEffects();
        var model = effects.Model();
        model.Load(config);
        return (effects, model);
    }

    private static int[] Channels(SettingsViewModel model) => [.. model.CameraList.Items.Select(c => c.Channel)];

    private static bool AnyCommandEnabled(SettingsViewModel m) =>
        m.Recorder.TestConnectionCommand.CanExecute(null) || m.Recorder.RunDiagnosticsCommand.CanExecute(null) ||
        m.Recorder.SyncFromRecorderCommand.CanExecute(null);

    [Fact]
    public void Test_connection_succeeded_with_a_single_login_resyncs_the_list_and_tests_the_video() => UiThread.Run(async () =>
    {
        var config = Config();
        var before = JsonSerializer.Serialize(config);
        var (effects, model) = Open(config);

        await model.Recorder.TestConnectionCommand.ExecuteAsync(null);

        var result = model.Recorder.TestResult;
        Assert.True(result.IsSuccess);
        Assert.False(result.IsError);
        Assert.StartsWith("Connesso (", result.Text, StringComparison.Ordinal);
        Assert.Contains(" — 4 canali, 2 con telecamera. " + ExpectedPlan + " Vale da «Salva».", result.Text, StringComparison.Ordinal);
        Assert.EndsWith(Environment.NewLine + "Video del canale 1: finto.", result.Text, StringComparison.Ordinal);

        Assert.Equal((1, 1), (effects.Recorder.SessionsOpened, effects.Recorder.SessionsClosed));
        Assert.Single(effects.Recorder.Calls, c => c == "frmUserLogin");

        var (target, channel) = Assert.Single(effects.VideoChecks);
        Assert.Equal(1, channel);
        Assert.Equal(("192.0.2.10", 554, "admin", "prova"), (target.Nvr.Ip, target.Nvr.Port, target.Nvr.Username, target.Nvr.Password));

        Assert.Equal([1, 2], Channels(model));
        Assert.Equal(["Ingresso", "Cortile"], model.CameraList.Items.Select(c => c.Name));
        Assert.Equal("2", model.CameraList.ChannelCount);
        Assert.Equal(before, JsonSerializer.Serialize(config));        // takes effect on Save
        Assert.True(AnyCommandEnabled(model));
    });

    [Fact]
    public void Test_connection_uses_the_unsaved_fields_with_the_default_ports_if_invalid() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        model.NvrIp = " 192.0.2.30 ";
        model.NvrRtspPort = "x";
        model.NvrHttpPort = "0";
        model.NvrUser = " ospite ";
        model.NvrPassword = "altra";

        await model.Recorder.TestConnectionCommand.ExecuteAsync(null);

        var (target, _) = Assert.Single(effects.VideoChecks);
        Assert.Equal(("192.0.2.30", 554, 80, "ospite", "altra"),
            (target.Nvr.Ip, target.Nvr.Port, target.Nvr.HttpPort, target.Nvr.Username, target.Nvr.Password));
    });

    [Fact]
    public void Without_an_address_the_commands_open_no_connections() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        model.NvrIp = "  ";

        await model.Recorder.TestConnectionCommand.ExecuteAsync(null);
        Assert.Equal(("Inserisci l'indirizzo IP", true), (model.Recorder.TestResult.Text, model.Recorder.TestResult.IsError));

        model.Recorder.TestResult.Clear();
        await model.Recorder.RunDiagnosticsCommand.ExecuteAsync(null);
        Assert.Equal(("Inserisci l'indirizzo IP", true), (model.Recorder.TestResult.Text, model.Recorder.TestResult.IsError));

        await model.Recorder.SyncFromRecorderCommand.ExecuteAsync(null);
        Assert.Equal("Manca l'indirizzo del registratore (scheda NVR).", model.CameraList.Info);

        Assert.Equal(0, effects.Recorder.SessionsOpened);
        Assert.Empty(effects.VideoChecks);
        Assert.True(AnyCommandEnabled(model));
    });

    [Fact]
    public void Test_connection_with_the_login_refused_says_why_and_tests_the_video_anyway() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        effects.Recorder.Answer("frmUserLogin", null);          // like the recorders without this interface

        await model.Recorder.TestConnectionCommand.ExecuteAsync(null);

        var result = model.Recorder.TestResult;
        Assert.True(result.IsError);
        Assert.StartsWith("Questo registratore non ha l'interfaccia web", result.Text, StringComparison.Ordinal);
        Assert.EndsWith(Environment.NewLine + "Video del canale 1: finto.", result.Text, StringComparison.Ordinal);
        Assert.Equal([1, 3], Channels(model));                   // list not touched
        Assert.Equal((1, 1), (effects.Recorder.SessionsOpened, effects.Recorder.SessionsClosed));
    });

    [Fact]
    public void A_network_error_during_the_test_ends_up_in_the_outcome_and_the_session_closes() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        effects.VideoFailure = new IOException("collegamento caduto");

        await model.Recorder.TestConnectionCommand.ExecuteAsync(null);

        Assert.Equal(("Errore: collegamento caduto", true), (model.Recorder.TestResult.Text, model.Recorder.TestResult.IsError));
        Assert.Equal(1, effects.Recorder.SessionsClosed);
        Assert.True(AnyCommandEnabled(model));
    });

    [Fact]
    public void One_command_at_a_time_while_one_is_running_all_three_are_disabled() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        var login = effects.Recorder.HoldNext("frmUserLogin");

        var run = model.Recorder.TestConnectionCommand.ExecuteAsync(null);
        await login.Reached.Task;

        Assert.True(model.Recorder.IsBusy);
        Assert.False(AnyCommandEnabled(model));
        Assert.Equal(("Test in corso...", false, false),
            (model.Recorder.TestResult.Text, model.Recorder.TestResult.IsError, model.Recorder.TestResult.IsSuccess));

        login.Release.SetResult();
        await run;
        Assert.False(model.Recorder.IsBusy);
        Assert.True(model.Recorder.TestConnectionCommand.CanExecute(null));
        Assert.True(model.Recorder.RunDiagnosticsCommand.CanExecute(null));
        Assert.True(model.Recorder.SyncFromRecorderCommand.CanExecute(null));
    });

    [Fact]
    public void Reopening_Settings_during_a_test_leaves_the_freshly_loaded_list_untouched() => UiThread.Run(async () =>
    {
        var config = Config();
        var (effects, model) = Open(config);
        var channels = effects.Recorder.HoldNext("frmGetPreviewInfo");

        var run = model.Recorder.TestConnectionCommand.ExecuteAsync(null);
        await channels.Reached.Task;
        model.Load(config);                                     // "Cancel" and reopening
        channels.Release.SetResult();
        await run;

        Assert.Equal([1, 3], Channels(model));
        Assert.Equal("2", model.CameraList.ChannelCount);
        Assert.Equal("", model.Recorder.TestResult.Text);
        Assert.Empty(effects.VideoChecks);
        Assert.Equal(1, effects.Recorder.SessionsClosed);
        Assert.False(model.Recorder.IsBusy);
    });

    [Fact]
    public void Diagnostics_saves_the_report_opens_it_and_closes_the_session() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        var login = effects.Recorder.HoldNext("frmUserLogin");

        var run = model.Recorder.RunDiagnosticsCommand.ExecuteAsync(null);
        await login.Reached.Task;
        Assert.Equal("Diagnostica in corso (solo letture)...", model.Recorder.TestResult.Text);
        Assert.False(AnyCommandEnabled(model));
        login.Release.SetResult();
        await run;

        var report = Assert.Single(effects.SavedReports);
        Assert.StartsWith("=== Diagnostica NVR http://192.0.2.10:80", report, StringComparison.Ordinal);
        Assert.Equal(("Report salvato: diagnostica-nvr-1.txt", true), (model.Recorder.TestResult.Text, model.Recorder.TestResult.IsSuccess));
        Assert.Equal([effects.ReportPath], effects.Opened);
        Assert.Equal((1, 1), (effects.Recorder.SessionsOpened, effects.Recorder.SessionsClosed));
        Assert.Single(effects.Recorder.Calls, c => c == "frmUserLogin");
        Assert.Equal([1, 3], Channels(model));                   // diagnostics does not resync the list
    });

    [Fact]
    public void Diagnostics_with_the_report_not_written_shows_the_error() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        effects.SaveFailure = new IOException("disco pieno");

        await model.Recorder.RunDiagnosticsCommand.ExecuteAsync(null);

        Assert.Equal(("Errore: disco pieno", true), (model.Recorder.TestResult.Text, model.Recorder.TestResult.IsError));
        Assert.Empty(effects.Opened);
        Assert.Equal(1, effects.Recorder.SessionsClosed);
        Assert.True(AnyCommandEnabled(model));
    });

    [Fact]
    public void Diagnostics_with_a_report_that_does_not_open_still_succeeds() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        effects.OpenFailure = new Win32Exception(1155);          // no associated program

        await model.Recorder.RunDiagnosticsCommand.ExecuteAsync(null);

        Assert.Equal(("Report salvato: diagnostica-nvr-1.txt", true), (model.Recorder.TestResult.Text, model.Recorder.TestResult.IsSuccess));
    });

    [Fact]
    public void Refresh_from_recorder_adds_removes_and_renames_and_takes_effect_on_Save() => UiThread.Run(async () =>
    {
        var config = Config();
        var before = JsonSerializer.Serialize(config);
        var (effects, model) = Open(config);
        var closed = new List<SettingsCloseEventArgs>();
        model.CloseRequested += (_, e) => closed.Add(e);

        var login = effects.Recorder.HoldNext("frmUserLogin");
        var run = model.Recorder.SyncFromRecorderCommand.ExecuteAsync(null);
        await login.Reached.Task;
        Assert.Equal("Lettura dell'elenco dal registratore...", model.CameraList.Info);
        Assert.False(AnyCommandEnabled(model));
        login.Release.SetResult();
        await run;

        Assert.Equal(ExpectedPlan + " Vale da «Salva».", model.CameraList.Info);
        Assert.Equal([1, 2], Channels(model));
        Assert.Equal("2", model.CameraList.ChannelCount);
        Assert.Equal((1, 1), (effects.Recorder.SessionsOpened, effects.Recorder.SessionsClosed));
        Assert.Single(effects.Recorder.Calls, c => c == "frmUserLogin");
        Assert.Equal(before, JsonSerializer.Serialize(config));

        model.SaveCommand.Execute(null);
        Assert.True(Assert.Single(closed).NvrChanged);              // channels changed
        Assert.True(model.SaveTo(config));
        Assert.Equal([(1, "Ingresso", "Ingresso", 0), (2, "Cortile", "Cortile", 1)],
            config.Cameras.Select(c => (c.Channel, c.Name, c.RecorderName, c.Position)));
    });

    [Fact]
    public void Refresh_from_recorder_twice_says_the_list_matches() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());

        await model.Recorder.SyncFromRecorderCommand.ExecuteAsync(null);
        await model.Recorder.SyncFromRecorderCommand.ExecuteAsync(null);

        Assert.Equal("L'elenco corrisponde a quello del registratore.", model.CameraList.Info);
        Assert.Equal((2, 2), (effects.Recorder.SessionsOpened, effects.Recorder.SessionsClosed));
    });

    [Fact]
    public void Refresh_from_recorder_with_the_login_refused_says_why() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        effects.Recorder.Answer("frmUserLogin", null);

        await model.Recorder.SyncFromRecorderCommand.ExecuteAsync(null);

        Assert.StartsWith("Questo registratore non ha l'interfaccia web", model.CameraList.Info, StringComparison.Ordinal);
        Assert.Equal([1, 3], Channels(model));
        Assert.Equal(1, effects.Recorder.SessionsClosed);
    });

    [Fact]
    public void Direct_IPs_are_filled_only_after_a_read_and_are_all_cleared() => UiThread.Run(async () =>
    {
        var config = FakeSettingsEffects.Config();      // CH3 with a direct IP: it stays even if the channel is free
        var (_, model) = Open(config);

        model.CameraList.FillDirectIpsCommand.Execute(null);
        Assert.Equal("Indirizzi non ancora letti: esegui «Test connessione» nella scheda NVR, poi torna qui.", model.CameraList.Info);
        Assert.Equal(["", "192.0.2.13"], model.CameraList.Items.Select(c => c.DirectIp));

        await model.Recorder.SyncFromRecorderCommand.ExecuteAsync(null);
        Assert.Equal([1, 2, 3], Channels(model));
        model.CameraList.FillDirectIpsCommand.Execute(null);
        Assert.Equal("2 telecamere compilate con gli indirizzi dell'NVR. Vale da «Salva».", model.CameraList.Info);
        Assert.Equal(["192.0.2.11", "192.0.2.12", "192.0.2.13"], model.CameraList.Items.Select(c => c.DirectIp));

        model.CameraList.ClearDirectIpsCommand.Execute(null);
        Assert.Equal("Tutti i canali tornano all'NVR. Vale da «Salva».", model.CameraList.Info);
        Assert.All(model.CameraList.Items, c => Assert.Equal("", c.DirectIp));

        // On reopening, the addresses read are forgotten
        model.Load(config);
        model.CameraList.FillDirectIpsCommand.Execute(null);
        Assert.StartsWith("Indirizzi non ancora letti", model.CameraList.Info, StringComparison.Ordinal);
        Assert.Equal("192.0.2.13", config.Cameras[1].DirectIp);
    });

    [Fact]
    public void An_invalid_direct_IP_is_fixed_with_All_via_NVR()
    {
        var (_, model) = Open(Config());
        model.CameraList.Items[0].DirectIp = "rtsp://192.0.2.11";
        model.SaveCommand.Execute(null);
        Assert.NotEqual("", model.CameraList.Error);

        model.CameraList.ClearDirectIpsCommand.Execute(null);
        Assert.Equal("", model.CameraList.Error);
    }
}
