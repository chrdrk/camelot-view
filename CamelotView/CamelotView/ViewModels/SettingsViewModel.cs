using System.Globalization;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CamelotView.ViewModels;

/// <summary>The Settings close: with or without saving.</summary>
public sealed class SettingsCloseEventArgs(bool save, bool nvrChanged, bool stayOpen = false) : EventArgs
{
    public bool Save { get; } = save;

    /// <summary>True for "Save": it saves and stays in the Settings.</summary>
    public bool StayOpen { get; } = stayOpen;

    /// <summary>True if the NVR configuration (ip/ports/credentials/channels/templates) has changed.</summary>
    public bool NvrChanged { get; } = nvrChanged;
}

/// <summary>The field that stopped a save: the view takes the user there (tab and focus).</summary>
public enum SettingsField
{
    ScheduledExitTime,
    DirectIp,
}

public sealed class SettingsRejectedEventArgs(SettingsField field) : EventArgs
{
    public SettingsField Field { get; } = field;
}

/// <summary>An item of the language choice: the code to write in the configuration (null = same as Windows) and the name on screen.</summary>
public sealed record LanguageOption(string? Code, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// The "Settings" page: a working copy of the configuration, split into the tabs NVR,
/// Cameras (<see cref="CameraList"/>), Motion detection, Startup and exit, Advanced.
///
/// The rule of the page: <b>it takes effect from "Save", with "Cancel" nothing changes</b>. The model
/// copies the values with <see cref="Load"/> and writes them into the configuration only with
/// <see cref="SaveTo"/>, which the view calls after closing with save. The numeric fields
/// stay text: an invalid value is not an error on screen, on save the previous one
/// stays (tolerant validation, <see cref="SettingsInput"/>).
///
/// The commands to the recorder live in <see cref="Recorder"/>. Used from the
/// UI thread.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsEffects _effects;
    private AppConfig? _original;

    public SettingsViewModel(SettingsEffects effects)
    {
        _effects = effects;
        CameraList = new CameraListViewModel();
        Recorder = new RecorderCommandsViewModel(effects, CameraList, RecorderTarget);

        NvrIp = NvrRtspPort = NvrHttpPort = NvrUser = string.Empty;
        UrlTemplateMain = UrlTemplateSub = UrlTemplatePlayback = string.Empty;
        MotionMode = "metadata";
        SoundFile = SoundInterval = SoundMessage = string.Empty;
        AutostartDelay = AutostartError = string.Empty;
        ScheduledExitTime = string.Empty;
        PresetNotes = string.Empty;

        // "Same as Windows", then the interface languages, each with its name in its own language
        Languages = [new LanguageOption(null, SettingsText.LanguageSameAsWindows), .. AppLanguage.Supported.Select(code => new LanguageOption(code, NativeName(code)))];
        SelectedLanguage = Languages[0];
    }

    /// <summary>Asks to close the Settings ("Save" accepted or "Cancel").</summary>
    public event EventHandler<SettingsCloseEventArgs>? CloseRequested;

    /// <summary>"Save" refused: the field to fix.</summary>
    public event EventHandler<SettingsRejectedEventArgs>? SaveRejected;

    public CameraListViewModel CameraList { get; }

    public RecorderCommandsViewModel Recorder { get; }

    // ------------------------------------------------------------------ NVR

    [ObservableProperty]
    public partial string NvrIp { get; set; }

    [ObservableProperty]
    public partial string NvrRtspPort { get; set; }

    [ObservableProperty]
    public partial string NvrHttpPort { get; set; }

    [ObservableProperty]
    public partial string NvrUser { get; set; }

    /// <summary>
    /// The password as typed in the field. It does not notify changes: the password box
    /// does not support data binding, the view copies it back and forth by hand.
    /// </summary>
    public string NvrPassword { get; set; } = string.Empty;

    // ------------------------------------------------------------------ Motion detection

    /// <summary>"metadata" (recorder events) or "pixel" (frame analysis): the Tag of the items.</summary>
    [ObservableProperty]
    public partial string MotionMode { get; set; }

    [ObservableProperty]
    public partial bool SoundEnabled { get; set; }

    /// <summary>Path of the WAV file; empty = default sound.</summary>
    [ObservableProperty]
    public partial string SoundFile { get; set; }

    [ObservableProperty]
    public partial double SoundVolume { get; set; }

    /// <summary>Minimum seconds between two alerts, as text.</summary>
    [ObservableProperty]
    public partial string SoundInterval { get; set; }

    /// <summary>Why the sound test failed; empty = no error.</summary>
    [ObservableProperty]
    public partial string SoundMessage { get; private set; }

    // ------------------------------------------------------------------ Startup and exit

    /// <summary>The items of the language choice: "Same as Windows" and then <see cref="AppLanguage.Supported"/>.</summary>
    public IReadOnlyList<LanguageOption> Languages { get; }

    /// <summary>The chosen language; it takes effect from the next start-up. Null counts as "Same as Windows".</summary>
    [ObservableProperty]
    public partial LanguageOption? SelectedLanguage { get; set; }

    [ObservableProperty]
    public partial bool AutostartEnabled { get; set; }

    [ObservableProperty]
    public partial string AutostartDelay { get; set; }

    /// <summary>The shortcut in the Startup folder was not changed: the reason. Empty = no error.</summary>
    [ObservableProperty]
    public partial string AutostartError { get; private set; }

    [ObservableProperty]
    public partial bool StartFullscreen { get; set; }

    [ObservableProperty]
    public partial bool HardwareDecoding { get; set; }

    [ObservableProperty]
    public partial bool TitleBarAtBottom { get; set; }

    /// <summary>The scheduled exit; when off, time and "Also shut down the PC" stay disabled.</summary>
    [ObservableProperty]
    public partial bool ScheduledExitEnabled { get; set; }

    [ObservableProperty]
    public partial string ScheduledExitTime { get; set; }

    [ObservableProperty]
    public partial bool ShutdownPc { get; set; }

    /// <summary>
    /// Shows "Invalid time": it updates while the time is typed and when "Save"
    /// refuses it; at opening it is off.
    /// </summary>
    [ObservableProperty]
    public partial bool ShowScheduledExitTimeError { get; private set; }

    // ------------------------------------------------------------------ Advanced

    public IReadOnlyList<RtspTemplatePreset> Presets { get; } = RtspTemplatePresets.All;

    /// <summary>The chosen preset: choosing it fills in the URL templates. At opening none.</summary>
    [ObservableProperty]
    public partial RtspTemplatePreset? SelectedPreset { get; set; }

    [ObservableProperty]
    public partial string PresetNotes { get; private set; }

    [ObservableProperty]
    public partial string UrlTemplateMain { get; set; }

    [ObservableProperty]
    public partial string UrlTemplateSub { get; set; }

    [ObservableProperty]
    public partial string UrlTemplatePlayback { get; set; }

    // ------------------------------------------------------------------ Loading and saving

    /// <summary>Copies the configuration into the fields. The configuration is not touched.</summary>
    public void Load(AppConfig config)
    {
        _original = config;
        CameraList.Load(config);
        Recorder.Reset();

        NvrIp = config.Nvr.Ip;
        NvrRtspPort = config.Nvr.Port.ToString(CultureInfo.InvariantCulture);
        NvrHttpPort = config.Nvr.HttpPort.ToString(CultureInfo.InvariantCulture);
        NvrUser = config.Nvr.Username;
        NvrPassword = config.Nvr.Password;
        UrlTemplateMain = config.RtspUrlTemplate;
        UrlTemplateSub = config.RtspUrlTemplateSub;
        UrlTemplatePlayback = config.RtspPlaybackTemplate;

        MotionMode = string.Equals(config.MotionDetectionMode, "pixel", StringComparison.OrdinalIgnoreCase) ? "pixel" : "metadata";
        SoundEnabled = config.MotionSound.Enabled;
        SoundFile = config.MotionSound.File;
        SoundVolume = Math.Clamp(config.MotionSound.Volume, 0, MotionSoundService.MaxVolume);
        SoundInterval = config.MotionSound.MinIntervalSeconds.ToString(CultureInfo.InvariantCulture);
        SoundMessage = string.Empty;

        // An unknown value (or "auto") in the file counts as "Same as Windows"
        var language = AppLanguage.Normalize(config.Language);
        SelectedLanguage = Languages.FirstOrDefault(o => o.Code == language) ?? Languages[0];
        AutostartEnabled = _effects.IsAutostartEnabled();
        AutostartDelay = config.AutostartDelaySeconds.ToString(CultureInfo.InvariantCulture);
        AutostartError = string.Empty;
        StartFullscreen = config.StartFullscreen;
        TitleBarAtBottom = config.TitleBarAtBottom;
        HardwareDecoding = config.HardwareDecoding;
        ScheduledExitEnabled = config.ScheduledExit.Enabled;
        ScheduledExitTime = config.ScheduledExit.Time;
        ShutdownPc = config.ScheduledExit.ShutdownPc;
        ShowScheduledExitTimeError = false;

        // Do not show a stale preset: the user chooses explicitly
        SelectedPreset = null;
        PresetNotes = string.Empty;
    }

    /// <summary>
    /// Writes the fields into the configuration (called after closing with "Save"). Returns true if
    /// the NVR configuration (ip/ports/credentials/channels/templates) has changed.
    /// </summary>
    public bool SaveTo(AppConfig config)
    {
        // The comparison must be made BEFORE writing the values
        var nvrChanged = IsNvrChanged(config);

        config.Nvr.Ip = NvrIp.Trim();
        config.Nvr.Username = NvrUser.Trim();
        config.Nvr.Password = NvrPassword;
        if (SettingsInput.TryParsePort(NvrRtspPort, out var rtspPort)) config.Nvr.Port = rtspPort;
        if (SettingsInput.TryParsePort(NvrHttpPort, out var httpPort)) config.Nvr.HttpPort = httpPort;

        // Templates: empty ones stay empty, AppConfig.GetRtspUrl does the fallback
        config.RtspUrlTemplate = UrlTemplateMain.Trim();
        config.RtspUrlTemplateSub = UrlTemplateSub.Trim();
        config.RtspPlaybackTemplate = UrlTemplatePlayback.Trim();

        config.MotionDetectionMode = MotionMode == "pixel" ? "pixel" : "metadata";

        // Sound alert (invalid interval: the previous one stays)
        config.MotionSound.Enabled = SoundEnabled;
        config.MotionSound.File = SoundFile.Trim();
        config.MotionSound.Volume = (int)Math.Round(SoundVolume);
        if (SettingsInput.TryParseInt(SoundInterval, out var soundInterval))
            config.MotionSound.MinIntervalSeconds = Math.Clamp(soundInterval, 0, 3600);

        SaveStartup(config);

        // Cameras: list, options and number of channels (a resync with the recorder may
        // have added or removed channels also in the middle of the numbering)
        CameraList.ApplyTo(config);
        return nvrChanged;
    }

    /// <summary>Start with Windows, full screen, look of the tiles and scheduled exit.</summary>
    private void SaveStartup(AppConfig config)
    {
        // Language: it is written only if the choice has changed, so a value that already counts as
        // "Same as Windows" ("auto", unknown) stays as it is in the file
        var language = SelectedLanguage?.Code;
        if (language != AppLanguage.Normalize(config.Language))
            config.Language = language;

        if (SettingsInput.TryParseInt(AutostartDelay, out var delay))
            config.AutostartDelaySeconds = Math.Clamp(delay, 0, 600);

        // Start with Windows: shortcut in the Startup folder (independent of full screen)
        if (AutostartEnabled != _effects.IsAutostartEnabled())
        {
            var error = _effects.SetAutostart(AutostartEnabled);
            if (error != null) AutostartError = TextLookup.Format(SettingsText.AutostartNotChanged, error);
        }

        config.StartFullscreen = StartFullscreen;
        config.TitleBarAtBottom = TitleBarAtBottom;
        config.HardwareDecoding = HardwareDecoding;
        config.ScheduledExit.ShutdownPc = ShutdownPc;
        if (ScheduledExitConfig.TryParseTime(ScheduledExitTime, out var exitTime))
        {
            config.ScheduledExit.Time = $"{exitTime.Hours:D2}:{exitTime.Minutes:D2}";
            config.ScheduledExit.Enabled = ScheduledExitEnabled;
        }
        else
        {
            // Invalid time: an exit at an unknown time is not enabled
            // ("Save" already blocks the save, this is a safety net)
            if (ScheduledExitEnabled)
                Log.Warning("Settings", $"Invalid scheduled exit time \"{ScheduledExitTime}\": schedule disabled");
            config.ScheduledExit.Enabled = false;
        }
    }

    /// <summary>
    /// True if the recorder fields (address, ports, credentials, video URL templates,
    /// channels) differ from the given configuration. The playback URL template does not count.
    /// </summary>
    private bool IsNvrChanged(AppConfig config)
    {
        if (NvrIp.Trim() != config.Nvr.Ip) return true;
        if (NvrUser.Trim() != config.Nvr.Username) return true;
        if (NvrPassword != config.Nvr.Password) return true;

        if (SettingsInput.TryParsePort(NvrRtspPort, out var rtspPort) && rtspPort != config.Nvr.Port) return true;
        if (SettingsInput.TryParsePort(NvrHttpPort, out var httpPort) && httpPort != config.Nvr.HttpPort) return true;

        if (UrlTemplateMain.Trim() != config.RtspUrlTemplate) return true;
        if (UrlTemplateSub.Trim() != config.RtspUrlTemplateSub) return true;

        return CameraList.ChannelsDifferFrom(config);
    }

    /// <summary>The name of a language in the language itself, with a capital initial ("English", "Italiano").</summary>
    private static string NativeName(string code)
    {
        var culture = CultureInfo.GetCultureInfo(code);
        var name = culture.NativeName;
        return name.Length == 0 ? code : culture.TextInfo.ToUpper(name[0]) + name[1..];
    }

    /// <summary>The recorder as the fields describe it, for the commands that talk to it.</summary>
    private AppConfig RecorderTarget() => new()
    {
        Nvr = new NvrConfig
        {
            Ip = NvrIp.Trim(),
            Port = SettingsInput.TryParsePort(NvrRtspPort, out var rtspPort) ? rtspPort : 554,
            HttpPort = SettingsInput.TryParsePort(NvrHttpPort, out var httpPort) ? httpPort : 80,
            Username = NvrUser.Trim(),
            Password = NvrPassword
        },
        RtspUrlTemplate = UrlTemplateMain.Trim(),
        RtspUrlTemplateSub = UrlTemplateSub.Trim()
    };

    /// <summary>True if the time is valid or if the scheduled exit is off (the field is not used).</summary>
    private bool IsScheduledTimeValid() =>
        !ScheduledExitEnabled || ScheduledExitConfig.TryParseTime(ScheduledExitTime, out _);

    partial void OnScheduledExitTimeChanged(string value) => ShowScheduledExitTimeError = !IsScheduledTimeValid();

    partial void OnSelectedPresetChanged(RtspTemplatePreset? value)
    {
        if (value == null) return;

        UrlTemplateMain = value.MainTemplate;
        UrlTemplateSub = value.SubTemplate;
        PresetNotes = value.Notes;

        // The RTSP port changes only if the preset wants another one (Foscam case: 88)
        if (SettingsInput.TryParsePort(NvrRtspPort, out var currentPort) && currentPort != value.DefaultRtspPort)
            NvrRtspPort = value.DefaultRtspPort.ToString(CultureInfo.InvariantCulture);
    }

    // ------------------------------------------------------------------ Commands

    /// <summary>
    /// "Save and return to Live": refused if the scheduled exit time or a direct IP
    /// is not valid (the view goes to the field); otherwise it asks to close with save.
    /// </summary>
    [RelayCommand]
    private void Save() => RequestSave(stayOpen: false);

    /// <summary>"Save": as above, but staying in the Settings.</summary>
    [RelayCommand]
    private void Apply() => RequestSave(stayOpen: true);

    private void RequestSave(bool stayOpen)
    {
        if (!IsScheduledTimeValid())
        {
            ShowScheduledExitTimeError = true;
            SaveRejected?.Invoke(this, new SettingsRejectedEventArgs(SettingsField.ScheduledExitTime));
            return;
        }

        if (!CameraList.ValidateDirectAddresses())
        {
            SaveRejected?.Invoke(this, new SettingsRejectedEventArgs(SettingsField.DirectIp));
            return;
        }

        // No saving here (whoever receives the event does it, with SaveTo): only the fields are compared
        // with the configuration received by Load
        var nvrChanged = _original != null && IsNvrChanged(_original);
        CloseRequested?.Invoke(this, new SettingsCloseEventArgs(true, nvrChanged, stayOpen));
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(this, new SettingsCloseEventArgs(false, false));

    [RelayCommand]
    private void OpenLogs()
    {
        try
        {
            _effects.OpenWithShell(Log.LogDirectory);
        }
        catch (Exception ex) when (ExpectedFailures.IsProcessStart(ex))
        {
            Log.Warning("Settings", $"Cannot open the log folder: {ex.Message}");
        }
    }

    /// <summary>"Test": the sound given in the field at the slider volume, even with the alert off.</summary>
    [RelayCommand]
    private void TestSound() =>
        SoundMessage = _effects.PlaySoundPreview(SoundFile, (int)Math.Round(SoundVolume)) ?? string.Empty;

    /// <summary>"Default": goes back to the sound built into the application.</summary>
    [RelayCommand]
    private void DefaultSound() => ChooseSoundFile(string.Empty);

    /// <summary>The file chosen with "Browse…" (the view opens the choice window).</summary>
    public void ChooseSoundFile(string path)
    {
        SoundFile = path;
        SoundMessage = string.Empty;
    }
}
