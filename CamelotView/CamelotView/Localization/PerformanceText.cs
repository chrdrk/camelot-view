using System.Resources;
using System.Runtime.CompilerServices;

namespace CamelotView.Localization;

/// <summary>
/// Texts of the performance test: the window, its evaluation of this PC
/// (<c>PerformanceTestRun</c>) and the stream check (<c>StreamContinuity</c>).
/// </summary>
public static class PerformanceText
{
    private static readonly ResourceManager Resources = new(typeof(PerformanceText));

    // Window
    public static string WindowTitle => Get();
    /// <summary>{0} = cameras on screen.</summary>
    public static string RunningText => Get();
    public static string WaitingForStreams => Get();
    /// <summary>{0} = seconds.</summary>
    public static string PcLoadRemaining => Get();
    /// <summary>{0} = camera names, comma separated.</summary>
    public static string CheckingStreams => Get();

    // Table of the cameras
    public static string ColumnCamera => Get();
    public static string ColumnStream => Get();
    public static string ColumnFramesPerSecond => Get();
    public static string ColumnLost => Get();
    public static string ColumnLostToolTip => Get();
    public static string ColumnStutter => Get();
    public static string ColumnStutterToolTip => Get();
    public static string ColumnReceived => Get();
    public static string ColumnReceivedToolTip => Get();
    public static string TableHelp => Get();
    public static string StreamMain => Get();
    public static string StreamSub => Get();
    public static string NotMeasured => Get();
    /// <summary>{0} = PC processor on average, {1} = its peak, {2} = this program's processor, {3} = program memory, {4} = minimum free memory, {5} = the graphics card sentence.</summary>
    public static string SystemSummary => Get();
    public static string SuggestionsHeading => Get();

    // Buttons
    public static string CopyResultButton => Get();
    public static string Copied => Get();
    public static string ClipboardBusy => Get();
    public static string RepeatButton => Get();
    public static string CancelButton => Get();
    public static string CloseButton => Get();

    // Verdict on this PC (title)
    public static string TitleGood => Get();
    public static string TitleBorderline => Get();
    public static string TitleInsufficient => Get();
    public static string TitleFailed => Get();

    // Verdict on this PC (findings and suggestions)
    public static string NoMeasurableStream => Get();
    public static string SuggestCheckConnected => Get();
    /// <summary>{0} = free memory.</summary>
    public static string MemoryAlmostFull => Get();
    public static string SuggestCloseProgramsMemory => Get();
    /// <summary>{0} = cameras.</summary>
    public static string CamerasNotPlaying => Get();
    /// <summary>{0} = cameras without stutter, {1} = cameras measured, {2} = processor.</summary>
    public static string IsolatedHandlesLayout => Get();
    /// <summary>{0} = frames lost.</summary>
    public static string IsolatedOneStutters => Get();
    /// <summary>{0} = cameras that stutter, {1} = worst frames lost.</summary>
    public static string IsolatedSomeStutter => Get();
    public static string SuggestCheckEncoding => Get();
    /// <summary>{0} = cameras that stutter, {1} = cameras measured, {2} = worst frames lost.</summary>
    public static string PcCannotKeepUp => Get();
    /// <summary>{0} = cameras measured.</summary>
    public static string HandlesLayoutNoStutter => Get();
    /// <summary>{0} = processor.</summary>
    public static string CpuBusy => Get();
    public static string SuggestCloseHeavyPrograms => Get();
    /// <summary>{0} = processor, {1} = this program's share.</summary>
    public static string Headroom => Get();
    /// <summary>{0} = processor.</summary>
    public static string CpuSaturated => Get();
    public static string SuggestAutoQuality => Get();
    public static string SuggestFewerCameras => Get();
    public static string SuggestHardwareDecoding => Get();
    /// <summary>{0} = processor.</summary>
    public static string CpuNotSaturated => Get();
    public static string SuggestOtherGpu => Get();
    public static string SuggestTurnOffHardwareDecoding => Get();
    public static string SuggestUpdateDrivers => Get();
    /// <summary>{0} = seconds.</summary>
    public static string SharedGaps => Get();
    public static string SuggestLightenRecorder => Get();
    /// <summary>{0} = cameras.</summary>
    public static string StreamsWithGaps => Get();
    public static string SuggestCheckNetworkRecorder => Get();
    /// <summary>{0} = cameras.</summary>
    public static string ExcludedSome => Get();
    public static string ExcludedAll => Get();

    // Result as text (Copy result)
    /// <summary>{0} = duration, {1} = the verdict title.</summary>
    public static string ReportTitle => Get();
    /// <summary>{0} = camera.</summary>
    public static string ReportStreamNotMeasured => Get();
    /// <summary>{0} = camera, {1} = frames shown per second, {2} = frames lost, {3} = seconds of stutter, {4} = <see cref="ReportFromSource"/> or nothing.</summary>
    public static string ReportStream => Get();
    public static string ReportFromSource => Get();
    /// <summary>{0} = PC processor on average, {1} = its peak, {2} = this program.</summary>
    public static string ReportProcessor => Get();
    /// <summary>{0} = program memory, {1} = minimum free memory.</summary>
    public static string ReportMemory => Get();
    public static string ReportSuggestions => Get();
    /// <summary>{0} = camera, {1} = how its stream arrived.</summary>
    public static string ReceivedLine => Get();

    // Stream check: one stream
    public static string NotChecked => Get();
    public static string Complete => Get();
    /// <summary>{0} = jumps, {1} = <see cref="JumpOne"/> or <see cref="JumpMany"/>, {2} = seconds missing.</summary>
    public static string JumpsMissing => Get();
    public static string JumpOne => Get();
    public static string JumpMany => Get();
    /// <summary>{0} = pace in percent.</summary>
    public static string SlowedDown => Get();
    /// <summary>{0} = longest silence in seconds.</summary>
    public static string Interrupted => Get();
    public static string CameraNotPlaying => Get();
    public static string NoFramesArrived => Get();
    public static string IntervalTooShort => Get();
    public static string ProbeInvalidAddress => Get();
    public static string ProbeNoAnswer => Get();
    /// <summary>{0} = the source's status line.</summary>
    public static string ProbeRefused => Get();
    /// <summary>{0} = the source's status line.</summary>
    public static string ProbeNotOpened => Get();
    public static string ProbeIncompleteAnswer => Get();
    /// <summary>{0} = the source's status line.</summary>
    public static string ProbeNotStarted => Get();
    public static string ProbeCancelled => Get();
    public static string ProbeConnectionLost => Get();

    // Stream check: summary
    public static string ArrivalNotChecked => Get();
    public static string HeadlineNotChecked => Get();
    public static string HeadlineAllComplete => Get();
    /// <summary>{0} = cameras checked.</summary>
    public static string AllCompleteFinding => Get();
    /// <summary>{0} = cameras checked.</summary>
    public static string HeadlineOneIncomplete => Get();
    /// <summary>{0} = incomplete streams, {1} = cameras checked.</summary>
    public static string HeadlineSomeIncomplete => Get();
    /// <summary>{0} = camera, {1} = how its stream arrived.</summary>
    public static string IncompleteStream => Get();
    public static string UpstreamFault => Get();
    public static string SuggestRestartCamera => Get();
    /// <summary>{0} = streams.</summary>
    public static string StreamsNotChecked => Get();

    private static string Get([CallerMemberName] string key = "") => TextLookup.Get(Resources, key);
}
