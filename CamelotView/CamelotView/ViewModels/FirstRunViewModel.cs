using System.Collections.ObjectModel;
using System.Globalization;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CamelotView.ViewModels;

/// <summary>The first-run wizard closes: saved ("Save and start") or postponed ("Set up later").</summary>
public sealed class FirstRunClosingEventArgs(bool saved) : EventArgs
{
    public bool Saved { get; } = saved;
}

/// <summary>
/// The first-run wizard: address, ports and credentials of the recorder, brand and model
/// (the RTSP address templates), search of the devices on the network, connection test with
/// channel detection, number of cameras.
///
/// The fields stay text, as in the Settings: an invalid port is not an error on screen,
/// the previous one or the default one is used (<see cref="SettingsInput"/>). The configuration
/// received is written only with "Save and start", then closing is requested
/// (<see cref="CloseRequested"/>); whoever opened the window saves to file.
///
/// Created and used from the UI thread. The updates of the network search are born on the
/// pool threads and come back to this thread through <see cref="Progress{T}"/>, created
/// when the search starts (see <see cref="DiscoveryProgress"/>).
/// </summary>
public sealed partial class FirstRunViewModel : ObservableObject, IDisposable
{
    /// <summary>The maximum number of cameras that can be entered by hand.</summary>
    public const int MaxCameras = 64;

    private readonly AppConfig _config;
    private readonly FirstRunEffects _effects;
    private CancellationTokenSource? _scanCts;

    /// <summary>
    /// The model chosen last. An empty selection does not clear it: the box does not
    /// produce one by hand, and the last model seen by the user is always saved.
    /// </summary>
    private RtspTemplatePreset? _preset;

    /// <summary>Channels read from the recorder (with the real names) in the last successful test; null if it failed.</summary>
    private List<ChannelInfo>? _detected;

    public FirstRunViewModel(AppConfig config, FirstRunEffects effects)
    {
        _config = config;
        _effects = effects;

        // The fields first, then the model: choosing the model compares the port typed with
        // the one of the configuration
        Ip = config.Nvr.Ip;
        RtspPort = config.Nvr.Port.ToString(CultureInfo.InvariantCulture);
        HttpPort = config.Nvr.HttpPort.ToString(CultureInfo.InvariantCulture);
        User = config.Nvr.Username;
        Password = config.Nvr.Password;
        CameraCount = config.Cameras.Count.ToString(CultureInfo.InvariantCulture);
        PresetNotes = ScanStatus = string.Empty;

        // The first model (Comelit), the default one
        SelectedPreset = Presets[0];
    }

    /// <summary>Asks to close the window: with the configuration written or without.</summary>
    public event EventHandler<FirstRunClosingEventArgs>? CloseRequested;

    /// <summary>"Save and start" without an address: the window warns and stays open.</summary>
    public event EventHandler? AddressMissing;

    // ------------------------------------------------------------------ Fields

    [ObservableProperty]
    public partial string Ip { get; set; }

    [ObservableProperty]
    public partial string RtspPort { get; set; }

    [ObservableProperty]
    public partial string HttpPort { get; set; }

    [ObservableProperty]
    public partial string User { get; set; }

    /// <summary>
    /// The password as typed in the field. It does not notify changes: the password box
    /// does not support data binding, the window copies it back and forth by hand.
    /// </summary>
    public string Password { get; set; }

    /// <summary>How many cameras: typed by the user or filled in by a successful test.</summary>
    [ObservableProperty]
    public partial string CameraCount { get; set; }

    public IReadOnlyList<RtspTemplatePreset> Presets { get; } = RtspTemplatePresets.All;

    [ObservableProperty]
    public partial RtspTemplatePreset? SelectedPreset { get; set; }

    [ObservableProperty]
    public partial string PresetNotes { get; private set; }

    // ------------------------------------------------------------------ Network search

    /// <summary>The addresses found by the last search.</summary>
    public ObservableCollection<string> Devices { get; } = [];

    /// <summary>The address chosen in the list: it goes into the "IP address" field.</summary>
    [ObservableProperty]
    public partial string? SelectedDevice { get; set; }

    /// <summary>True during a search: the progress bar is visible.</summary>
    [ObservableProperty]
    public partial bool IsScanning { get; private set; }

