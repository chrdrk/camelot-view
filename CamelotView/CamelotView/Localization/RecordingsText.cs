using System.Resources;
using System.Runtime.CompilerServices;

namespace CamelotView.Localization;

/// <summary>
/// Texts of the Recordings view: search panel, day timelines, playback controls, list of
/// segments, exports (CSV list and clips), and the messages of the playback and export services.
/// English in <c>RecordingsText.resx</c>, Italian in <c>RecordingsText.it.resx</c>.
/// </summary>
public static class RecordingsText
{
    private static readonly ResourceManager Resources = new(typeof(RecordingsText));

    // Search panel
    public static string Title => Get();
    public static string SearchButton => Get();
    public static string DayLabel => Get();
    public static string PreviousDayTooltip => Get();
    public static string NextDayTooltip => Get();
    public static string TodayButton => Get();
    public static string RecordingTypeLabel => Get();
    public static string TypeAll => Get();
    public static string TypeMotionOnly => Get();
    public static string TypeContinuousOnly => Get();
    public static string TypeAlarmOnly => Get();
    public static string CamerasLabel => Get();
    public static string SelectAllCameras => Get();
    public static string SelectNoCameras => Get();

    // Search outcome and status
    public static string SearchPrompt => Get();
    public static string RecorderNotConfigured => Get();
    public static string SelectAtLeastOneCamera => Get();
    public static string DayInFuture => Get();
    /// <summary>{0} = number of cameras searched (1).</summary>
    public static string SearchingOne => Get();
    /// <summary>{0} = number of cameras searched (not 1).</summary>
    public static string SearchingMany => Get();
    public static string SearchCancelled => Get();
    public static string RecordingsUnavailable => Get();
    /// <summary>{0} = error message.</summary>
    public static string ErrorWithMessage => Get();
    /// <summary>{0} = day searched (date, formatted in the text).</summary>
    public static string NoRecordingsOnDay => Get();
    /// <summary>{0} = day searched, {1} = number of segments (1), {2} = total recorded duration, {3} = segments with motion.</summary>
    public static string DaySummaryOne => Get();
    /// <summary>{0} = day searched, {1} = number of segments (not 1), {2} = total recorded duration, {3} = segments with motion.</summary>
    public static string DaySummaryMany => Get();
    public static string NoResults => Get();
    public static string SearchCompleted => Get();

    // Legend and day timelines
    public static string LegendContinuous => Get();
    public static string LegendMotion => Get();
    public static string LegendAlarm => Get();
    public static string PlayTogetherTooltip => Get();
    /// <summary>{0} = camera name.</summary>
    public static string DayTimelineName => Get();
    public static string TimelineEmpty => Get();
    public static string TimelineHint => Get();
    public static string MultiHintTooltip => Get();
    public static string DayTimelineDefaultName => Get();
    public static string NoRecordings => Get();
    /// <summary>{0} = segments not listed (1).</summary>
    public static string MoreSegmentsOne => Get();
    /// <summary>{0} = segments not listed (not 1).</summary>
    public static string MoreSegmentsMany => Get();
    /// <summary>{0} = number of segments (1), {1} = list of the first segments, {2} = <see cref="MoreSegmentsOne"/>/<see cref="MoreSegmentsMany"/> or nothing.</summary>
    public static string TimelineDescriptionOne => Get();
    /// <summary>{0} = number of segments (not 1), {1} = list of the first segments, {2} = <see cref="MoreSegmentsOne"/>/<see cref="MoreSegmentsMany"/> or nothing.</summary>
    public static string TimelineDescriptionMany => Get();
    public static string TimelineTipPlayFromHere => Get();
    public static string TimelineTipNoRecording => Get();

    // Playing several cameras together
    /// <summary>{0} = most cameras that can be played together.</summary>
    public static string TooManyTogether => Get();
    /// <summary>{0} = cameras checked.</summary>
    public static string CamerasTicked => Get();
    /// <summary>{0} = most cameras that can be played together.</summary>
    public static string HowToPlayTogether => Get();
    public static string TogetherNotSupported => Get();
    public static string OthersNotRecorded => Get();
    /// <summary>{0} = checked cameras left out (1; the text starts with its separator).</summary>
    public static string TogetherLeftOutOne => Get();
    /// <summary>{0} = checked cameras left out (not 1; the text starts with its separator).</summary>
    public static string TogetherLeftOutMany => Get();
    public static string TileQualityTooltip => Get();
    /// <summary>{0} = camera name.</summary>
    public static string TileNotStarted => Get();
    /// <summary>{0} = camera name.</summary>
    public static string TileHighQuality => Get();
    /// <summary>{0} = camera name.</summary>
    public static string TileLight => Get();
    /// <summary>{0} = number of cameras, {1} = time range.</summary>
    public static string TogetherTitle => Get();
    public static string RecorderStartedNoCamera => Get();
    /// <summary>{0} = cameras started (1), {1} = cameras requested (the text starts with its separator).</summary>
    public static string StartedCamerasOfTotalOne => Get();
    /// <summary>{0} = cameras started (not 1), {1} = cameras requested (the text starts with its separator).</summary>
    public static string StartedCamerasOfTotalMany => Get();

