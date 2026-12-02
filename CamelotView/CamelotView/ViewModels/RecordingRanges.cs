using CamelotView.Models;

namespace CamelotView.ViewModels;

/// <summary>
/// Quale intervallo chiedere al registratore: per un intervallo dell'elenco (riproduzione ed
/// esportazione) e per un'ora scelta sulla barra della giornata.
/// </summary>
public static class RecordingRanges
{
    /// <summary>Anticipo applicato agli eventi (movimento, allarme): il registratore marca l'intervallo quando il movimento è già in corso.</summary>
    public const int EventPreRollSeconds = 10;

    /// <summary>Coda applicata agli eventi.</summary>
    public const int EventPostRollSeconds = 5;

    private static readonly TimeOnly LastSecondOfDay = new(23, 59, 59);

    /// <summary>
    /// L'intervallo da chiedere per un intervallo dell'elenco: agli eventi aggiunge anticipo e
    /// coda, restando dentro il giorno della registrazione; mai vuoto (almeno un minuto).
    /// </summary>
    public static (DateTime Start, DateTime Stop) ForSegment(RecordingSegment s)
    {
        var isEvent = s.Type.HasFlag(RecordingType.Motion) || s.Type.HasFlag(RecordingType.Alarm);
        var dayStart = s.Date.ToDateTime(TimeOnly.MinValue);
        var dayEnd = s.Date.ToDateTime(LastSecondOfDay);
        var start = isEvent ? s.StartDateTime.AddSeconds(-EventPreRollSeconds) : s.StartDateTime;
        var stop = isEvent ? s.EndDateTime.AddSeconds(EventPostRollSeconds) : s.EndDateTime;
        if (start < dayStart) start = dayStart;
        if (stop > dayEnd) stop = dayEnd;
        return (start, NotEmpty(start, stop));
    }

    /// <summary>
    /// L'intervallo da chiedere per un'ora scelta sulla barra della giornata: da quell'ora se cade
    /// in un intervallo registrato, altrimenti dall'inizio dell'intervallo successivo (o da
    /// quell'ora, se non ce ne sono più), fino a fine giornata. Null se la telecamera non ha
    /// registrazioni quel giorno.
    /// </summary>
    public static (DateTime Start, DateTime Stop)? FromTimeOfDay(TimelineRow row, TimeSpan time, RecordingSegment? hit)
    {
        if (row.Segments.Count == 0) return null;
        var from = hit != null ? time : row.Segments.Where(s => s.Start > time).Select(s => s.Start).DefaultIfEmpty(time).First();
        var start = row.Date.ToDateTime(TimeOnly.FromTimeSpan(from));
        return (start, NotEmpty(start, row.Date.ToDateTime(LastSecondOfDay)));
    }

    /// <summary>Un intervallo vuoto o rovesciato diventa un minuto dall'inizio.</summary>
    public static DateTime NotEmpty(DateTime start, DateTime stop) => stop <= start ? start.AddMinutes(1) : stop;
}
