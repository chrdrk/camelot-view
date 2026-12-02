using System.IO;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CamelotView.ViewModels;

/// <summary>
/// The three Settings commands that talk to the recorder: "Test connection",
/// "NVR diagnostics" and "Refresh from recorder". All <b>read-only</b>, with the values
/// typed in the fields at that moment (even unsaved).
///
/// One at a time (<see cref="IsBusy"/> disables them all): each one makes a login, and the
/// recorder piles up the logins without a logout. The session is always closed at the end of the
/// command. A command that ends after the Settings have been reloaded
/// (<see cref="Reset"/>: "Cancel" and reopening) no longer writes anything: the list just loaded
/// is not touched by a test left half-way.
///
/// Used from the UI thread, like <see cref="DeviceViewModel"/>.
/// </summary>
public sealed partial class RecorderCommandsViewModel : ObservableObject
{
    private readonly SettingsEffects _effects;
    private readonly CameraListViewModel _cameras;
    private readonly Func<AppConfig> _target;
    private int _visit;

    /// <param name="effects">Session with the recorder, video check, report and opening of files.</param>
    /// <param name="cameras">The list to resync with the recorder.</param>
    /// <param name="target">
    /// The recorder as the fields describe it at that moment: address, ports (80 and 554 if
    /// invalid), credentials and video URL templates.
    /// </param>
    public RecorderCommandsViewModel(SettingsEffects effects, CameraListViewModel cameras, Func<AppConfig> target)
    {
        _effects = effects;
        _cameras = cameras;
        _target = target;
    }

    /// <summary>The outcome of "Test connection" and "NVR diagnostics", in the NVR tab.</summary>
    public OutcomeLine TestResult { get; } = new();

