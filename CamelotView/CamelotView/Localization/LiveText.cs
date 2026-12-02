using System.Resources;
using System.Runtime.CompilerServices;

namespace CamelotView.Localization;

/// <summary>
/// Texts of the main window and the live view: navigation rail, toolbar, layout bar, status bar,
/// camera tiles and their menu, scheduled exit. English in <c>LiveText.resx</c>, Italian in
/// <c>LiveText.it.resx</c>; the property name is the resource key.
/// </summary>
public static class LiveText
{
    private static readonly ResourceManager Resources = new(typeof(LiveText));

    // Navigation rail
    public static string NavLive => Get();
    public static string NavLiveTooltip => Get();
    public static string NavLayouts => Get();
    public static string NavLayoutsTooltip => Get();
    public static string NavRecordings => Get();
    public static string NavRecordingsTooltip => Get();
    public static string NavDevice => Get();
    public static string NavDeviceTooltip => Get();
    public static string NavSettings => Get();
    public static string NavSettingsTooltip => Get();

    // Live toolbar
    public static string FullscreenButton => Get();
    public static string FullscreenExitButton => Get();
    public static string FullscreenTooltip => Get();
    public static string PerformanceTestButton => Get();
    public static string PerformanceTestTooltip => Get();
    public static string ReconnectAllButton => Get();
    public static string ReconnectAllTooltip => Get();
    public static string LayoutLabel => Get();
    public static string CameraLabel => Get();
    public static string UnlockButton => Get();
    public static string LockButton => Get();
    public static string LockTooltip => Get();

    // Layout bar
    public static string MoreButton => Get();
    /// <summary>{0} = name of the layout on screen, which is not in the bar.</summary>
    public static string MoreButtonWithActive => Get();
    public static string MoreButtonTooltip => Get();
    /// <summary>{0} = layout name, {1} = kind of layout (lower case), {2} = shortcut number.</summary>
    public static string LayoutButtonTooltip => Get();

    // No device configured
    public static string NotConfiguredTitle => Get();
    public static string NotConfiguredHelp => Get();
    public static string OpenSettingsButton => Get();

    // Status bar
    public static string StatusReady => Get();
    public static string OpenLogButton => Get();
    public static string OpenLogTooltip => Get();
    /// <summary>{0} = seconds left.</summary>
    public static string StatusAutostartCountdown => Get();
    /// <summary>{0} = layout name, {1} = number of tiles (1).</summary>
    public static string StatusLayoutShownOne => Get();
    /// <summary>{0} = layout name, {1} = number of tiles (not 1).</summary>
    public static string StatusLayoutShownMany => Get();
    public static string StatusFullscreenHint => Get();
    public static string StatusFullscreenOff => Get();
    public static string StatusPerformanceTestNoCameras => Get();
    /// <summary>{0} = time of the exit, as configured (HH:mm).</summary>
    public static string StatusScheduledExitWarning => Get();
    public static string StatusReconnecting => Get();
    public static string StatusSettingsSaved => Get();
    /// <summary>{0} = error message.</summary>
    public static string StatusSwapError => Get();
    public static string CaptionRecordings => Get();
    public static string CaptionDevice => Get();
    public static string CaptionSettings => Get();
    public static string CaptionLayouts => Get();
    public static string ConnectionDirectCameras => Get();
    public static string ConnectionNotConfigured => Get();
    /// <summary>{0} = source, {1} = connected streams, {2} = streams on screen (1).</summary>
    public static string ConnectionStreamsOne => Get();
    /// <summary>{0} = source, {1} = connected streams, {2} = streams on screen (not 1).</summary>
    public static string ConnectionStreamsMany => Get();
    /// <summary>{0} = streams in error (1).</summary>
    public static string StreamErrorsOne => Get();
    /// <summary>{0} = streams in error (not 1).</summary>
    public static string StreamErrorsMany => Get();
    /// <summary>{0} = channel of a camera without a name.</summary>
    public static string MotionCameraFallback => Get();
    /// <summary>{0} = camera name, {1} = time of the event.</summary>
    public static string MotionActive => Get();
    /// <summary>{0} = camera name, {1} = time of the event.</summary>
    public static string MotionLast => Get();

    // Layout changes (status bar)
    /// <summary>{0} = name of the named layout.</summary>
    public static string PresetApplied => Get();
    /// <summary>{0} = name of the named layout.</summary>
    public static string PresetSaved => Get();
    /// <summary>{0} = channel.</summary>
    public static string MainCameraChanged => Get();
    /// <summary>{0}, {1} = names of the two cameras.</summary>
    public static string CamerasSwapped => Get();
    public static string LayoutLocked => Get();
    public static string LayoutUnlocked => Get();

    // Camera tile
    public static string TileMotionTooltip => Get();
    public static string TileMotionDetectedTooltip => Get();
    public static string TileNoSignal => Get();
    public static string TileError => Get();
    public static string TileDisconnected => Get();
    public static string TileAudioName => Get();
    public static string TileListenAudio => Get();
    public static string TileListenAudioOnlyThis => Get();
    public static string TileAudioOn => Get();
    public static string TileSnapshotName => Get();
    public static string TileSnapshotTooltip => Get();
    public static string TileSnapshotSavedAndCopied => Get();
    public static string TileSnapshotSaved => Get();
    public static string TileSnapshotFailedNoVideo => Get();
    public static string TileSnapshotFailed => Get();

    // Camera tile menu
    public static string MenuSnapshot => Get();
    public static string MenuOpenSnapshotFolder => Get();
    public static string MenuReconnect => Get();
    public static string MenuAudioOff => Get();
    public static string MenuBackToPreviousLayout => Get();
    public static string MenuEnlargeCamera => Get();
    public static string MenuExitFullscreen => Get();
    public static string MenuFullscreen => Get();
    public static string MenuSwapWith => Get();

    // Scheduled exit and system
    public static string ShutdownReason => Get();
    public static string GpuNotDetected => Get();
    /// <summary>{0} = graphics card name.</summary>
    public static string GpuInUse => Get();
    /// <summary>{0} = graphics card in use, {1} = the other ones, comma separated.</summary>
    public static string GpuInUseWithOthers => Get();

    private static string Get([CallerMemberName] string key = "") => TextLookup.Get(Resources, key);
}