    /// <summary>True from the first search on: the device list is visible.</summary>
    [ObservableProperty]
    public partial bool HasScanned { get; private set; }

    [ObservableProperty]
    public partial int ScanPercent { get; private set; }

    [ObservableProperty]
    public partial string ScanStatus { get; private set; }

    // ------------------------------------------------------------------ Connection test

    /// <summary>The outcome of the connection test.</summary>
    public OutcomeLine TestResult { get; } = new();

    /// <summary>Cancels a search in progress (window closed).</summary>
    public void Dispose()
    {
        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = null;
    }

    partial void OnSelectedPresetChanged(RtspTemplatePreset? value)
    {
        if (value == null) return;

        var previous = _preset;
        _preset = value;
        PresetNotes = value.Notes;

        // On opening the port is the one of the configuration and it stays: a saved port different
        // from the default one is a choice of the user. Afterwards, the RTSP port follows the model only
        // if it was still the one of the previous model
        if (previous != null && SettingsInput.TryParseInt(RtspPort, out var currentPort) && currentPort == previous.DefaultRtspPort)
            RtspPort = value.DefaultRtspPort.ToString(CultureInfo.InvariantCulture);
    }

    partial void OnSelectedDeviceChanged(string? value)
    {
        if (value != null) Ip = value;
    }

