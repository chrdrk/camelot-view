using System.ComponentModel;
using System.Text.Json;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// The Settings page without interface: the rule "takes effect on Save, with Cancel nothing
/// changes", the "recorder changed" flag field by field, the tolerant validation and the fields
/// that depend on others. The commands toward the recorder are in <see cref="SettingsRecorderCommandsTests"/>.
/// </summary>
public class SettingsViewModelTests
{
    private static string Json(AppConfig config) => JsonSerializer.Serialize(config);

    /// <summary>The model's close requests and "Save" rejections.</summary>
    private sealed class Events
    {
        public List<SettingsCloseEventArgs> Closed { get; } = [];
        public List<SettingsField> Rejected { get; } = [];

        public Events(SettingsViewModel model)
        {
            model.CloseRequested += (_, e) => Closed.Add(e);
            model.SaveRejected += (_, e) => Rejected.Add(e.Field);
        }
    }

    [Fact]
    public void Save_without_leaving_asks_for_saving_while_staying_in_Settings()
    {
        var config = FakeSettingsEffects.Config();
        var model = new FakeSettingsEffects().Model();
        var events = new Events(model);
        model.Load(config);

        model.ApplyCommand.Execute(null);
        var applied = Assert.Single(events.Closed);
        Assert.True(applied.Save);
        Assert.True(applied.StayOpen);

        // "Save and return to Live" instead asks to leave
        model.SaveCommand.Execute(null);
        Assert.False(events.Closed[1].StayOpen);

        // The same validations as "Save and return to Live": a wrong time stops this one too
        model.ScheduledExitTime = "25:00";
        model.ApplyCommand.Execute(null);
        Assert.Equal([SettingsField.ScheduledExitTime], events.Rejected);
        Assert.Equal(2, events.Closed.Count);
    }

    [Fact]
    public void After_a_Save_without_leaving_the_panel_restarts_from_the_saved_configuration()
    {
        var config = FakeSettingsEffects.Config();
        var model = new FakeSettingsEffects().Model();
        model.Load(config);

        // As the window does: it writes into the configuration and reloads the panel
        model.NvrIp = "192.0.2.77";
        Assert.True(model.SaveTo(config));
        model.Load(config);

        // From here a second save no longer sees a changed recorder, and Cancel does not
        // take back what has already been saved
        var events = new Events(model);
        model.ApplyCommand.Execute(null);
        Assert.False(Assert.Single(events.Closed).NvrChanged);
        Assert.Equal("192.0.2.77", config.Nvr.Ip);
        Assert.Equal("192.0.2.77", model.NvrIp);
    }

    [Fact]
    public void Opening_and_saving_without_touching_anything_leaves_the_configuration_identical()
    {
        var config = FakeSettingsEffects.Config();
        var before = Json(config);
        var model = new FakeSettingsEffects().Model();
        var events = new Events(model);

        model.Load(config);
        Assert.Equal(before, Json(config));                         // opening writes nothing

        model.SaveCommand.Execute(null);
        var closed = Assert.Single(events.Closed);
        Assert.True(closed.Save);
        Assert.False(closed.NvrChanged);

        Assert.False(model.SaveTo(config));
        Assert.Equal(before, Json(config));
    }

    [Fact]
    public void Cancel_changes_nothing_even_after_touching_everything()
    {
        var config = FakeSettingsEffects.Config();
        var before = Json(config);
        var effects = new FakeSettingsEffects();
        var model = effects.Model();
        var events = new Events(model);
        model.Load(config);

        foreach (var edit in Edits.Values) edit.Edit(model);
        model.CameraList.ApplyRecorderChannels(
            [new ChannelInfo { Channel = 1, Name = "Ingresso", IpcIp = "192.0.2.11" }, new ChannelInfo { Channel = 2, Name = "Cortile", IpcIp = "192.0.2.12" }],
            bindingsKnown: true);
        model.CameraList.FillDirectIpsCommand.Execute(null);
        model.CancelCommand.Execute(null);

        var closed = Assert.Single(events.Closed);
        Assert.False(closed.Save);
        Assert.False(closed.NvrChanged);
        Assert.Equal(before, Json(config));
        Assert.Empty(effects.AutostartChanges);                     // start with Windows changes only with Save
    }

