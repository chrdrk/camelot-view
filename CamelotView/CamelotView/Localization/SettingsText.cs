using System.Resources;
using System.Runtime.CompilerServices;

namespace CamelotView.Localization;

/// <summary>
/// Texts of the Settings page and of what it produces: messages of its commands, the camera
/// list resync sentence, the sound alert and start-with-Windows errors, the manufacturer
/// presets and the NVR diagnostics report. English in <c>SettingsText.resx</c>, Italian in
/// <c>SettingsText.it.resx</c>; the property name is the resource key.
/// </summary>
public static class SettingsText
{
    private static readonly ResourceManager Resources = new(typeof(SettingsText));

    // Header of the page
    public static string PageTitle => Get();
    public static string PageHint => Get();
    public static string OpenLogsButton => Get();
    public static string CancelButton => Get();
    public static string ApplyButton => Get();
    public static string ApplyButtonTip => Get();
    public static string SaveButton => Get();

    // NVR tab
    public static string ConnectionSection => Get();
    public static string IpAddressLabel => Get();
    public static string RtspPortLabel => Get();
    public static string HttpPortLabel => Get();
    public static string UserLabel => Get();
    public static string PasswordLabel => Get();
    public static string ChannelCountLabel => Get();
    public static string ChannelCountTip => Get();
    public static string PasswordHint => Get();
    public static string CheckSection => Get();
    public static string TestConnectionButton => Get();
    public static string TestConnectionTip => Get();
    public static string DiagnosticsButton => Get();
    public static string DiagnosticsTip => Get();
    public static string TestHelp => Get();

    // Cameras tab
    public static string CamerasTab => Get();
    public static string CamerasHelp => Get();
    public static string SyncFromRecorderButton => Get();
    public static string SyncFromRecorderTip => Get();
    public static string FillDirectButton => Get();
    public static string FillDirectTip => Get();
    public static string ClearDirectButton => Get();
    public static string ClearDirectTip => Get();
    public static string CameraNameAccessible => Get();
    public static string CameraNameTip => Get();
    public static string CameraVisible => Get();
    public static string CameraMotion => Get();
    public static string QualityLabel => Get();
    public static string QualityAuto => Get();
    public static string QualityMain => Get();
    public static string QualitySub => Get();
    public static string DirectIpLabel => Get();
    public static string DirectIpTip => Get();

    // Messages of the Cameras tab
    /// <summary>{0} = channel number, {1} = the address as typed.</summary>
    public static string DirectIpInvalid => Get();
    public static string DirectIpsNotRead => Get();
    /// <summary>{0} = number of cameras (1).</summary>
    public static string DirectIpsFilledOne => Get();
    /// <summary>{0} = number of cameras (not 1).</summary>
    public static string DirectIpsFilledMany => Get();
    public static string DirectIpsCleared => Get();
    public static string RecorderAddressMissing => Get();
    public static string ReadingRecorderList => Get();
    /// <summary>{0} = the error.</summary>
    public static string ReadFailed => Get();
    public static string RecorderNoChannels => Get();

    // Outcome of the commands towards the recorder
    public static string EnterIpAddress => Get();
    public static string TestInProgress => Get();
    public static string DiagnosticsInProgress => Get();
    /// <summary>{0} = file name of the report.</summary>
    public static string ReportSaved => Get();
    /// <summary>{0} = the error.</summary>
    public static string ErrorWithMessage => Get();
    /// <summary>{0} = channels (1), {1} = channels with a camera.</summary>
    public static string ChannelsWithCameraOne => Get();
    /// <summary>{0} = channels (not 1), {1} = channels with a camera.</summary>
    public static string ChannelsWithCameraMany => Get();
    /// <summary>{0} = channels (1).</summary>
    public static string ChannelsDetectedOne => Get();
    /// <summary>{0} = channels (not 1).</summary>
    public static string ChannelsDetectedMany => Get();
    public static string TakesEffectOnSave => Get();