    // Playback controls
    public static string PlayPauseTooltip => Get();
    public static string StopPlaybackTooltip => Get();
    public static string PositionBarTooltip => Get();
    public static string PositionBarName => Get();
    public static string ZoomOutTooltip => Get();
    public static string ZoomInTooltip => Get();
    public static string ZoomResetTooltip => Get();
    public static string FastPlaybackTooltip => Get();
    public static string SnapshotButton => Get();
    public static string SnapshotTooltip => Get();

    // Playback status
    public static string StatusConnecting => Get();
    public static string StatusChangingQuality => Get();
    public static string StatusResuming => Get();
    public static string StatusSeeking => Get();
    public static string StatusNormalSpeed => Get();
    /// <summary>{0} = speed (2, 4, 8).</summary>
    public static string StatusSpeed => Get();
    public static string Paused => Get();
    public static string Playing => Get();
    /// <summary>{0} = speed (2, 4, 8).</summary>
    public static string PlayingAtRate => Get();
    /// <summary>{0} = speed (2, 4, 8).</summary>
    public static string ScanningAtRate => Get();
    public static string EndOfRange => Get();
    public static string NoRecordingsForCameraOnDay => Get();
    public static string ClipExportBlocksPlayback => Get();
    /// <summary>{0} = file name.</summary>
    public static string SnapshotSaved => Get();
    /// <summary>{0} = file name.</summary>
    public static string SnapshotSavedAndCopied => Get();
    public static string SnapshotNotTaken => Get();
    /// <summary>{0} = error message.</summary>
    public static string SnapshotFailed => Get();
    /// <summary>Name used in a snapshot file name when the camera has none.</summary>
    public static string SnapshotFallbackName => Get();

    // List of segments
    public static string ColumnCamera => Get();
    public static string ColumnStart => Get();
    public static string ColumnEnd => Get();
    public static string ColumnDuration => Get();
    public static string ColumnType => Get();
    public static string ExportCsvButton => Get();
    public static string ExportClipButton => Get();
    public static string ExportClipTooltip => Get();
    public static string PlayButton => Get();
    public static string PlayTooltip => Get();
    public static string CancelButton => Get();
    public static string ClipCancelTooltip => Get();

    // Exports
    /// <summary>Header line of the CSV file: field names separated by semicolons.</summary>
    public static string CsvHeader => Get();
    /// <summary>{0} = day of the list (date, formatted in the text). A file name: no characters that Windows forbids.</summary>
    public static string CsvFileName => Get();
    public static string ExportListDialogTitle => Get();
    /// <summary>{0} = file name.</summary>
    public static string ListExported => Get();
    /// <summary>{0} = error message.</summary>
    public static string ListExportFailed => Get();
    public static string LongExportCaption => Get();
    /// <summary>{0} = error message.</summary>
    public static string ExportNotStarted => Get();
    public static string ExportClipDialogTitle => Get();
    /// <summary>Filter of the "Save as" dialog: description|pattern pairs separated by "|".</summary>
    public static string ClipFileFilter => Get();
    public static string StatusCancelling => Get();
    public static string LongClipFastTiming => Get();
    public static string LongClipRealTimeTiming => Get();
    /// <summary>{0} = hours, {1} = minutes, {2} = <see cref="LongClipFastTiming"/> or <see cref="LongClipRealTimeTiming"/>, {3} = estimated size.</summary>
    public static string LongClipQuestion => Get();
    /// <summary>{0} = time exported, {1} = clip duration, {2} = percentage, {3} = file size.</summary>
    public static string ExportProgress => Get();
    public static string ConnectingToDevice => Get();
    /// <summary>{0} = file name, {1} = file size.</summary>
    public static string ClipSaved => Get();
    public static string DeviceSentNoData => Get();
    /// <summary>{0} = time saved, {1} = file name, {2} = file size.</summary>
    public static string ClipCancelledPartial => Get();
    public static string ExportCancelled => Get();
    /// <summary>{0} = reason.</summary>
    public static string ClipExportFailed => Get();
    /// <summary>{0} = number of bytes.</summary>
    public static string SizeInBytes => Get();

    // Messages of the playback and export services
    /// <summary>{0} = reason.</summary>
    public static string FastPlaybackInterrupted => Get();
    public static string PlaybackStreamError => Get();
    public static string RecorderDidNotStartPlayback => Get();
    public static string RtspConnectionFailed => Get();
    public static string AntsCombNotOffered => Get();
    public static string SetupWithoutSession => Get();
    public static string NoResponseFromDevice => Get();
    public static string RtspStreamError => Get();
    public static string ExportAlreadyRunning => Get();

    // Recording types (list, CSV, time bar tooltips)
    public static string RecordingTypeContinuous => Get();
    public static string RecordingTypeMotion => Get();
    public static string RecordingTypeAlarm => Get();
    /// <summary>{0} = the other type bits, as a number (written in hexadecimal).</summary>
    public static string RecordingTypeSmart => Get();

    private static string Get([CallerMemberName] string key = "") => TextLookup.Get(Resources, key);
}