    /// <summary>A field touched in the model, how the configuration changes, and whether the recorder counts as changed.</summary>
    public sealed record FieldEdit(Action<SettingsViewModel> Edit, Action<AppConfig> Expected, bool NvrChanged);

    private static readonly Dictionary<string, FieldEdit> Edits = new()
    {
        ["NvrIp"] = new(m => m.NvrIp = " 192.0.2.20 ", c => c.Nvr.Ip = "192.0.2.20", true),
        ["NvrRtspPort"] = new(m => m.NvrRtspPort = "8554", c => c.Nvr.Port = 8554, true),
        ["NvrHttpPort"] = new(m => m.NvrHttpPort = " 8080", c => c.Nvr.HttpPort = 8080, true),
        ["NvrUser"] = new(m => m.NvrUser = "operatore ", c => c.Nvr.Username = "operatore", true),
        ["NvrPassword"] = new(m => m.NvrPassword = "nuova ", c => c.Nvr.Password = "nuova ", true),
        ["UrlTemplateMain"] = new(m => m.UrlTemplateMain = " rtsp://{ip}/main ", c => c.RtspUrlTemplate = "rtsp://{ip}/main", true),
        ["UrlTemplateSub"] = new(m => m.UrlTemplateSub = "rtsp://{ip}/sub", c => c.RtspUrlTemplateSub = "rtsp://{ip}/sub", true),
        ["UrlTemplatePlayback"] = new(m => m.UrlTemplatePlayback = "rtsp://{ip}/rec", c => c.RtspPlaybackTemplate = "rtsp://{ip}/rec", false),
        ["ChannelCount"] = new(m => m.CameraList.ChannelCount = "3",
            c => c.Cameras.Add(new CameraConfig { Channel = 4, Name = "Camera 4", Position = 2 }), true),
        ["MotionMode"] = new(m => m.MotionMode = "pixel", c => c.MotionDetectionMode = "pixel", false),
        ["SoundEnabled"] = new(m => m.SoundEnabled = false, c => c.MotionSound.Enabled = false, false),
        ["SoundFile"] = new(m => m.SoundFile = " suono.wav ", c => c.MotionSound.File = "suono.wav", false),
        ["SoundVolume"] = new(m => m.SoundVolume = 34.6, c => c.MotionSound.Volume = 35, false),
        ["SoundInterval"] = new(m => m.SoundInterval = "90", c => c.MotionSound.MinIntervalSeconds = 90, false),
        ["AutostartDelay"] = new(m => m.AutostartDelay = "120", c => c.AutostartDelaySeconds = 120, false),
        ["StartFullscreen"] = new(m => m.StartFullscreen = false, c => c.StartFullscreen = false, false),
        ["HardwareDecoding"] = new(m => m.HardwareDecoding = true, c => c.HardwareDecoding = true, false),
        ["TitleBarAtBottom"] = new(m => m.TitleBarAtBottom = false, c => c.TitleBarAtBottom = false, false),
        ["ScheduledExitEnabled"] = new(m => m.ScheduledExitEnabled = false, c => c.ScheduledExit.Enabled = false, false),
        ["ScheduledExitTime"] = new(m => m.ScheduledExitTime = "6:05", c => c.ScheduledExit.Time = "06:05", false),
        ["ShutdownPc"] = new(m => m.ShutdownPc = false, c => c.ScheduledExit.ShutdownPc = false, false),
        ["CameraName"] = new(m => m.CameraList.Items[0].Name = " Ingresso ", c => c.Cameras[0].Name = "Ingresso", false),
        ["CameraEnabled"] = new(m => m.CameraList.Items[1].Enabled = true, c => c.Cameras[1].Enabled = true, false),
        ["CameraMotion"] = new(m => m.CameraList.Items[0].MotionDetectionEnabled = false, c => c.Cameras[0].MotionDetectionEnabled = false, false),
        ["CameraQuality"] = new(m => m.CameraList.Items[0].Quality = "Main", c => c.Cameras[0].Quality = "Main", false),
        ["CameraSensitivity"] = new(m => m.CameraList.Items[0].MotionSensitivity = 0.03, c => c.Cameras[0].MotionSensitivity = 0.03, false),
        ["CameraDirectIp"] = new(m => m.CameraList.Items[0].DirectIp = "192.0.2.21 ", c => c.Cameras[0].DirectIp = "192.0.2.21", false),
    };

