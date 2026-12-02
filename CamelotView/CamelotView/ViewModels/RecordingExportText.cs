using System.IO;
using CamelotView.Services;

namespace CamelotView.ViewModels;

/// <summary>
/// Le esportazioni della vista Registrazioni (elenco CSV e clip): nomi di serie dei file,
/// domanda prima di una clip lunga, avanzamento ed esito a parole.
/// </summary>
public static class RecordingExportText
{
    /// <summary>Oltre questa durata l'esportazione di una clip chiede conferma.</summary>
    public const double LongClipMinutes = 30;

    /// <summary>Stima della dimensione del file (misurata: circa 27 MB al minuto sul flusso principale).</summary>
    public const double EstimatedMbPerMinute = 28;

    public static string CsvFileName(DateOnly day) => $"registrazioni-{day:yyyyMMdd}.csv";

    /// <summary>Nome di serie di una clip: telecamera (ripulita dai caratteri non ammessi) e ora d'inizio.</summary>
    public static string ClipFileName(string channelName, int channel, DateTime start)
    {
        var safe = string.Concat(channelName.Split(Path.GetInvalidFileNameChars())).Trim();
        if (safe.Length == 0) safe = $"CH{channel}";
        return $"{safe}_{start:yyyyMMdd_HHmmss}.mp4";
    }

    /// <summary>La domanda prima di esportare una clip lunga, o null se è breve e non serve chiedere.</summary>
    /// <param name="fast">Il registratore offre il formato veloce per quell'intervallo.</param>
    public static string? LongClipQuestion(double durationSeconds, bool fast)
    {
        if (durationSeconds <= LongClipMinutes * 60) return null;
        var wait = TimeSpan.FromSeconds(durationSeconds);
        var mb = durationSeconds / 60 * EstimatedMbPerMinute;
        var size = mb >= 1024 ? $"{mb / 1024:F1} GB" : $"{mb:F0} MB";
        var timing = fast
            ? "L'esportazione usa il percorso veloce del registratore: di norma richiede pochi minuti per ogni ora di video"
            : "L'NVR invia a velocità reale: l'esportazione richiederà altrettanto tempo";
        return $"L'intervallo dura {(int)wait.TotalHours} h {wait.Minutes:D2} min.\n\n{timing} e il file sarà di circa {size}.\n\nVuoi procedere?";
    }

    /// <summary>L'avanzamento di un'esportazione in corso.</summary>
    public static string Progress(bool started, double doneSeconds, double totalSeconds, double fraction, long bytes) =>
        started
            ? $"Esportazione {TimeSpan.FromSeconds(doneSeconds):hh\\:mm\\:ss} / {TimeSpan.FromSeconds(totalSeconds):hh\\:mm\\:ss} ({fraction * 100:F0}%) · {FormatBytes(bytes)}"
            : "Connessione al dispositivo…";

    /// <summary>L'esito di un'esportazione e se va mostrato come errore.</summary>
    public static (string Text, bool Error) Finished(ClipExportResult r)
    {
        var name = Path.GetFileName(r.FilePath);
        var size = FormatBytes(r.FileBytes);
        return r.Outcome switch
        {
            ClipExportOutcome.Completed or ClipExportOutcome.CompletedByTimeout when r.HasData
                => ($"Clip salvata: {name} ({size})", false),
            ClipExportOutcome.Completed or ClipExportOutcome.CompletedByTimeout
                => ("Il dispositivo non ha inviato dati: file vuoto", true),
            ClipExportOutcome.Cancelled when r.HasData
                => ($"Annullata: salvati {TimeSpan.FromSeconds(r.SecondsRecorded):hh\\:mm\\:ss} in {name} ({size})", false),
            ClipExportOutcome.Cancelled
                => ("Esportazione annullata", true),
            _ => ($"Esportazione fallita: {r.Error}", true),
        };
    }

    public static string FormatBytes(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024 * 1024):F1} GB",
        >= 1024 * 1024 => $"{bytes / (1024.0 * 1024):F0} MB",
        >= 1024 => $"{bytes / 1024.0:F0} kB",
        _ => $"{bytes} byte",
    };
}
