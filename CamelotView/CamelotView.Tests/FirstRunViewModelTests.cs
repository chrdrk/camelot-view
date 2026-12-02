using System.IO;
using System.Text.Json;
using CamelotView.Models;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// The first-run wizard without a window: the model with the real session towards the fake
/// recorder (<see cref="FakeNvrWeb"/>: 4 channels, cameras on 1 "Ingresso" and on 2
/// "Cortile"), fake video check and network search. The tests run on a single thread,
/// as on the interface (<see cref="UiThread"/>).
/// </summary>
public class FirstRunViewModelTests
{
    private const string Video = "Video del canale: finto.";

    /// <summary>The fake dependencies: they remember the calls.</summary>
    private sealed class Fakes
    {
        public FakeNvrWeb Recorder { get; } = new();
        public List<AppConfig> Opened { get; } = [];
        public List<(AppConfig Target, int Channel)> VideoChecks { get; } = [];
        public Exception? VideoFailure { get; set; }
        public Func<DiscoveryProgress, CancellationToken, Task> Scan { get; set; } = (_, _) => Task.CompletedTask;

        public FirstRunEffects Effects() => new(
            config => { Opened.Add(config); return Recorder.Open(config); },
            (target, channel, _) =>
            {
                VideoChecks.Add((target, channel));
                return VideoFailure != null ? Task.FromException<string>(VideoFailure) : Task.FromResult(Video);
            },
            (progress, token) => Scan(progress, token));
    }

    /// <summary>A configuration like the default one: empty address, ports 554 and 80, four cameras.</summary>
    private static AppConfig Config()
    {
        var config = new AppConfig();
        for (int i = 1; i <= 4; i++)
            config.Cameras.Add(new CameraConfig { Channel = i, Name = $"Camera {i}", Position = i - 1 });
        return config;
    }

    private static (Fakes Fakes, FirstRunViewModel Model, AppConfig Config) Open(AppConfig? config = null)
    {
        config ??= Config();
        var fakes = new Fakes();
        return (fakes, new FirstRunViewModel(config, fakes.Effects()), config);
    }

    /// <summary>The fields of a reachable test recorder.</summary>
    private static void FillRecorder(FirstRunViewModel model)
    {
        model.Ip = " 192.0.2.10 ";
        model.User = " admin ";
        model.Password = "prova";
    }

    /// <summary>"Save and start": true if it requested closing with a save.</summary>
    private static bool Start(FirstRunViewModel model)
    {
        var closed = new List<bool>();
        model.CloseRequested += (_, e) => closed.Add(e.Saved);
        model.StartCommand.Execute(null);
        return closed.SequenceEqual([true]);
    }

    private static (int Channel, string Name, string RecorderName, int Position, bool Enabled)[] Cameras(AppConfig config) =>
        [.. config.Cameras.Select(c => (c.Channel, c.Name, c.RecorderName, c.Position, c.Enabled))];

    // ------------------------------------------------------------------ Opening and brand / model

    [Fact]
    public void On_opening_the_fields_come_from_the_configuration_and_the_model_is_the_first()
    {
        var config = Config();
        config.Nvr.Username = "operatore";
        config.Nvr.Password = "segreta";
        config.Nvr.HttpPort = 8080;
        var (_, model, _) = Open(config);

        Assert.Equal(("", "554", "8080", "operatore", "segreta", "4"),
            (model.Ip, model.RtspPort, model.HttpPort, model.User, model.Password, model.CameraCount));
        Assert.Same(model.Presets[0], model.SelectedPreset);
        Assert.Equal(model.Presets[0].Notes, model.PresetNotes);
        Assert.False(model.HasScanned);
        Assert.Equal("", model.TestResult.Text);
    }

    [Fact]
    public void On_opening_the_saved_port_stays_even_if_different_from_the_model_one()
    {
        // The first model must not replace it with its own (554)
        var config = Config();
        config.Nvr.Port = 8554;
        var (_, model, _) = Open(config);

        Assert.Equal("8554", model.RtspPort);

        // It is not a model's port: it stays when the model changes
        model.SelectedPreset = model.Presets.Single(p => p.DefaultRtspPort == 88);
        Assert.Equal("8554", model.RtspPort);
    }