    public static TheoryData<string> EditNames() => [.. Edits.Keys];

    [Theory]
    [MemberData(nameof(EditNames))]
    public void Each_field_touched_changes_only_that_field(string field)
    {
        var edit = Edits[field];
        var config = FakeSettingsEffects.Config();
        var expected = FakeSettingsEffects.Config();
        edit.Expected(expected);
        var model = new FakeSettingsEffects().Model();
        var events = new Events(model);
        model.Load(config);

        edit.Edit(model);
        model.SaveCommand.Execute(null);

        Assert.Equal(edit.NvrChanged, Assert.Single(events.Closed).NvrChanged);
        Assert.Equal(edit.NvrChanged, model.SaveTo(config));
        Assert.Equal(Json(expected), Json(config));
    }

    [Theory]
    [InlineData("NvrRtspPort", "abc")]
    [InlineData("NvrRtspPort", "0")]
    [InlineData("NvrRtspPort", "65536")]
    [InlineData("NvrHttpPort", "")]
    [InlineData("ChannelCount", "0")]
    [InlineData("ChannelCount", "65")]
    [InlineData("ChannelCount", "due")]
    [InlineData("SoundInterval", "x")]
    [InlineData("AutostartDelay", "")]
    public void An_invalid_number_leaves_the_previous_value_without_errors(string field, string text)
    {
        var config = FakeSettingsEffects.Config();
        var before = Json(config);
        var model = new FakeSettingsEffects().Model();
        var events = new Events(model);
        model.Load(config);

        switch (field)
        {
            case "NvrRtspPort": model.NvrRtspPort = text; break;
            case "NvrHttpPort": model.NvrHttpPort = text; break;
            case "ChannelCount": model.CameraList.ChannelCount = text; break;
            case "SoundInterval": model.SoundInterval = text; break;
            default: model.AutostartDelay = text; break;
        }
        model.SaveCommand.Execute(null);

        Assert.Empty(events.Rejected);
        Assert.False(Assert.Single(events.Closed).NvrChanged);
        Assert.False(model.SaveTo(config));
        Assert.Equal(before, Json(config));
    }

    [Theory]
    [InlineData("900", "5000", 600, 3600)]
    [InlineData("-5", "-1", 0, 0)]
    [InlineData(" 7 ", " 0 ", 7, 0)]
    public void Out_of_range_delay_and_interval_are_brought_back_within_limits(string delay, string interval, int expectedDelay, int expectedInterval)
    {
        var config = FakeSettingsEffects.Config();
        var model = new FakeSettingsEffects().Model();
        model.Load(config);

        model.AutostartDelay = delay;
        model.SoundInterval = interval;
        model.SaveTo(config);

        Assert.Equal((expectedDelay, expectedInterval), (config.AutostartDelaySeconds, config.MotionSound.MinIntervalSeconds));
    }