    // Camera list resync (the sentence after a read from the recorder)
    /// <summary>{0} = list of channels with name.</summary>
    public static string SyncAdded => Get();
    /// <summary>{0} = list of channels.</summary>
    public static string SyncRemoved => Get();
    /// <summary>{0} = list of channels with name.</summary>
    public static string SyncRenamed => Get();
    public static string SyncUnchanged => Get();
    /// <summary>{0} = list of channels with both names.</summary>
    public static string SyncKeptNames => Get();
    /// <summary>{0} = list of channels with both addresses.</summary>
    public static string SyncDirectIpMismatch => Get();
    public static string SyncBindingsUnknown => Get();
    /// <summary>{0} = channel, {1} = name.</summary>
    public static string SyncChannelName => Get();
    /// <summary>{0} = channel, {1} = name in the program, {2} = name on the recorder.</summary>
    public static string SyncKeptName => Get();
    /// <summary>{0} = channel, {1} = direct IP, {2} = address known to the recorder.</summary>
    public static string SyncDirectIpItem => Get();

    // Motion detection tab
    public static string MotionTab => Get();
    public static string EventSourceSection => Get();
    public static string MotionModeNvr => Get();
    public static string MotionModePixel => Get();
    public static string MotionModeHelp => Get();
    public static string SoundSection => Get();
    public static string SoundCheck => Get();
    public static string SoundLabel => Get();
    public static string SoundTestButton => Get();
    public static string SoundTestTip => Get();
    public static string SoundDefaultButton => Get();
    public static string SoundDefaultTip => Get();
    public static string BrowseButton => Get();
    public static string SoundFileTip => Get();
    public static string VolumeLabel => Get();
    public static string VolumeTip => Get();
    public static string SoundIntervalLabel => Get();
    public static string SoundIntervalTip => Get();
    public static string SecondsUnit => Get();
    public static string SoundHelp => Get();
    public static string SensitivitySection => Get();
    public static string SensitivityHelp => Get();
    public static string SoundDialogTitle => Get();
    public static string SoundDialogFilter => Get();

    // Sound alert: why a sound cannot be played as chosen
    /// <summary>{0} = path of the file.</summary>
    public static string SoundFileNotFound => Get();
    /// <summary>{0} = path of the file.</summary>
    public static string SoundNotWav => Get();
    /// <summary>{0} = the reason.</summary>
    public static string SoundVolumeNotAdjustable => Get();
    public static string SoundFileTooLarge => Get();
    public static string SoundNotPcm => Get();

    // Startup and exit tab
    public static string StartupTab => Get();
    public static string LanguageSection => Get();
    public static string LanguageSameAsWindows => Get();
    public static string LanguageHint => Get();
    public static string AutostartSection => Get();
    public static string AutostartCheck => Get();
    public static string AutostartDelayLabel => Get();
    public static string AutostartDelayTip => Get();
    public static string AutostartDelayUnit => Get();
    public static string AutostartHelp => Get();
    /// <summary>{0} = the reason.</summary>
    public static string AutostartNotChanged => Get();
    public static string FullscreenSection => Get();
    public static string FullscreenCheck => Get();
    public static string FullscreenHelp => Get();
    public static string TilesSection => Get();
    public static string HardwareDecodingCheck => Get();
    public static string HardwareDecodingHelp => Get();
    public static string TitleBarAtBottomCheck => Get();
    public static string TitleBarAtBottomHelp => Get();
    public static string ScheduledExitSection => Get();
    public static string ScheduledExitCheck => Get();
    public static string ScheduledExitTimeTip => Get();
    public static string ScheduledExitTimeError => Get();
    public static string ShutdownPcCheck => Get();
    public static string ScheduledExitHelp => Get();
    public static string ShutdownPcHelp => Get();

