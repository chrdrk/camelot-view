using System.Globalization;
using System.Text.RegularExpressions;

namespace CamelotView.UiTests.Fakes;

/// <summary>
/// The interval requested in a playback address of the antsvision recorders:
/// <c>/recording?ch=…&amp;stream=…&amp;start=yyyyMMddHHmmss&amp;stop=…</c> (real time) or the same
/// with <c>/recording_comb?</c> (AntsComb fast format).
/// </summary>
public sealed partial record PlaybackRequest(bool Fast, int Channel, bool SubStream, DateTime Start, DateTime Stop)
{
    public double DurationSeconds => Math.Max(1, (Stop - Start).TotalSeconds);

    [GeneratedRegex(@"^/(recording|recording_comb)\?", RegexOptions.CultureInvariant)]
    private static partial Regex PathStart();

    [GeneratedRegex(@"(?:\?|&)(ch|stream|start|stop)=([^&/]*)", RegexOptions.CultureInvariant)]
    private static partial Regex Field();

    /// <summary>The requested interval, or null if the path is not a playback (or is incomplete).</summary>
    public static PlaybackRequest? Parse(string path)
    {
        var kind = PathStart().Match(path);
        if (!kind.Success) return null;
        var fields = Field().Matches(path).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value, StringComparer.Ordinal);
        if (!fields.TryGetValue("ch", out var ch) || !int.TryParse(ch, CultureInfo.InvariantCulture, out var channel)) return null;
        if (!TryTime(fields, "start", out var start) || !TryTime(fields, "stop", out var stop)) return null;
        return new PlaybackRequest(kind.Groups[1].Value == "recording_comb", channel, fields.GetValueOrDefault("stream") == "1", start, stop);
    }

    private static bool TryTime(Dictionary<string, string> fields, string name, out DateTime time)
    {
        time = default;
        return fields.TryGetValue(name, out var text) &&
               DateTime.TryParseExact(text, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }
}

/// <summary>How a playback session ended, as seen by the fake recorder.</summary>
public enum FakePlaybackEnd
{
    /// <summary>Still open.</summary>
    Open,

    /// <summary>TEARDOWN received (real-time playback: the client closes at once, and that is correct).</summary>
    Teardown,

    /// <summary>Fast playback: TEARDOWN, then the client read up to the silence and closed gracefully.</summary>
    TeardownAndDrained,

    /// <summary>
    /// Fast playback: after the TEARDOWN the client closed with data still to read (RESET).
    /// On the real recorder this way the TEARDOWN can get lost and the session stays hanging.
    /// </summary>
    ResetAfterTeardown,

    /// <summary>Fast playback: after the TEARDOWN the client did not close the connection within a few seconds.</summary>
    LeftOpenAfterTeardown,

    /// <summary>Connection closed without TEARDOWN.</summary>
    ClosedWithoutTeardown,
}

/// <summary>
/// A playback session of a recording as the fake recorder sees it: what was
/// requested, the commands received, the frames sent and how it closed. The tests read it
/// from <see cref="FakeRtspServer.Playbacks"/>.
/// </summary>
public sealed class FakePlayback
{
    private readonly object _lock = new();
    private readonly List<double?> _playRanges = [];
    private long _framesSent;
    private DateTime? _firstFrame;
    private DateTime? _lastFrame;
    private int _pauses;

    internal FakePlayback(int connection, PlaybackRequest request, int fps)
    {
        Connection = connection;
        Request = request;
        Fps = fps;
        NextFrame = FrameOf(request.Start);
        Ssrc = (uint)Random.Shared.NextInt64(1, uint.MaxValue);
        Seq = (ushort)Random.Shared.Next(65536);
    }

    /// <summary>The RTSP connection (sequence number in the fake recorder's log).</summary>
    public int Connection { get; }

    public PlaybackRequest Request { get; }
    public int Channel => Request.Channel;
    public bool Fast => Request.Fast;
    public bool SubStream => Request.SubStream;
    public int Fps { get; }

    /// <summary>Time of the first PLAY, since the fake recorder started.</summary>
    public TimeSpan? Opened { get; internal set; }

    /// <summary>Time of the closing (TEARDOWN or connection closed).</summary>
    public TimeSpan? Closed { get; internal set; }

    public FakePlaybackEnd End { get; private set; }

    /// <summary>The starting point of each PLAY in seconds from the start of the interval (Range npt), null if without Range.</summary>
    public IReadOnlyList<double?> PlayRanges
    {
        get { lock (_lock) return [.. _playRanges]; }
    }

    public int Pauses => Volatile.Read(ref _pauses);
    public long FramesSent => Interlocked.Read(ref _framesSent);

    /// <summary>Recording time of the first and of the last frame sent.</summary>
    public DateTime? FirstFrameTime
    {
        get { lock (_lock) return _firstFrame; }
    }

    public DateTime? LastFrameTime
    {
        get { lock (_lock) return _lastFrame; }
    }

    // ---- stream state, used by the server
    internal long NextFrame;
    internal ushort Seq;
    internal uint Ssrc;
    internal CancellationTokenSource? Streaming;

    /// <summary>Frame number since midnight of the interval's day: it is also the sequence number and the time base.</summary>
    internal long FrameOf(DateTime time) => (long)Math.Floor((time - Request.Start.Date).TotalSeconds * Fps);

    internal DateTime TimeOf(long frame) => Request.Start.Date.AddTicks(frame * TimeSpan.TicksPerSecond / Fps);

    /// <summary>Seconds from the start of the interval of the next frame to send.</summary>
    internal double PositionSeconds => (NextFrame - FrameOf(Request.Start)) / (double)Fps;

    internal void Played(double? range)
    {
        lock (_lock) _playRanges.Add(range);
    }

    internal void Paused() => Interlocked.Increment(ref _pauses);

    internal void FrameSent(long frame)
    {
        var time = TimeOf(frame);
        lock (_lock)
        {
            _firstFrame ??= time;
            _lastFrame = time;
        }
        NextFrame = frame + 1;
        Interlocked.Increment(ref _framesSent);
    }

    internal void Ended(FakePlaybackEnd end)
    {
        if (End is FakePlaybackEnd.Open or FakePlaybackEnd.Teardown) End = end;
    }

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture,
            $"rtsp{Connection} CH{Channel}{(SubStream ? " sub" : "")} {(Fast ? "fast" : "real time")} {Request.Start:HH:mm:ss}-{Request.Stop:HH:mm:ss}: " +
            $"PLAY [{string.Join(", ", PlayRanges.Select(r => r?.ToString("F1", CultureInfo.InvariantCulture) ?? "-"))}], pause {Pauses}, " +
            $"{FramesSent} frames ({FirstFrameTime:HH:mm:ss.f} → {LastFrameTime:HH:mm:ss.f}), {End}");
}