    [Fact]
    public void An_invalid_time_is_flagged_while_typing_and_stops_Save_on_its_tab()
    {
        var config = FakeSettingsEffects.Config();
        var model = new FakeSettingsEffects().Model();
        var events = new Events(model);
        model.Load(config);

        model.ScheduledExitTime = "25:00";
        Assert.True(model.ShowScheduledExitTimeError);
        model.SaveCommand.Execute(null);

        Assert.Equal([SettingsField.ScheduledExitTime], events.Rejected);
        Assert.Empty(events.Closed);
        Assert.True(model.ShowScheduledExitTimeError);

        model.ScheduledExitTime = "22:15";
        Assert.False(model.ShowScheduledExitTimeError);
        model.SaveCommand.Execute(null);
        Assert.True(Assert.Single(events.Closed).Save);
    }

    [Fact]
    public void With_the_scheduled_exit_off_the_time_does_not_count()
    {
        var config = FakeSettingsEffects.Config();
        var model = new FakeSettingsEffects().Model();
        var events = new Events(model);
        model.Load(config);

        model.ScheduledExitEnabled = false;
        model.ScheduledExitTime = "domani";
        Assert.False(model.ShowScheduledExitTimeError);
        model.SaveCommand.Execute(null);
        Assert.Empty(events.Rejected);
        Assert.Single(events.Closed);

        model.SaveTo(config);
        Assert.Equal((false, "23:30"), (config.ScheduledExit.Enabled, config.ScheduledExit.Time));
    }

    [Fact]
    public void On_opening_the_time_error_is_off_even_if_the_saved_time_is_invalid()
    {
        var config = FakeSettingsEffects.Config();
        config.ScheduledExit.Time = "99:99";       // written by hand in the file
        var model = new FakeSettingsEffects().Model();

        model.Load(config);
        Assert.False(model.ShowScheduledExitTimeError);

        // Safety net: saving anyway does not enable an exit at an unknown time
        model.SaveTo(config);
        Assert.Equal((false, "99:99"), (config.ScheduledExit.Enabled, config.ScheduledExit.Time));
    }

    [Fact]
    public void An_invalid_direct_IP_stops_Save_and_names_the_channel()
    {
        var config = FakeSettingsEffects.Config();
        var model = new FakeSettingsEffects().Model();
        var events = new Events(model);
        model.Load(config);

        model.CameraList.Items[1].DirectIp = " 192.0.2.13:554 ";
        model.SaveCommand.Execute(null);

        Assert.Equal([SettingsField.DirectIp], events.Rejected);
        Assert.Empty(events.Closed);
        Assert.StartsWith("CH3: «192.0.2.13:554» non è un indirizzo valido. Scrivi l'IP della telecamera", model.CameraList.Error, StringComparison.Ordinal);

        model.CameraList.Items[1].DirectIp = "telecamera-magazzino";      // a host name is fine
        model.SaveCommand.Execute(null);
        Assert.Equal("", model.CameraList.Error);
        Assert.Single(events.Closed);
    }

    [Fact]
    public void A_preset_fills_the_templates_and_changes_the_port_only_if_it_wants_another_one()
    {
        var preset = RtspTemplatePresets.All.First(p => p.DefaultRtspPort != 554);
        var model = new FakeSettingsEffects().Model();
        model.Load(FakeSettingsEffects.Config());

        model.SelectedPreset = preset;
        Assert.Equal((preset.MainTemplate, preset.SubTemplate, preset.Notes), (model.UrlTemplateMain, model.UrlTemplateSub, model.PresetNotes));
        Assert.Equal(preset.DefaultRtspPort.ToString(System.Globalization.CultureInfo.InvariantCulture), model.NvrRtspPort);

        // Badly written port: the preset does not touch it
        model.SelectedPreset = null;
        model.NvrRtspPort = "porta";
        model.SelectedPreset = preset;
        Assert.Equal("porta", model.NvrRtspPort);

        // On reopening: no preset chosen, no notes
        model.Load(FakeSettingsEffects.Config());
        Assert.Null(model.SelectedPreset);
        Assert.Equal(("", "554"), (model.PresetNotes, model.NvrRtspPort));
    }

