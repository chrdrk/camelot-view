using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>The dot of the status bar: how the streams of the cameras on screen are doing.</summary>
public enum StreamHealth
{
    /// <summary>No camera on screen.</summary>
    Idle,
    /// <summary>At least one stream in error.</summary>
    Error,
    /// <summary>All the streams on screen are connected.</summary>
    AllConnected,
    /// <summary>Some stream is not connected yet, none in error.</summary>
    Partial,
}

/// <summary>
/// The right part of the status bar of the main window: what the program is connected
/// to, how many streams on screen are connected, the last motion. It keeps the last known state
/// of each channel; which channels are on screen is told by the window, which has the tiles.
///
/// Created and used from the UI thread: the stream states come from LibVLC and the
/// window passes them here after bringing them onto its thread.
/// </summary>
public sealed partial class StatusBarViewModel : ObservableObject
{
    private readonly AppConfig _config;
    private readonly Dictionary<int, CameraStatus> _streams = new();

    public StatusBarViewModel(AppConfig config)
    {
        _config = config;
        ConnectionText = ConnectionLabel;
        MotionText = string.Empty;
    }

    /// <summary>Caption next to the dot: the source and, with cameras on screen, "connected/on screen streams".</summary>
    [ObservableProperty]
    public partial string ConnectionText { get; private set; }

    /// <summary>The color of the dot, as a datum: the window translates it with the theme brushes.</summary>
    [ObservableProperty]
    public partial StreamHealth Health { get; private set; }

    /// <summary>Last motion: highlighted during the motion, gray afterwards.</summary>
    [ObservableProperty]
    public partial string MotionText { get; private set; }

    /// <summary>True while the motion of the last event is in progress.</summary>
    [ObservableProperty]
    public partial bool IsMotionActive { get; private set; }

    /// <summary>What the program is connected to.</summary>
    public string ConnectionLabel =>
        !string.IsNullOrWhiteSpace(_config.Nvr.Ip) ? $"NVR {_config.Nvr.Ip}"
        : _config.IsConfigured ? LiveText.ConnectionDirectCameras
        : LiveText.ConnectionNotConfigured;

    /// <summary>Configuration changed: the caption goes back to the source only, until the stream count arrives.</summary>
    public void ResetConnection() => ConnectionText = ConnectionLabel;

    /// <summary>A stream has changed state.</summary>
    public void SetStreamStatus(int channel, CameraStatus status) => _streams[channel] = status;

    /// <summary>The tile of the channel has left the layout: its state no longer counts.</summary>
    public void ForgetStream(int channel) => _streams.Remove(channel);

    /// <summary>All the tiles have been closed.</summary>
    public void ForgetAllStreams() => _streams.Clear();

    /// <summary>
    /// Recomputes dot and caption from the channels on screen. Returns the warning to put in the left
    /// part of the bar when there are streams in error and the live view is shown, otherwise null.
    /// </summary>
    /// <param name="shownChannels">The channels that have a tile on screen.</param>
    /// <param name="liveVisible">True if the active view is the live view.</param>
    public string? Refresh(IReadOnlyCollection<int> shownChannels, bool liveVisible)
    {
        int connected = shownChannels.Count(c => _streams.TryGetValue(c, out var status) && status == CameraStatus.Connected);
        int errors = shownChannels.Count(c => _streams.TryGetValue(c, out var status) && status == CameraStatus.Error);

        Health = shownChannels.Count == 0 ? StreamHealth.Idle
               : errors > 0 ? StreamHealth.Error
               : connected == shownChannels.Count ? StreamHealth.AllConnected
               : StreamHealth.Partial;
        ConnectionText = shownChannels.Count == 0
            ? ConnectionLabel
            : TextLookup.Format(TextLookup.Plural(shownChannels.Count, LiveText.ConnectionStreamsOne, LiveText.ConnectionStreamsMany), ConnectionLabel, connected, shownChannels.Count);

        return liveVisible && errors > 0 ? TextLookup.FormatCount(errors, LiveText.StreamErrorsOne, LiveText.StreamErrorsMany) : null;
    }

    /// <summary>
    /// A motion event, of any channel (also outside the layout on screen).
    /// </summary>
    public void ShowMotion(int channel, bool active, DateTime at)
    {
        var name = _config.Cameras.FirstOrDefault(c => c.Channel == channel)?.Name ?? TextLookup.Format(LiveText.MotionCameraFallback, channel);
        MotionText = active
            ? TextLookup.Format(LiveText.MotionActive, name, at)
            : TextLookup.Format(LiveText.MotionLast, name, at);
        IsMotionActive = active;
    }
}
