using System.IO;
using CamelotView.Localization;
using CamelotView.Services;

namespace CamelotView.ViewModels;

/// <summary>
/// The exports of the Recordings view (CSV list and clip): default file names,
/// question before a long clip, progress and outcome in words.
/// </summary>
public static class RecordingExportText
{
    /// <summary>Beyond this duration the export of a clip asks for confirmation.</summary>
    public const double LongClipMinutes = 30;

    /// <summary>Estimate of the file size in MB per minute of the main stream: a little above the 27 MB measured.</summary>
    public const double EstimatedMbPerMinute = 28;

    public static string CsvFileName(DateOnly day) => TextLookup.Format(RecordingsText.CsvFileName, day);

    /// <summary>Default name of a clip: camera (cleaned of the characters not allowed) and start time.</summary>
    public static string ClipFileName(string channelName, int channel, DateTime start)
    {
        var safe = string.Concat(channelName.Split(Path.GetInvalidFileNameChars())).Trim();
        if (safe.Length == 0) safe = $"CH{channel}";
        return $"{safe}_{start:yyyyMMdd_HHmmss}.mp4";
    }

    /// <summary>The question before exporting a long clip, or null if it is short and there is no need to ask.</summary>
    /// <param name="fast">The recorder offers the fast format for that interval.</param>
    public static string? LongClipQuestion(double durationSeconds, bool fast)
    {
        if (durationSeconds <= LongClipMinutes * 60) return null;
        var wait = TimeSpan.FromSeconds(durationSeconds);
        var mb = durationSeconds / 60 * EstimatedMbPerMinute;
        var size = mb >= 1024 ? $"{mb / 1024:F1} GB" : $"{mb:F0} MB";
        var timing = fast
            ? RecordingsText.LongClipFastTiming
            : RecordingsText.LongClipRealTimeTiming;
        return TextLookup.Format(RecordingsText.LongClipQuestion, (int)wait.TotalHours, wait.Minutes, timing, size);
    }

    /// <summary>The progress of a running export.</summary>
    public static string Progress(bool started, double doneSeconds, double totalSeconds, double fraction, long bytes) =>
        started
            ? TextLookup.Format(RecordingsText.ExportProgress, TimeSpan.FromSeconds(doneSeconds), TimeSpan.FromSeconds(totalSeconds), fraction * 100, FormatBytes(bytes))
            : RecordingsText.ConnectingToDevice;

    /// <summary>The outcome of an export and whether it is to be shown as an error.</summary>
    public static (string Text, bool Error) Finished(ClipExportResult r)
    {
        var name = Path.GetFileName(r.FilePath);
        var size = FormatBytes(r.FileBytes);
        return r.Outcome switch
        {
            ClipExportOutcome.Completed or ClipExportOutcome.CompletedByTimeout when r.HasData
                => (TextLookup.Format(RecordingsText.ClipSaved, name, size), false),
            ClipExportOutcome.Completed or ClipExportOutcome.CompletedByTimeout
                => (RecordingsText.DeviceSentNoData, true),
            ClipExportOutcome.Cancelled when r.HasData
                => (TextLookup.Format(RecordingsText.ClipCancelledPartial, TimeSpan.FromSeconds(r.SecondsRecorded), name, size), false),
            ClipExportOutcome.Cancelled
                => (RecordingsText.ExportCancelled, true),
            _ => (TextLookup.Format(RecordingsText.ClipExportFailed, r.Error), true),
        };
    }

    public static string FormatBytes(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024 * 1024):F1} GB",
        >= 1024 * 1024 => $"{bytes / (1024.0 * 1024):F0} MB",
        >= 1024 => $"{bytes / 1024.0:F0} kB",
        _ => TextLookup.Format(RecordingsText.SizeInBytes, bytes),
    };
}