    [Fact]
    public void The_sound_test_uses_the_field_and_the_volume_and_shows_the_reason_for_an_error()
    {
        var effects = new FakeSettingsEffects();
        var model = effects.Model();
        model.Load(FakeSettingsEffects.Config());

        model.SoundVolume = 72.4;
        model.TestSoundCommand.Execute(null);
        Assert.Equal(("avviso.wav", 72), effects.Sounds[^1]);
        Assert.Equal("", model.SoundMessage);

        effects.SoundFailure = "File non trovato";
        model.TestSoundCommand.Execute(null);
        Assert.Equal("File non trovato", model.SoundMessage);

        model.DefaultSoundCommand.Execute(null);
        Assert.Equal(("", ""), (model.SoundFile, model.SoundMessage));

        model.ChooseSoundFile("altro.wav");
        Assert.Equal("altro.wav", model.SoundFile);
    }

    [Fact]
    public void Start_with_Windows_is_read_on_opening_and_changes_only_on_saving()
    {
        var effects = new FakeSettingsEffects { Autostart = true };
        var model = effects.Model();
        var config = FakeSettingsEffects.Config();
        model.Load(config);
        Assert.True(model.AutostartEnabled);

        model.SaveTo(config);
        Assert.Empty(effects.AutostartChanges);                     // not changed: no write

        model.AutostartEnabled = false;
        Assert.Empty(effects.AutostartChanges);
        model.SaveTo(config);
        Assert.Equal([false], effects.AutostartChanges);
        Assert.Equal("", model.AutostartError);

        effects.AutostartFailure = "accesso negato";
        model.AutostartEnabled = true;
        model.SaveTo(config);
        Assert.Equal("Avvio automatico non modificato: accesso negato", model.AutostartError);

        model.Load(config);
        Assert.Equal("", model.AutostartError);
    }

    [Fact]
    public void Open_log_folder_opens_the_folder_and_an_error_does_not_stop_the_program()
    {
        var effects = new FakeSettingsEffects();
        var model = effects.Model();

        model.OpenLogsCommand.Execute(null);
        Assert.Equal([Log.LogDirectory], effects.Opened);

        effects.OpenFailure = new Win32Exception(2);
        model.OpenLogsCommand.Execute(null);                        // logged, not rethrown
    }

    [Fact]
    public void The_password_is_loaded_and_saved_exactly_as_written()
    {
        var config = FakeSettingsEffects.Config();
        var model = new FakeSettingsEffects().Model();
        model.Load(config);
        Assert.Equal("prova", model.NvrPassword);

        model.NvrPassword = " con spazi ";
        Assert.True(model.SaveTo(config));
        Assert.Equal(" con spazi ", config.Nvr.Password);
    }

    [Theory]
    [InlineData("554", true, 554)]
    [InlineData(" 65535 ", true, 65535)]
    [InlineData("0", false, 0)]
    [InlineData("65536", false, 0)]
    [InlineData("8O", false, 0)]
    [InlineData(null, false, 0)]
    public void Ports(string? text, bool valid, int port)
    {
        Assert.Equal(valid, SettingsInput.TryParsePort(text, out var parsed));
        Assert.Equal(port, parsed);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("  ", true)]
    [InlineData("192.0.2.50", true)]
    [InlineData(" telecamera-1 ", true)]
    [InlineData("192.0.2.50:554", false)]
    [InlineData("rtsp://192.0.2.50", false)]
    [InlineData("192.0.2 .50", false)]
    public void Direct_addresses(string text, bool valid) => Assert.Equal(valid, SettingsInput.IsValidDirectAddress(text));

    [Theory]
    [InlineData("1", true)]
    [InlineData("64", true)]
    [InlineData("0", false)]
    [InlineData("65", false)]
    public void Channel_count(string text, bool valid) => Assert.Equal(valid, SettingsInput.TryParseChannelCount(text, out _));
}