    [Fact]
    public void Changing_model_the_port_changes_only_if_it_was_the_proposed_one()
    {
        var (_, model, _) = Open();
        var foscam = model.Presets.Single(p => p.DefaultRtspPort == 88);
        var hikvision = model.Presets[1];

        model.SelectedPreset = foscam;
        Assert.Equal(("88", foscam.Notes), (model.RtspPort, model.PresetNotes));

        model.SelectedPreset = hikvision;
        Assert.Equal("554", model.RtspPort);

        // Typed by hand: it stays
        model.RtspPort = "8554";
        model.SelectedPreset = foscam;
        Assert.Equal("8554", model.RtspPort);

        // Not valid: it stays as it is
        model.RtspPort = "x";
        model.SelectedPreset = hikvision;
        Assert.Equal("x", model.RtspPort);

        // An empty selection does not clear the chosen model
        model.SelectedPreset = null;
        Assert.Equal(hikvision.Notes, model.PresetNotes);
    }

    // ------------------------------------------------------------------ Connection test

    [Fact]
    public void Test_without_an_address_says_so_and_opens_no_connections() => UiThread.Run(async () =>
    {
        var (fakes, model, _) = Open();
        model.Ip = "   ";

        await model.TestConnectionCommand.ExecuteAsync(null);

        Assert.Equal(("Inserire un indirizzo IP", true), (model.TestResult.Text, model.TestResult.IsError));
        Assert.Equal(0, fakes.Recorder.SessionsOpened);
        Assert.Empty(fakes.VideoChecks);
    });

    [Fact]
    public void Successful_test_with_a_single_login_says_how_many_channels_out_of_how_many_and_fills_in_the_count() => UiThread.Run(async () =>
    {
        var (fakes, model, _) = Open();
        FillRecorder(model);
        var login = fakes.Recorder.HoldNext("frmUserLogin");

        var run = model.TestConnectionCommand.ExecuteAsync(null);
        await login.Reached.Task;
        Assert.Equal(("Test in corso...", false, false), (model.TestResult.Text, model.TestResult.IsError, model.TestResult.IsSuccess));
        Assert.False(model.TestConnectionCommand.CanExecute(null));
        login.Release.SetResult();
        await run;

        var result = model.TestResult;
        Assert.True(result.IsSuccess);
        Assert.StartsWith("Connesso (", result.Text, StringComparison.Ordinal);
        Assert.EndsWith(" — verranno configurati 2 canali (su 4)" + Environment.NewLine + Video, result.Text, StringComparison.Ordinal);
        Assert.Equal("2", model.CameraCount);
        Assert.True(model.TestConnectionCommand.CanExecute(null));

        Assert.Equal((1, 1), (fakes.Recorder.SessionsOpened, fakes.Recorder.SessionsClosed));
        Assert.Single(fakes.Recorder.Calls, c => c == "frmUserLogin");
        var (target, channel) = Assert.Single(fakes.VideoChecks);
        Assert.Equal(1, channel);
        Assert.Equal(("192.0.2.10", 554, 80, "admin", "prova"),
            (target.Nvr.Ip, target.Nvr.Port, target.Nvr.HttpPort, target.Nvr.Username, target.Nvr.Password));
        Assert.Equal(model.Presets[0].MainTemplate, target.RtspUrlTemplate);
    });

    [Fact]
    public void Test_with_all_channels_used_does_not_say_out_of_how_many() => UiThread.Run(async () =>
    {
        var (fakes, model, _) = Open();
        FillRecorder(model);
        fakes.Recorder.Answer("frmNetDevCFG", null);            // it is not known which channels are used: all of them

        await model.TestConnectionCommand.ExecuteAsync(null);

        Assert.EndsWith(" — verranno configurati 4 canali" + Environment.NewLine + Video, model.TestResult.Text, StringComparison.Ordinal);
        Assert.Equal("4", model.CameraCount);
    });