    /// <summary>True while one of the three commands is running: all three stay disabled.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestConnectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(RunDiagnosticsCommand))]
    [NotifyCanExecuteChangedFor(nameof(SyncFromRecorderCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>The Settings have been reloaded: empty outcome, and a command still running no longer writes.</summary>
    public void Reset()
    {
        _visit++;
        TestResult.Clear();
    }

    private bool CanRun() => !IsBusy;

    private bool IsCurrent(int visit) => visit == _visit;

    /// <summary>
    /// "Test connection": login, firmware, channel list (it resyncs the program's list,
    /// taking effect from "Save"), then the video check on the first channel, which answers even when
    /// there is no web interface.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task TestConnectionAsync()
    {
        var target = _target();
        if (string.IsNullOrEmpty(target.Nvr.Ip))
        {
            TestResult.Failed(SettingsText.EnterIpAddress);
            return;
        }

        var visit = _visit;
        IsBusy = true;
        TestResult.Progress(SettingsText.TestInProgress);
        try
        {
            using var api = _effects.OpenRecorder(target);
            var (success, message) = await api.TestConnectionAsync();
            if (success && IsCurrent(visit))
                message += await DescribeChannelsAsync(api, visit);
            if (!IsCurrent(visit)) return;

            if (success) TestResult.Succeeded(message);
            else TestResult.Failed(message);

            var video = await _effects.CheckVideo(target, _cameras.FirstChannel, CancellationToken.None);
            if (IsCurrent(visit)) TestResult.Append(Environment.NewLine + video);
        }
        catch (Exception ex) when (ExpectedFailures.IsDeviceRequest(ex))
        {
            Log.Warning("Settings", "Connection test failed", ex);
            if (IsCurrent(visit)) TestResult.Failed(TextLookup.Format(SettingsText.ErrorWithMessage, ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Channels read (real names and assigned cameras) and resync of the list, appended to the outcome of the test.</summary>
    private async Task<string> DescribeChannelsAsync(NvrApiService api, int visit)
    {
        var channels = await api.GetChannelsAsync();
        if (channels.Count == 0 || !IsCurrent(visit)) return string.Empty;

        var bound = channels.Count(c => c.HasIpc);
        var text = bound > 0 && bound < channels.Count
            ? " — " + TextLookup.Format(TextLookup.Plural(channels.Count, SettingsText.ChannelsWithCameraOne, SettingsText.ChannelsWithCameraMany), channels.Count, bound)
            : " — " + TextLookup.FormatCount(channels.Count, SettingsText.ChannelsDetectedOne, SettingsText.ChannelsDetectedMany);

        var plan = _cameras.ApplyRecorderChannels(channels, api.ChannelBindingsKnown);
        return text + " " + plan.Describe() + (plan.HasChanges ? " " + SettingsText.TakesEffectOnSave : string.Empty);
    }

    /// <summary>
    /// "NVR diagnostics": the reads of the report (no changes), the report saved in the
    /// log folder and opened with the associated program.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunDiagnosticsAsync()
    {
        var target = _target();
        if (string.IsNullOrEmpty(target.Nvr.Ip))
        {
            TestResult.Failed(SettingsText.EnterIpAddress);
            return;
        }

        var visit = _visit;
        IsBusy = true;
        TestResult.Progress(SettingsText.DiagnosticsInProgress);
        try
        {
            string report;
            using (var api = _effects.OpenRecorder(target))
                report = await NvrDiagnostics.RunAsync(api);

            var path = await _effects.SaveDiagnosticsReport(report);
            Log.Info("Settings", $"Diagnostics report saved: {path}");
            if (IsCurrent(visit)) TestResult.Succeeded(TextLookup.Format(SettingsText.ReportSaved, Path.GetFileName(path)));

            try
            {
                _effects.OpenWithShell(path);
            }
            catch (Exception ex) when (ExpectedFailures.IsProcessStart(ex))
            {
                Log.Warning("Settings", $"Opening the report failed: {ex.Message}");
            }
        }
        catch (Exception ex) when (ExpectedFailures.IsDeviceRequest(ex) || ExpectedFailures.IsFileSystem(ex))
        {
            Log.Error("Settings", "Diagnostics failed", ex);
            if (IsCurrent(visit)) TestResult.Failed(TextLookup.Format(SettingsText.ErrorWithMessage, ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// "Refresh from recorder" in the Cameras tab: rereads the list from the recorder
    /// (one login, read-only) and applies it to the list of the Settings.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task SyncFromRecorderAsync()
    {
        _cameras.ClearError();
        var target = _target();
        if (string.IsNullOrEmpty(target.Nvr.Ip))
        {
            _cameras.ShowInfo(SettingsText.RecorderAddressMissing);
            return;
        }

        var visit = _visit;
        IsBusy = true;
        _cameras.ShowInfo(SettingsText.ReadingRecorderList);
        try
        {
            using var api = _effects.OpenRecorder(target);
            var info = await ReadAndApplyAsync(api, visit);
            if (IsCurrent(visit)) _cameras.ShowInfo(info);
        }
        catch (Exception ex) when (ExpectedFailures.IsDeviceRequest(ex))
        {
            Log.Warning("Settings", $"Reading the list from the recorder failed: {ex.Message}");
            if (IsCurrent(visit)) _cameras.ShowInfo(TextLookup.Format(SettingsText.ReadFailed, ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Login, channel list and resync; returns the sentence for the user.</summary>
    private async Task<string> ReadAndApplyAsync(NvrApiService api, int visit)
    {
        if (!await api.LoginAsync())
            return api.DescribeLoginFailure();

        var channels = await api.GetChannelsAsync();
        if (channels.Count == 0)
            return SettingsText.RecorderNoChannels;
        if (!IsCurrent(visit))
            return string.Empty;

        var plan = _cameras.ApplyRecorderChannels(channels, api.ChannelBindingsKnown);
        return plan.Describe() + (plan.HasChanges ? " " + SettingsText.TakesEffectOnSave : string.Empty);
    }
}
