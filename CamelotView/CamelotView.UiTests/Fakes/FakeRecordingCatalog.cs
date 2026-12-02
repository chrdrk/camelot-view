using System.Collections.Concurrent;

namespace CamelotView.UiTests.Fakes;

/// <summary>
/// Un intervallo registrato come lo descrive la ricerca del registratore: maschera del tipo
/// (1 continua, 2 movimento, 4 allarme, 3 continua e movimento) e inizio e fine nel giorno.
/// </summary>
public sealed record FakeSegment(int Type, TimeSpan Start, TimeSpan End)
{
    public const int Continuous = 1;
    public const int Motion = 2;
    public const int Alarm = 4;

    public static FakeSegment At(int type, string start, string end) =>
        new(type, TimeSpan.Parse(start, System.Globalization.CultureInfo.InvariantCulture),
            TimeSpan.Parse(end, System.Globalization.CultureInfo.InvariantCulture));
}

/// <summary>
/// Le registrazioni del finto registratore, cioè ciò che risponde la ricerca
/// (<c>frmFlashVideoQuery</c>). Di serie: oggi, su ogni canale con una telecamera, un'ora di
/// registrazione continua (01:00-02:00) e un minuto di movimento (10:00-10:01); gli altri giorni
/// niente. Una prova cambia un giorno con <see cref="Set"/>: da quel momento quel giorno ha solo
/// ciò che è stato dato. La riproduzione RTSP invece serve video sintetico per qualunque
/// intervallo chiesto, come un registratore a cui non si controlla l'indice.
/// </summary>
public sealed class FakeRecordingCatalog
{
    public static readonly FakeSegment DefaultContinuous = FakeSegment.At(FakeSegment.Continuous, "01:00:00", "02:00:00");
    public static readonly FakeSegment DefaultMotion = FakeSegment.At(FakeSegment.Motion, "10:00:00", "10:01:00");

    private readonly object _lock = new();
    private readonly Dictionary<DateOnly, Dictionary<int, FakeSegment[]>> _days = [];

    /// <summary>Le ricerche ricevute: giorno e canali chiesti (da 1), in ordine.</summary>
    public ConcurrentQueue<(DateOnly Day, int[] Channels)> Queries { get; } = new();

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    /// <summary>Le registrazioni di un canale in un giorno. Chiamate successive per lo stesso giorno si sommano canale per canale.</summary>
    public void Set(DateOnly day, int channel, params FakeSegment[] segments)
    {
        lock (_lock)
        {
            if (!_days.TryGetValue(day, out var channels)) _days[day] = channels = [];
            channels[channel] = segments;
        }
    }

    /// <summary>Un giorno senza nessuna registrazione, oggi compreso.</summary>
    public void SetEmpty(DateOnly day)
    {
        lock (_lock) _days[day] = [];
    }

    /// <summary>Le registrazioni di un canale in un giorno, secondo le regole descritte sopra.</summary>
    public IReadOnlyList<FakeSegment> For(DateOnly day, int channel, bool hasCamera)
    {
        lock (_lock)
        {
            if (_days.TryGetValue(day, out var channels))
                return channels.TryGetValue(channel, out var set) ? set : [];
        }
        return day == Today && hasCamera ? [DefaultContinuous, DefaultMotion] : [];
    }
}