    [Fact]
    public void Test_with_invalid_ports_uses_the_default_ones() => UiThread.Run(async () =>
    {
        var (fakes, model, _) = Open();
        FillRecorder(model);
        model.RtspPort = "x";
        model.HttpPort = "70000";

        await model.TestConnectionCommand.ExecuteAsync(null);

        Assert.Equal(80, Assert.Single(fakes.Opened).Nvr.HttpPort);
        var (target, _) = Assert.Single(fakes.VideoChecks);
        Assert.Equal((554, 80), (target.Nvr.Port, target.Nvr.HttpPort));
    });

    [Fact]
    public void Test_with_the_login_refused_says_why_and_tests_the_video_anyway() => UiThread.Run(async () =>
    {
        var (fakes, model, _) = Open();
        FillRecorder(model);
        fakes.Recorder.Answer("frmUserLogin", null);            // like the recorders without this interface

        await model.TestConnectionCommand.ExecuteAsync(null);

        Assert.True(model.TestResult.IsError);
        Assert.StartsWith("Questo registratore non ha l'interfaccia web", model.TestResult.Text, StringComparison.Ordinal);
        Assert.EndsWith(Environment.NewLine + Video, model.TestResult.Text, StringComparison.Ordinal);
        Assert.Equal("4", model.CameraCount);
        Assert.Equal((1, 1), (fakes.Recorder.SessionsOpened, fakes.Recorder.SessionsClosed));
    });

    [Fact]
    public void A_failed_test_after_a_successful_one_does_not_leave_the_old_list() => UiThread.Run(async () =>
    {
        var (fakes, model, config) = Open();
        FillRecorder(model);
        await model.TestConnectionCommand.ExecuteAsync(null);
        Assert.Equal("2", model.CameraCount);

        // Another address, which has no web interface: the test fails without exceptions
        model.Ip = "192.0.2.20";
        fakes.Recorder.Answer("frmUserLogin", null);
        await model.TestConnectionCommand.ExecuteAsync(null);
        Assert.True(model.TestResult.IsError);
        Assert.Equal(1, fakes.VideoChecks[^1].Channel);         // the video is tested on channel 1, not on the first one read before

        Assert.True(Start(model));
        Assert.Equal([(1, "Camera 1", "", 0, true), (2, "Camera 2", "", 1, true)], Cameras(config));
    });

    [Fact]
    public void A_network_error_during_the_test_ends_up_in_the_outcome_and_forgets_the_channels() => UiThread.Run(async () =>
    {
        var (fakes, model, config) = Open();
        FillRecorder(model);
        fakes.VideoFailure = new IOException("collegamento caduto");

        await model.TestConnectionCommand.ExecuteAsync(null);

        Assert.Equal(("Errore: collegamento caduto", true), (model.TestResult.Text, model.TestResult.IsError));
        Assert.Equal(1, fakes.Recorder.SessionsClosed);
        Assert.True(model.TestConnectionCommand.CanExecute(null));

        // The count filled in by the test stays, the list read does not: numbered cameras are saved
        Assert.True(Start(model));
        Assert.Equal(["Camera 1", "Camera 2"], config.Cameras.Select(c => c.Name));
    });

    // ------------------------------------------------------------------ Which cameras are saved

    [Fact]
    public void After_a_successful_test_the_recorder_cameras_are_saved_with_their_names() => UiThread.Run(async () =>
    {
        var (_, model, config) = Open();
        FillRecorder(model);
        await model.TestConnectionCommand.ExecuteAsync(null);

        Assert.True(Start(model));

        Assert.Equal([(1, "Ingresso", "Ingresso", 0, true), (2, "Cortile", "Cortile", 1, true)], Cameras(config));
        Assert.Equal(1, config.Layout.FocusCamera);
    });

    [Fact]
    public void With_an_invalid_count_after_the_test_the_recorder_list_applies() => UiThread.Run(async () =>
    {
        var (_, model, config) = Open();
        FillRecorder(model);
        await model.TestConnectionCommand.ExecuteAsync(null);
        model.CameraCount = "tante";

        Assert.True(Start(model));

        Assert.Equal(["Ingresso", "Cortile"], config.Cameras.Select(c => c.Name));
    });

