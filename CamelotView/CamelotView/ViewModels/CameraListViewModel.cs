using System.Collections.ObjectModel;
using System.Globalization;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CamelotView.ViewModels;

/// <summary>
/// The camera list in the Settings ("Cameras" tab, plus the "Number of channels" of the
/// NVR tab): the working copy, the resync with the recorder and the "direct IPs". Everything
/// stays here until "Save" arrives (<see cref="ApplyTo"/>): with "Cancel" nothing changes.
/// </summary>
public sealed partial class CameraListViewModel : ObservableObject
{
    /// <summary>Names of the channels read from the recorder with the last read (channel → name).</summary>
    private readonly Dictionary<int, string> _detectedNames = [];

    /// <summary>
    /// Addresses of the cameras assigned to the channels, read from the recorder with the last read
    /// (channel → IP). They are used to fill in the "direct IPs".
    /// </summary>
    private readonly Dictionary<int, string> _detectedIps = [];

    public CameraListViewModel()
    {
        ChannelCount = string.Empty;
        Info = string.Empty;
        Error = string.Empty;
    }

    public ObservableCollection<CameraSettingsViewModel> Items { get; } = [];

    /// <summary>The "Number of channels" typed by hand: text, read tolerantly on save.</summary>
    [ObservableProperty]
    public partial string ChannelCount { get; set; }

    /// <summary>The message under the buttons of the Cameras tab.</summary>
    [ObservableProperty]
    public partial string Info { get; private set; }

    /// <summary>The error of the Cameras tab (an invalid direct IP); empty = none.</summary>
    [ObservableProperty]
    public partial string Error { get; private set; }

    /// <summary>The lowest channel in the list, 1 if the list is empty: it is the one the video is tested on.</summary>
    public int FirstChannel => Items.Count > 0 ? Items.Min(c => c.Channel) : 1;

    /// <summary>Copies the list of the configuration, in the order of the layout.</summary>
    public void Load(AppConfig config)
    {
        Items.Clear();
        foreach (var camera in config.Cameras.OrderBy(c => c.Position))
        {
            Items.Add(new CameraSettingsViewModel
            {
                Channel = camera.Channel,
                Name = camera.Name,
                Enabled = camera.Enabled,
                MotionDetectionEnabled = camera.MotionDetectionEnabled,
                Quality = camera.Quality,
                MotionSensitivity = camera.MotionSensitivity,
                DirectIp = camera.DirectIp,
                RecorderName = camera.RecorderName
            });
        }

        ChannelCount = config.Cameras.Count.ToString(CultureInfo.InvariantCulture);
        Info = string.Empty;
        Error = string.Empty;
        // The names read stay (they serve the channels added by the number), the addresses do not: as before
        _detectedIps.Clear();
    }

    /// <summary>Shows a message under the buttons of the tab.</summary>
    public void ShowInfo(string text) => Info = text;

    public void ClearError() => Error = string.Empty;

    /// <summary>
    /// True if all the direct IPs are empty or valid addresses. Otherwise the error names the
    /// first wrong channel: it would end up in an RTSP URL that never opens.
    /// </summary>
    public bool ValidateDirectAddresses()
    {
        var bad = Items.FirstOrDefault(c => !SettingsInput.IsValidDirectAddress(c.DirectIp));
        Error = bad == null
            ? string.Empty
            : TextLookup.Format(SettingsText.DirectIpInvalid, bad.Channel, bad.DirectIp.Trim());
        return bad == null;
    }

    /// <summary>
    /// True if the channel list differs from the one of the configuration: by a number typed by
    /// hand (if valid) or by channels added and removed by the resync.
    /// </summary>
    public bool ChannelsDifferFrom(AppConfig config)
    {
        if (SettingsInput.TryParseChannelCount(ChannelCount, out var desired) && desired != config.Cameras.Count) return true;
        return !Items.Select(vm => vm.Channel).ToHashSet().SetEquals(config.Cameras.Select(c => c.Channel));
    }

