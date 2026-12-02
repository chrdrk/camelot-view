using CamelotView.Localization;

namespace CamelotView.Models;

/// <summary>
/// Tipo di registrazione come lo codifica il firmware antsvision (bitmask,
/// costanti <c>trigBy*</c> della web UI). Un segmento può avere più bit
/// (es. 3 = continua + movimento).
/// </summary>
[Flags]
public enum RecordingType
{
    None = 0,
    Regular = 0x1,        // registrazione continua/programmata
    Motion = 0x2,         // rilevamento movimento
    Alarm = 0x4,          // ingresso allarme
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
/// Un intervallo di registrazione presente sull'NVR per un canale in un giorno.
/// </summary>
public class RecordingSegment
{
    /// <summary>Canale 1-based.</summary>
    public int Channel { get; set; }
    public string ChannelName { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    /// <summary>Inizio come offset dalla mezzanotte.</summary>
    public TimeSpan Start { get; set; }
    /// <summary>Fine come offset dalla mezzanotte (inclusiva, max 23:59:59).</summary>
    public TimeSpan End { get; set; }
    public RecordingType Type { get; set; }

    public TimeSpan Duration => End > Start ? End - Start : TimeSpan.Zero;
    public DateTime StartDateTime => Date.ToDateTime(TimeOnly.FromTimeSpan(Start));
    public DateTime EndDateTime => Date.ToDateTime(TimeOnly.FromTimeSpan(End));

    /// <summary>Etichetta leggibile del tipo (es. "Movimento", "Continua + Movimento").</summary>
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
