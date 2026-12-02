using CamelotView.Localization;

namespace CamelotView.Models;

/// <summary>
/// Recording type as the antsvision firmware encodes it (bitmask,
/// <c>trigBy*</c> constants of the web UI). A segment can have several bits
/// (e.g. 3 = continuous + motion).
/// </summary>
[Flags]
public enum RecordingType
{
    None = 0,
    Regular = 0x1,        // continuous/scheduled recording
    Motion = 0x2,         // motion detection
    Alarm = 0x4,          // alarm input
    Counter = 0x8,
    LineCross = 0x10,
    Region = 0x20,
    Object = 0x40,
    Scene = 0x80,
    Sound = 0x100,
    Fire = 0x200,
    Face = 0x400,
    Plate = 0x800,
    PlateWhite = 0x1000,
    PlateBlack = 0x2000,
    VideoDiagnose = 0x4000,
    All = 0x7FFF
}

/// <summary>
/// A recording interval present on the NVR for a channel on a day.
/// </summary>
public class RecordingSegment
{
    /// <summary>1-based channel.</summary>
    public int Channel { get; set; }
    public string ChannelName { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    /// <summary>Start as an offset from midnight.</summary>
    public TimeSpan Start { get; set; }
    /// <summary>End as an offset from midnight (inclusive, max 23:59:59).</summary>
    public TimeSpan End { get; set; }
    public RecordingType Type { get; set; }

    public TimeSpan Duration => End > Start ? End - Start : TimeSpan.Zero;
    public DateTime StartDateTime => Date.ToDateTime(TimeOnly.FromTimeSpan(Start));
    public DateTime EndDateTime => Date.ToDateTime(TimeOnly.FromTimeSpan(End));

    /// <summary>Readable label of the type (e.g. "Motion", "Continuous + Motion").</summary>
    public string TypeLabel => DescribeType(Type);

    public static string DescribeType(RecordingType t)
    {
        if (t == RecordingType.None) return "—";
        var parts = new List<string>();
        if (t.HasFlag(RecordingType.Regular)) parts.Add(RecordingsText.RecordingTypeContinuous);
        if (t.HasFlag(RecordingType.Motion)) parts.Add(RecordingsText.RecordingTypeMotion);
        if (t.HasFlag(RecordingType.Alarm)) parts.Add(RecordingsText.RecordingTypeAlarm);
        var others = t & ~(RecordingType.Regular | RecordingType.Motion | RecordingType.Alarm);
        if (others != RecordingType.None) parts.Add(TextLookup.Format(RecordingsText.RecordingTypeSmart, (int)others));
        return string.Join(" + ", parts);
    }
}