    /// <summary>
    /// "Find devices on the network". Disabled while the search is in progress; an error other than
    /// the cancellation reaches the general handler, as when the search was in the window code.
    /// </summary>
    [RelayCommand]
    private async Task ScanAsync()
    {
        IsScanning = true;
        HasScanned = true;
        ScanPercent = 0;
        Devices.Clear();

        _scanCts?.Cancel();
        _scanCts?.Dispose();
        var cts = _scanCts = new CancellationTokenSource();

        // Created here, on the UI thread: they deliver the updates on this thread
        var progress = new DiscoveryProgress(
            new Progress<string>(Devices.Add),
            new Progress<int>(percent => ScanPercent = percent),
            new Progress<string>(status => ScanStatus = status));
        try
        {
            await _effects.ScanNetwork(progress, cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Search cancelled (window closed)
        }
        finally
        {
            IsScanning = false;
        }
    }

    /// <summary>
    /// "Test connection and detect channels": one login to the recorder (session always closed),
    /// the channels read, then the video check on the first channel, which answers even when
    /// there is no web interface. Disabled while the test is in progress.
    /// </summary>
    [RelayCommand]
    private async Task TestConnectionAsync()
    {
        var ip = Ip.Trim();
        if (ip.Length == 0)
        {
            TestResult.Failed(SetupText.TestNoAddress);
            return;
        }

        var target = Target(ip);
        TestResult.Progress(SetupText.TestInProgress);
        try
        {
            using var api = _effects.OpenRecorder(target);
            var (success, message) = await api.TestConnectionAsync();
            if (success)
            {
                await ReadChannelsAsync(api, message);
            }
            else
            {
                // The list too: otherwise "Save and start" would save the channels of the previous
                // test, perhaps made on another address
                _detected = null;
                TestResult.Failed(message);
            }

            var video = await _effects.CheckVideo(target, FirstChannel, CancellationToken.None);
            TestResult.Append(Environment.NewLine + video);
        }
        catch (Exception ex) when (ExpectedFailures.IsDeviceRequest(ex))
        {
            Log.Warning("FirstRun", "Connection test failed", ex);
            _detected = null;
            TestResult.Failed(TextLookup.Format(SetupText.TestError, ex.Message));
        }
    }

    /// <summary>The channels of the recorder: those with an assigned camera are configured, if the recorder says so.</summary>
    private async Task ReadChannelsAsync(NvrApiService api, string message)
    {
        var channels = await api.GetChannelsAsync();
        var bound = channels.Where(c => c.HasIpc).ToList();
        _detected = bound.Count > 0 ? bound : channels;

        var count = _detected.Count;
        if (count == 0)
        {
            TestResult.Succeeded(message);
            return;
        }

        CameraCount = count.ToString(CultureInfo.InvariantCulture);
        var outOf = bound.Count > 0 && bound.Count < channels.Count ? TextLookup.Format(SetupText.OutOfChannels, channels.Count) : string.Empty;
        TestResult.Succeeded(TextLookup.Format(TextLookup.Plural(count, SetupText.ChannelsToConfigureOne, SetupText.ChannelsToConfigureMany), message, count, outOf));
    }

    /// <summary>The channel the video is tested on: the first read from the recorder, otherwise the first.</summary>
    private int FirstChannel => _detected is { Count: > 0 } list ? list[0].Channel : 1;

    /// <summary>
    /// The recorder as the fields describe it (not saved yet): ports 554 and 80 if invalid,
    /// the address templates of the chosen model.
    /// </summary>
    private AppConfig Target(string ip) => new()
    {
        Nvr = new NvrConfig
        {
            Ip = ip,
            Port = SettingsInput.TryParsePort(RtspPort, out var rtspPort) ? rtspPort : 554,
            HttpPort = SettingsInput.TryParsePort(HttpPort, out var httpPort) ? httpPort : 80,
            Username = User.Trim(),
            Password = Password
        },
        RtspUrlTemplate = _preset?.MainTemplate ?? _config.RtspUrlTemplate,
        RtspUrlTemplateSub = _preset?.SubTemplate ?? _config.RtspUrlTemplateSub
    };

    // ------------------------------------------------------------------ Closing

    /// <summary>
    /// "Save and start": without an address it warns and does not close; otherwise it writes the
    /// fields into the configuration received and asks to close with saving.
    /// </summary>
    [RelayCommand]
    private void Start()
    {
        var ip = Ip.Trim();
        if (ip.Length == 0)
        {
            AddressMissing?.Invoke(this, EventArgs.Empty);
            return;
        }

        ApplyRecorder(ip);
        ApplyCameras();
        CloseRequested?.Invoke(this, new FirstRunClosingEventArgs(saved: true));
    }

    /// <summary>"Set up later": the configuration is not touched.</summary>
    [RelayCommand]
    private void Skip() => CloseRequested?.Invoke(this, new FirstRunClosingEventArgs(saved: false));

    /// <summary>Address, ports (an invalid one leaves the previous one), credentials and address templates.</summary>
    private void ApplyRecorder(string ip)
    {
        _config.Nvr.Ip = ip;
        if (SettingsInput.TryParsePort(RtspPort, out var rtspPort)) _config.Nvr.Port = rtspPort;
        if (SettingsInput.TryParsePort(HttpPort, out var httpPort)) _config.Nvr.HttpPort = httpPort;
        _config.Nvr.Username = User.Trim();
        _config.Nvr.Password = Password;

        if (_preset != null)
        {
            _config.RtspUrlTemplate = _preset.MainTemplate;
            _config.RtspUrlTemplateSub = _preset.SubTemplate;
        }
    }

    /// <summary>
    /// The cameras: the list read from the recorder, if the test succeeded (with the real names);
    /// otherwise the number entered by hand, because recorders of other brands do not answer
    /// the test. A number changed by hand after the test wins over the list. An invalid number
    /// (or above <see cref="MaxCameras"/>), or equal to the cameras already there, without a list
    /// read, leaves the list as it is.
    /// </summary>
    private void ApplyCameras()
    {
        int? typed = SettingsInput.TryParseChannelCount(CameraCount, out var count) ? count : null;
        if (_detected is { Count: > 0 } detected && (typed == null || typed == detected.Count))
            SetCameras(detected, fromRecorder: true);
        else if (typed is int manual && manual != _config.Cameras.Count)
            SetCameras(Enumerable.Range(1, manual).Select(i => new ChannelInfo { Channel = i, Name = $"Camera {i}" }).ToList(), fromRecorder: false);
    }

    private void SetCameras(List<ChannelInfo> channels, bool fromRecorder)
    {
        _config.Cameras = channels
            .Select((c, idx) => new CameraConfig
            {
                Channel = c.Channel,
                Name = string.IsNullOrWhiteSpace(c.Name) ? $"Camera {c.Channel}" : c.Name,
                // The name read from the recorder is remembered: until the user changes it, it follows the changes made there
                RecorderName = fromRecorder && !CameraListSync.IsDefaultName(c.Name, c.Channel) ? c.Name.Trim() : string.Empty,
                Enabled = true,
                Position = idx
            })
            .ToList();
        _config.Layout.FocusCamera = _config.Cameras[0].Channel;
    }
}
