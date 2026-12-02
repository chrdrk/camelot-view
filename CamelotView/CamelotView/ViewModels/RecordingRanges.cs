using CamelotView.Models;

namespace CamelotView.ViewModels;

/// <summary>
/// Which interval to ask the recorder for: for an interval of the list (playback and
/// export) and for a time chosen on the day timeline.
/// </summary>
public static class RecordingRanges
{
    /// <summary>Pre-roll applied to the events (motion, alarm): the recorder marks the interval when the motion is already in progress.</summary>
    public const int EventPreRollSeconds = 10;

    /// <summary>Post-roll applied to the events.</summary>
    public const int EventPostRollSeconds = 5;

    private static readonly TimeOnly LastSecondOfDay = new(23, 59, 59);

    /// <summary>
    /// The interval to ask for an interval of the list: to the events it adds pre-roll and
    /// post-roll, staying inside the day of the recording; never empty (at least one minute).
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
    /// The interval to ask for a time chosen on the day timeline: from that time if it falls
    /// in a recorded interval, otherwise from the start of the next interval (or from
    /// that time, if there are no more), until the end of the day. Null if the camera has no
    /// recordings that day.
    /// </summary>
    public static (DateTime Start, DateTime Stop)? FromTimeOfDay(TimelineRow row, TimeSpan time, RecordingSegment? hit)
    {
        if (row.Segments.Count == 0) return null;
        var from = hit != null ? time : row.Segments.Where(s => s.Start > time).Select(s => s.Start).DefaultIfEmpty(time).First();
        var start = row.Date.ToDateTime(TimeOnly.FromTimeSpan(from));
        return (start, NotEmpty(start, row.Date.ToDateTime(LastSecondOfDay)));
    }

    /// <summary>An empty or reversed interval becomes one minute from the start.</summary>
    public static DateTime NotEmpty(DateTime start, DateTime stop) => stop <= start ? start.AddMinutes(1) : stop;
}