    // Start with Windows: the shortcut and why it could not be created
    public static string AutostartShortcutDescription => Get();
    public static string AutostartNoExecutablePath => Get();
    public static string AutostartNoWScript => Get();

    // Advanced tab
    public static string AdvancedTab => Get();
    public static string UrlFormatSection => Get();
    public static string UrlFormatHelp => Get();
    public static string PresetLabel => Get();
    public static string MainTemplateLabel => Get();
    public static string SubTemplateLabel => Get();
    public static string PlaybackTemplateLabel => Get();
    public static string TemplatePlaceholdersHelp => Get();

    // Manufacturer presets (Advanced tab and first-run wizard)
    /// <summary>{0} = manufacturer.</summary>
    public static string PresetSingleCamera => Get();
    /// <summary>{0} = manufacturer.</summary>
    public static string PresetCamera => Get();
    public static string PresetNoteComelit => Get();
    public static string PresetNoteHikvision => Get();
    public static string PresetNoteHikvisionCamera => Get();
    public static string PresetNoteLorex => Get();
    public static string PresetNoteImou => Get();
    public static string PresetNoteReolink => Get();
    public static string PresetNoteTapo => Get();
    public static string PresetNoteFoscam => Get();
    public static string PresetNoteAxis => Get();
    public static string PresetNoteVivotek => Get();

    // NVR diagnostics report (a text file saved in the log folder)
    /// <summary>{0} = date and time (yyyyMMdd-HHmmss).</summary>
    public static string ReportFileName => Get();
    /// <summary>{0} = address of the recorder, {1} = date and time.</summary>
    public static string ReportTitle => Get();
    public static string ReportReadOnly => Get();
    public static string ReportLoginFailed => Get();
    public static string ReportSessionReused => Get();
    /// <summary>{0} = kind of failure, {1} = its description.</summary>
    public static string ReportCannotContinue => Get();
    /// <summary>{0} = milliseconds.</summary>
    public static string ReportTotalDuration => Get();
    public static string ReportDeviceHeader => Get();
    public static string ReportType => Get();
    public static string ReportCompatibility => Get();
    public static string ReportSerial => Get();
    public static string ReportChannels => Get();
    public static string ReportPorts => Get();
    public static string ReportAlarms => Get();
    public static string ReportSmart => Get();
    public static string ReportSupported => Get();
    public static string ReportNo => Get();
    public static string ReportDeclaredIps => Get();
    public static string ReportChannelsHeader => Get();
    public static string ReportNoCamera => Get();
    /// <summary>{0} = channels (1), {1} = channels with a camera.</summary>
    public static string ReportChannelsTotalOne => Get();
    /// <summary>{0} = channels (not 1), {1} = channels with a camera.</summary>
    public static string ReportChannelsTotalMany => Get();
    public static string ReportDisksHeader => Get();
    /// <summary>{0} = disk number, {1} = capacity, {2} = free space (GB), {3} = status code, {4} = recording or not.</summary>
    public static string ReportDisk => Get();
    public static string ReportRecording => Get();
    public static string ReportNotRecording => Get();
    public static string ReportNoDisk => Get();
    public static string ReportSessionsHeader => Get();
    public static string ReportLocal => Get();
    public static string ReportRemote => Get();
    /// <summary>{0} = time of the last login, as the recorder writes it.</summary>
    public static string ReportLastLogin => Get();
    /// <summary>{0} = entries (1).</summary>
    public static string ReportSessionsTotalOne => Get();
    /// <summary>{0} = entries (not 1).</summary>
    public static string ReportSessionsTotalMany => Get();
    public static string ReportMotionHeader => Get();
    public static string ReportReadFailed => Get();
    public static string ReportMotionOn => Get();
    public static string ReportMotionOff => Get();
    /// <summary>{0} = sensitivity, {1} = columns, {2} = rows, {3} = active cells.</summary>
    public static string ReportMotion => Get();

    private static string Get([CallerMemberName] string key = "") => TextLookup.Get(Resources, key);
}