    [Fact]
    public void A_count_changed_by_hand_after_the_test_wins_over_the_list() => UiThread.Run(async () =>
    {
        var (_, model, config) = Open();
        FillRecorder(model);
        await model.TestConnectionCommand.ExecuteAsync(null);
        model.CameraCount = " 3 ";

        Assert.True(Start(model));

        Assert.Equal([(1, "Camera 1", "", 0, true), (2, "Camera 2", "", 1, true), (3, "Camera 3", "", 2, true)], Cameras(config));
    });

    [Fact]
    public void The_recorder_cameras_are_saved_even_if_they_do_not_start_from_channel_1() => UiThread.Run(async () =>
    {
        var (fakes, model, config) = Open();
        FillRecorder(model);
        fakes.Recorder.Answer("frmNetDevCFG",
            """{"Result":0,"Data":{"NetChannelList":[{"IP":""},{"IP":"192.0.2.12"},{"IP":""},{"IP":"192.0.2.14"}]}}""");

        await model.TestConnectionCommand.ExecuteAsync(null);
        Assert.Equal(2, Assert.Single(fakes.VideoChecks).Channel);
        Assert.True(Start(model));

        // Channel 4 has no name on the recorder: the default one stays, with nothing remembered
        Assert.Equal([(2, "Cortile", "Cortile", 0, true), (4, "Camera 4", "", 1, true)], Cameras(config));
        Assert.Equal(2, config.Layout.FocusCamera);
    });

    [Fact]
    public void Without_a_test_the_count_typed_by_hand_is_saved()
    {
        var (_, model, config) = Open();
        model.Ip = "192.0.2.10";
        model.CameraCount = "6";

        Assert.True(Start(model));

        Assert.Equal(Enumerable.Range(1, 6), config.Cameras.Select(c => c.Channel));
        Assert.All(config.Cameras, c => Assert.Equal(($"Camera {c.Channel}", "", true, c.Channel - 1), (c.Name, c.RecorderName, c.Enabled, c.Position)));
        Assert.Equal(1, config.Layout.FocusCamera);
    }

    [Theory]
    [InlineData("4")]          // equal to the ones there are
    [InlineData("0")]
    [InlineData("65")]
    [InlineData("")]
    [InlineData("quattro")]
    public void Without_a_test_an_equal_or_invalid_count_leaves_the_list_as_it_is(string typed)
    {
        var config = Config();
        config.Cameras[2].Name = "Garage";
        config.Layout.FocusCamera = 3;
        var (_, model, _) = Open(config);
        model.Ip = "192.0.2.10";
        model.CameraCount = typed;

        Assert.True(Start(model));

        Assert.Equal(["Camera 1", "Camera 2", "Garage", "Camera 4"], config.Cameras.Select(c => c.Name));
        Assert.Equal(3, config.Layout.FocusCamera);
    }

    [Fact]
    public void The_maximum_by_hand_is_64_cameras()
    {
        var (_, model, config) = Open();
        model.Ip = "192.0.2.10";
        model.CameraCount = FirstRunViewModel.MaxCameras.ToString(System.Globalization.CultureInfo.InvariantCulture);

        Assert.True(Start(model));

        Assert.Equal(64, config.Cameras.Count);
    }

    // ------------------------------------------------------------------ Saving and closing

    [Fact]
    public void Save_and_start_writes_address_ports_credentials_and_address_templates()
    {
        var config = Config();
        config.Nvr.HttpPort = 8080;
        var (_, model, _) = Open(config);
        FillRecorder(model);
        model.SelectedPreset = model.Presets[1];
        model.RtspPort = " 8554 ";

        Assert.True(Start(model));

        Assert.Equal(("192.0.2.10", 8554, 8080, "admin", "prova"),
            (config.Nvr.Ip, config.Nvr.Port, config.Nvr.HttpPort, config.Nvr.Username, config.Nvr.Password));
        Assert.Equal((model.Presets[1].MainTemplate, model.Presets[1].SubTemplate), (config.RtspUrlTemplate, config.RtspUrlTemplateSub));
    }