    /// <summary>"Save": list, options and number of channels into the configuration.</summary>
    public void ApplyTo(AppConfig config)
    {
        var edits = Items.Select(vm => new CameraEdit(vm.Channel, vm.Name, vm.RecorderName, vm.Enabled,
            vm.MotionDetectionEnabled, vm.Quality, vm.MotionSensitivity, vm.DirectIp)).ToList();
        CameraListEditor.Apply(config, edits, SettingsInput.TryParseChannelCount(ChannelCount, out var count) ? count : null, _detectedNames);
    }

    /// <summary>
    /// Resyncs the list with the one read from the recorder: adds the new cameras, removes the
    /// channels left without a camera, updates the names the user has not changed. Remembers
    /// the names and addresses read. Takes effect from "Save", with "Cancel" nothing changes.
    /// </summary>
    public CameraSyncPlan ApplyRecorderChannels(IReadOnlyList<ChannelInfo> channels, bool bindingsKnown)
    {
        _detectedNames.Clear();
        _detectedIps.Clear();
        foreach (var c in channels)
        {
            _detectedNames[c.Channel] = c.Name;
            if (!string.IsNullOrWhiteSpace(c.IpcIp))
                _detectedIps[c.Channel] = c.IpcIp.Trim();
        }

        var plan = CameraListSync.Plan(
            Items.Select(vm => new LocalCamera(vm.Channel, vm.Name, vm.RecorderName, vm.DirectIp)), channels, bindingsKnown);

        foreach (var vm in Items.Where(vm => plan.ToRemove.Contains(vm.Channel)).ToList())
            Items.Remove(vm);
        foreach (var added in plan.ToAdd)
            Items.Add(new CameraSettingsViewModel { Channel = added.Channel, Name = added.Name });
        foreach (var vm in Items)
        {
            if (plan.NewNames.TryGetValue(vm.Channel, out var name)) vm.Name = name;
            if (plan.RecorderNames.TryGetValue(vm.Channel, out var recorderName)) vm.RecorderName = recorderName;
        }

        // In channel order: a camera added in the middle of the numbering does not end up at the bottom
        var sorted = Items.OrderBy(vm => vm.Channel).ToList();
        for (int i = 0; i < sorted.Count; i++)
        {
            int from = Items.IndexOf(sorted[i]);
            if (from != i) Items.Move(from, i);
        }

        ChannelCount = Items.Count.ToString(CultureInfo.InvariantCulture);
        Log.Info("Settings", $"Recorder list: +{plan.ToAdd.Count} -{plan.ToRemove.Count} " +
                          $"names {plan.NewNames.Count}, names kept {plan.KeptNames.Count}, channels known {plan.BindingsKnown}");
        return plan;
    }

    /// <summary>
    /// "Fill direct IPs from NVR": the addresses the recorder has assigned to the channels,
    /// taken from the last read (no other session is opened here).
    /// </summary>
    [RelayCommand]
    private void FillDirectIps()
    {
        Error = string.Empty;
        if (_detectedIps.Count == 0)
        {
            Info = SettingsText.DirectIpsNotRead;
            return;
        }

        var filled = 0;
        foreach (var vm in Items)
        {
            if (_detectedIps.TryGetValue(vm.Channel, out var ip))
            {
                vm.DirectIp = ip;
                filled++;
            }
        }
        Info = TextLookup.FormatCount(filled, SettingsText.DirectIpsFilledOne, SettingsText.DirectIpsFilledMany);
    }

    /// <summary>"All via NVR": every channel goes back to the stream from the NVR.</summary>
    [RelayCommand]
    private void ClearDirectIps()
    {
        Error = string.Empty;
        foreach (var vm in Items)
            vm.DirectIp = string.Empty;
        Info = SettingsText.DirectIpsCleared;
    }
}
