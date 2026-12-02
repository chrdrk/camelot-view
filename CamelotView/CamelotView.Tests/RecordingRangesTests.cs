using System.IO;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// Gli intervalli che la vista Registrazioni chiede al registratore, i nomi e i testi delle
/// esportazioni, la cartella fissa data con «--output-dir».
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
    public void Gli_eventi_hanno_anticipo_e_coda_la_registrazione_continua_no()
    {
        Assert.Equal((At(9, 59, 50), At(10, 1, 5)), RecordingRanges.ForSegment(Segment(RecordingType.Motion, "10:00:00", "10:01:00")));
        Assert.Equal((At(9, 59, 50), At(10, 1, 5)), RecordingRanges.ForSegment(Segment(RecordingType.Alarm, "10:00:00", "10:01:00")));
        Assert.Equal((At(1, 0), At(2, 0)), RecordingRanges.ForSegment(Segment(RecordingType.Regular, "01:00:00", "02:00:00")));
    }

    [Fact]
    public void Anticipo_e_coda_restano_dentro_il_giorno_e_un_intervallo_vuoto_dura_un_minuto()
    {
        Assert.Equal((At(0, 0), At(0, 0, 35)), RecordingRanges.ForSegment(Segment(RecordingType.Motion, "00:00:05", "00:00:30")));
        Assert.Equal((At(23, 59, 40), At(23, 59, 59)), RecordingRanges.ForSegment(Segment(RecordingType.Motion, "23:59:50", "23:59:59")));
        Assert.Equal((At(5, 0), At(5, 1)), RecordingRanges.ForSegment(Segment(RecordingType.Regular, "05:00:00", "05:00:00")));
    }

    [Fact]
    public void Un_ora_della_giornata_parte_da_lì_o_dall_intervallo_successivo_fino_a_fine_giornata()
    {
        var continuous = Segment(RecordingType.Regular, "01:00:00", "02:00:00");
        var motion = Segment(RecordingType.Motion, "10:00:00", "10:01:00");
        var row = new TimelineRow { Channel = 1, Name = "Ingresso", Date = Day, Segments = [continuous, motion] };

        Assert.Equal((At(1, 30), At(23, 59, 59)), RecordingRanges.FromTimeOfDay(row, new TimeSpan(1, 30, 0), continuous));
        Assert.Equal((At(10, 0), At(23, 59, 59)), RecordingRanges.FromTimeOfDay(row, new TimeSpan(5, 0, 0), null));
        Assert.Equal((At(12, 0), At(23, 59, 59)), RecordingRanges.FromTimeOfDay(row, new TimeSpan(12, 0, 0), null));     // dopo l'ultimo: da lì
        Assert.Null(RecordingRanges.FromTimeOfDay(new TimelineRow { Channel = 2, Date = Day }, new TimeSpan(5, 0, 0), null));
    }

    [Fact]
    public void Nomi_di_serie_delle_esportazioni()
    {
        Assert.Equal("registrazioni-20250102.csv", RecordingExportText.CsvFileName(Day));
        Assert.Equal("Ingresso_20250102_010000.mp4", RecordingExportText.ClipFileName("Ingresso", 1, At(1, 0)));
        Assert.Equal("Cortilenord_20250102_010000.mp4", RecordingExportText.ClipFileName("Cortile/nord", 1, At(1, 0)));
        Assert.Equal("CH3_20250102_010000.mp4", RecordingExportText.ClipFileName("/:*", 3, At(1, 0)));
    }

    [Fact]
    public void Una_clip_lunga_chiede_conferma_con_tempo_e_dimensione_stimati()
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
    public void Esito_e_avanzamento_dell_esportazione()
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
    public void Con_la_cartella_fissa_i_file_vanno_lì_e_le_istantanee_non_toccano_gli_appunti()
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
