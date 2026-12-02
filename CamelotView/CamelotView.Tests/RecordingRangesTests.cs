using System.IO;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// The intervals the Recordings view asks the recorder for, the names and texts of the
/// exports, the fixed folder given with "--output-dir".
/// </summary>
public class RecordingRangesTests
{
    private static readonly DateOnly Day = new(2025, 1, 2);

    private static RecordingSegment Segment(RecordingType type, string start, string end, int channel = 1) => new()
    {
        Channel = channel,
        ChannelName = "Ingresso",
        Date = Day,
        Start = TimeSpan.Parse(start, System.Globalization.CultureInfo.InvariantCulture),
        End = TimeSpan.Parse(end, System.Globalization.CultureInfo.InvariantCulture),
        Type = type,
    };

    private static DateTime At(int h, int m, int s = 0) => Day.ToDateTime(new TimeOnly(h, m, s));

    [Fact]
    public void Events_have_lead_and_tail_continuous_recording_does_not()
    {
        Assert.Equal((At(9, 59, 50), At(10, 1, 5)), RecordingRanges.ForSegment(Segment(RecordingType.Motion, "10:00:00", "10:01:00")));
        Assert.Equal((At(9, 59, 50), At(10, 1, 5)), RecordingRanges.ForSegment(Segment(RecordingType.Alarm, "10:00:00", "10:01:00")));
        Assert.Equal((At(1, 0), At(2, 0)), RecordingRanges.ForSegment(Segment(RecordingType.Regular, "01:00:00", "02:00:00")));
    }

    [Fact]
    public void Lead_and_tail_stay_within_the_day_and_an_empty_interval_lasts_one_minute()
    {
        Assert.Equal((At(0, 0), At(0, 0, 35)), RecordingRanges.ForSegment(Segment(RecordingType.Motion, "00:00:05", "00:00:30")));
        Assert.Equal((At(23, 59, 40), At(23, 59, 59)), RecordingRanges.ForSegment(Segment(RecordingType.Motion, "23:59:50", "23:59:59")));
        Assert.Equal((At(5, 0), At(5, 1)), RecordingRanges.ForSegment(Segment(RecordingType.Regular, "05:00:00", "05:00:00")));
    }

    [Fact]
    public void A_time_of_day_starts_there_or_at_the_next_interval_until_the_end_of_the_day()
    {
        var continuous = Segment(RecordingType.Regular, "01:00:00", "02:00:00");
        var motion = Segment(RecordingType.Motion, "10:00:00", "10:01:00");
        var row = new TimelineRow { Channel = 1, Name = "Ingresso", Date = Day, Segments = [continuous, motion] };

        Assert.Equal((At(1, 30), At(23, 59, 59)), RecordingRanges.FromTimeOfDay(row, new TimeSpan(1, 30, 0), continuous));
        Assert.Equal((At(10, 0), At(23, 59, 59)), RecordingRanges.FromTimeOfDay(row, new TimeSpan(5, 0, 0), null));
        Assert.Equal((At(12, 0), At(23, 59, 59)), RecordingRanges.FromTimeOfDay(row, new TimeSpan(12, 0, 0), null));     // after the last one: from there
        Assert.Null(RecordingRanges.FromTimeOfDay(new TimelineRow { Channel = 2, Date = Day }, new TimeSpan(5, 0, 0), null));
    }

    [Fact]
    public void Default_names_of_the_exports()
    {
        Assert.Equal("registrazioni-20250102.csv", RecordingExportText.CsvFileName(Day));
        Assert.Equal("Ingresso_20250102_010000.mp4", RecordingExportText.ClipFileName("Ingresso", 1, At(1, 0)));
        Assert.Equal("Cortilenord_20250102_010000.mp4", RecordingExportText.ClipFileName("Cortile/nord", 1, At(1, 0)));
        Assert.Equal("CH3_20250102_010000.mp4", RecordingExportText.ClipFileName("/:*", 3, At(1, 0)));
    }

    [Fact]
    public void A_long_clip_asks_for_confirmation_with_estimated_time_and_size()
    {
        Assert.Null(RecordingExportText.LongClipQuestion(30 * 60, fast: true));

        var slow = RecordingExportText.LongClipQuestion(2 * 3600, fast: false);
        Assert.NotNull(slow);
        Assert.StartsWith("L'intervallo dura 2 h 00 min.", slow, StringComparison.Ordinal);
        Assert.Contains("velocità reale", slow, StringComparison.Ordinal);
        Assert.Contains("GB", slow, StringComparison.Ordinal);
        Assert.Contains("percorso veloce", RecordingExportText.LongClipQuestion(3600, fast: true), StringComparison.Ordinal);
    }

    [Fact]
    public void Export_outcome_and_progress()
    {
        Assert.Equal("Connessione al dispositivo…", RecordingExportText.Progress(false, 0, 60, 0, 0));
        Assert.StartsWith("Esportazione 00:00:30 / 00:01:00 (50%) · ", RecordingExportText.Progress(true, 30, 60, 0.5, 2 * 1024 * 1024), StringComparison.Ordinal);

        var path = Path.Combine("cartella", "Ingresso_20250102_010000.mp4");
        Assert.False(RecordingExportText.Finished(new ClipExportResult { Outcome = ClipExportOutcome.Completed, FilePath = path, FileBytes = 5000 }).Error);
        Assert.StartsWith("Clip salvata: Ingresso_20250102_010000.mp4 (", RecordingExportText.Finished(new ClipExportResult { Outcome = ClipExportOutcome.CompletedByTimeout, FilePath = path, FileBytes = 5000 }).Text, StringComparison.Ordinal);
        Assert.Equal(("Il dispositivo non ha inviato dati: file vuoto", true), RecordingExportText.Finished(new ClipExportResult { Outcome = ClipExportOutcome.Completed, FilePath = path }));
        Assert.StartsWith("Annullata: salvati 00:00:12 in Ingresso", RecordingExportText.Finished(new ClipExportResult { Outcome = ClipExportOutcome.Cancelled, FilePath = path, FileBytes = 10, SecondsRecorded = 12 }).Text, StringComparison.Ordinal);
        Assert.Equal(("Esportazione annullata", true), RecordingExportText.Finished(new ClipExportResult { Outcome = ClipExportOutcome.Cancelled, FilePath = path }));
        Assert.Equal(("Esportazione fallita: nessuna risposta", true), RecordingExportText.Finished(new ClipExportResult { Outcome = ClipExportOutcome.Failed, FilePath = path, Error = "nessuna risposta" }));
        Assert.Equal("512 byte", RecordingExportText.FormatBytes(512));
    }

    [Fact]
    public void With_the_fixed_folder_files_go_there_and_snapshots_do_not_touch_the_clipboard()
    {
        var folder = Path.Combine(Path.GetTempPath(), "CamelotView.Tests", Guid.NewGuid().ToString("N")[..12], "uscita");
        try
        {
            Assert.Null(OutputFolder.PathFor("x.csv"));

            OutputFolder.Use(folder);
            Assert.Equal(Path.Combine(folder, "x.csv"), OutputFolder.PathFor("x.csv"));
            Assert.True(Directory.Exists(folder));
            Assert.Equal(folder, SnapshotStore.Folder);
            Assert.False(SnapshotStore.CopyToClipboard(Path.Combine(folder, "non-esiste.png")));
        }
        finally
        {
            OutputFolder.Use(null);
            Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true);
        }
        Assert.Null(OutputFolder.Fixed);
    }
}
