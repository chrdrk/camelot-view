using System.Collections.Concurrent;

namespace CamelotView.UiTests.Fakes;

/// <summary>
/// A recorded interval as the recorder's search describes it: type mask
/// (1 continuous, 2 motion, 4 alarm, 3 continuous and motion) and start and end within the day.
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
/// The fake recorder's recordings, that is what the search answers
/// (<c>frmFlashVideoQuery</c>). By default: today, on every channel with a camera, one hour of
/// continuous recording (01:00-02:00) and one minute of motion (10:00-10:01); on the other days
/// nothing. A test changes a day with <see cref="Set"/>: from then on that day has only
/// what was given. RTSP playback instead serves synthetic video for any interval
/// requested, like a recorder whose index is not checked.
/// </summary>
public sealed class FakeRecordingCatalog
{
    public static readonly FakeSegment DefaultContinuous = FakeSegment.At(FakeSegment.Continuous, "01:00:00", "02:00:00");
    public static readonly FakeSegment DefaultMotion = FakeSegment.At(FakeSegment.Motion, "10:00:00", "10:01:00");

    private readonly object _lock = new();
    private readonly Dictionary<DateOnly, Dictionary<int, FakeSegment[]>> _days = [];

    /// <summary>The searches received: day and channels requested (from 1), in order.</summary>
    public ConcurrentQueue<(DateOnly Day, int[] Channels)> Queries { get; } = new();

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    /// <summary>The recordings of a channel on a day. Later calls for the same day add up channel by channel.</summary>
    public void Set(DateOnly day, int channel, params FakeSegment[] segments)
    {
        lock (_lock)
        {
            if (!_days.TryGetValue(day, out var channels)) _days[day] = channels = [];
            channels[channel] = segments;
        }
    }

    /// <summary>A day without any recording, today included.</summary>
    public void SetEmpty(DateOnly day)
    {
        lock (_lock) _days[day] = [];
    }

    /// <summary>The recordings of a channel on a day, according to the rules described above.</summary>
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