    [Fact]
    public void Save_and_start_with_invalid_ports_keeps_the_previous_ones()
    {
        var config = Config();
        config.Nvr.HttpPort = 8080;
        var (_, model, _) = Open(config);
        model.Ip = "192.0.2.10";
        model.RtspPort = "0";
        model.HttpPort = "porta";

        Assert.True(Start(model));

        Assert.Equal((554, 8080), (config.Nvr.Port, config.Nvr.HttpPort));
    }

    [Fact]
    public void Save_and_start_without_an_address_warns_does_not_close_and_writes_nothing()
    {
        var (_, model, config) = Open();
        var before = JsonSerializer.Serialize(config);
        var missing = 0;
        model.AddressMissing += (_, _) => missing++;
        model.Ip = "  ";
        model.CameraCount = "6";

        Assert.False(Start(model));

        Assert.Equal(1, missing);
        Assert.Equal(before, JsonSerializer.Serialize(config));
    }

    [Fact]
    public void Set_up_later_closes_without_saving_and_does_not_touch_the_configuration()
    {
        var (_, model, config) = Open();
        var before = JsonSerializer.Serialize(config);
        FillRecorder(model);
        model.CameraCount = "6";
        var closed = new List<bool>();
        model.CloseRequested += (_, e) => closed.Add(e.Saved);

        model.SkipCommand.Execute(null);

        Assert.Equal([false], closed);
        Assert.Equal(before, JsonSerializer.Serialize(config));
    }

    // ------------------------------------------------------------------ Network search

    [Fact]
    public void The_search_brings_the_addresses_found_by_the_pool_threads_onto_the_UI_thread() => UiThread.Run(async () =>
    {
        var (fakes, model, _) = Open();
        var uiThread = Environment.CurrentManagedThreadId;
        var addedOn = new List<int>();
        model.Devices.CollectionChanged += (_, _) => addedOn.Add(Environment.CurrentManagedThreadId);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fakes.Scan = (progress, _) => Task.Run(async () =>
        {
            progress.Status.Report("Scansione 192.0.2.0/24...");
            progress.DeviceFound.Report("192.0.2.21");
            progress.Percent.Report(40);
            reached.SetResult();
            await release.Task;
            progress.DeviceFound.Report("192.0.2.22");
            progress.Status.Report("Scansione completata");
            progress.Percent.Report(100);
        });

        var scan = model.ScanCommand.ExecuteAsync(null);
        await reached.Task;
        await Task.Yield();                                     // the queued updates reach this thread
        Assert.True(model.IsScanning);
        Assert.True(model.HasScanned);
        Assert.False(model.ScanCommand.CanExecute(null));
        release.SetResult();
        await scan;

        Assert.Equal(["192.0.2.21", "192.0.2.22"], model.Devices);
        Assert.All(addedOn, id => Assert.Equal(uiThread, id));
        Assert.Equal(("Scansione completata", 100, false), (model.ScanStatus, model.ScanPercent, model.IsScanning));
        Assert.True(model.ScanCommand.CanExecute(null));

        model.SelectedDevice = "192.0.2.22";
        Assert.Equal("192.0.2.22", model.Ip);

        // A new search starts again from an empty list
        fakes.Scan = (_, _) => Task.CompletedTask;
        await model.ScanCommand.ExecuteAsync(null);
        Assert.Empty(model.Devices);
        Assert.Equal(0, model.ScanPercent);
    });

    [Fact]
    public void Closing_the_window_cancels_the_search_without_errors() => UiThread.Run(async () =>
    {
        var (fakes, model, _) = Open();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken seen = default;
        fakes.Scan = async (_, token) =>
        {
            seen = token;
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
        };

        var scan = model.ScanCommand.ExecuteAsync(null);
        await started.Task;
        model.Dispose();
        await scan;

        Assert.True(seen.IsCancellationRequested);
        Assert.False(model.IsScanning);
    });
}
