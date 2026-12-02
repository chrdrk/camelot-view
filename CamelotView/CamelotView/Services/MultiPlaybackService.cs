using CamelotView.Localization;
using LibVLCSharp.Shared;

namespace CamelotView.Services;

/// <summary>A channel of the multiple playback.</summary>
public sealed class MultiPlaybackSlot
{
    public int Channel { get; init; }
    public string Name { get; init; } = string.Empty;

    /// <summary>True if the channel is using the recording of the main stream.</summary>
    public bool IsMainStream { get; internal set; }

    /// <summary>False if the recorder did not start this channel (for example too many sessions).</summary>
    public bool Started { get; internal set; }

    /// <summary>Message of the channel's last error, if there was one.</summary>
    public string? Error { get; internal set; }

    /// <summary>Position of the channel, in seconds from the start of the range.</summary>
    public double PositionSeconds => Service.PositionSeconds;

    internal PlaybackService Service { get; init; } = null!;
    internal bool Held { get; set; }

    /// <summary>Player to attach to the tile's VideoView, before starting.</summary>
    public MediaPlayer Player => Service.EnsurePlayer();
}

/// <summary>
/// Playback of several channels together, aligned on the recording time.
///
/// Each channel has its own <see cref="PlaybackService"/> on the fast path (even at x1: it is
/// the only one that gives the exact time of every frame) and therefore its own RTSP session on the
/// recorder. Rules, designed not to overload it:
///  - at most <see cref="MaxChannels"/> channels;
///  - with one or two channels the main stream is used, from three upwards the sub stream
///    (640×360), except a single channel "promoted" to the main one;
///  - if the recorder refuses a channel, the others go on.
///
/// Synchronization: whoever is ahead of the channel furthest behind is held until it
/// is caught up. The sessions start with different delays and each one has its own
/// clock: without this correction the tiles would drift out of phase.
/// </summary>
public sealed class MultiPlaybackService : IDisposable
{
    /// <summary>Ceiling of simultaneous channels (the recorder handles 8, but it is shared with other clients).</summary>
    public const int MaxChannels = 4;

    /// <summary>Up to how many channels the main stream is used for all.</summary>
    public const int MainStreamUpTo = 2;

    // Synchronization thresholds, in clock seconds (the gap in recording seconds
    // must be divided by the speed): above the first one a channel is held, below the second it is released
    private const double HoldAboveSeconds = 0.30;
    private const double ReleaseBelowSeconds = 0.10;
    private const int SyncPeriodMs = 200;
    private const int SessionReleaseMs = 200;  // time left to the recorder to free the closed sessions
    private const int RetryDelayMs = 700;

    private readonly object _lock = new();
    private readonly List<MultiPlaybackSlot> _slots = new();
    private LibVLC? _libVlc;
    private Timer? _syncTimer;
    private bool _disposed;

    private DateTime _start;
    private DateTime _stop;
    private Func<int, bool, DateTime, DateTime, string?>? _urlFactory;
    private int? _promoted;
    private bool _paused;

    /// <summary>Channels of the playback in progress (empty if there is none).</summary>
    public IReadOnlyList<MultiPlaybackSlot> Slots
    {
        get { lock (_lock) return _slots.ToList(); }
    }

    public bool IsActive
    {
        get { lock (_lock) return _slots.Count > 0; }
    }

    public bool IsPaused => _paused;
    public int Rate { get; private set; } = 1;
    public double DurationSeconds { get; private set; }

    /// <summary>Channel promoted to the main stream, if the grid is on the sub stream.</summary>
    public int? PromotedChannel => _promoted;

    /// <summary>Common position: that of the channel furthest behind among those playing.</summary>
    public double PositionSeconds
    {
        get
        {
            lock (_lock)
            {
                var running = _slots.Where(s => s.Started && !s.Service.HasEnded).ToList();
                if (running.Count == 0)
                    return _slots.Any(s => s.Started) ? DurationSeconds : 0;
                return running.Min(s => s.Service.PositionSeconds);
            }
        }
    }

    /// <summary>True when all the started channels have reached the end.</summary>
    public bool HasEnded
    {
        get
        {
            lock (_lock)
            {
                var started = _slots.Where(s => s.Started).ToList();
                return started.Count > 0 && started.All(s => s.Service.HasEnded);
            }
        }
    }

    /// <summary>
    /// Prepares the channels (one per tile) without starting them yet: the caller attaches
    /// each <see cref="MultiPlaybackSlot.Player"/> to its VideoView and then calls <see cref="Start"/>.
    /// </summary>
    /// <param name="channels">Channels to play, at most <see cref="MaxChannels"/> (the others are ignored).</param>
    /// <param name="urlFactory">Fast URL for (channel, sub stream, start, end); null if not available.</param>
    public IReadOnlyList<MultiPlaybackSlot> Prepare(IEnumerable<(int Channel, string Name)> channels,
        DateTime start, DateTime stop, Func<int, bool, DateTime, DateTime, string?> urlFactory)
    {
        Stop();
        lock (_lock)
        {
            _libVlc ??= PlaybackService.CreateLibVlc();
            _start = start;
            _stop = stop;
            _urlFactory = urlFactory;
            _promoted = null;
            _paused = false;
            Rate = 1;
            DurationSeconds = Math.Max(1, (stop - start).TotalSeconds);

            foreach (var (channel, name) in channels.Take(MaxChannels))
            {
                var slot = new MultiPlaybackSlot { Channel = channel, Name = name, Service = new PlaybackService(_libVlc) };
                slot.Service.Error += (s, msg) => slot.Error = msg;
                _slots.Add(slot);
            }
            return _slots.ToList();
        }
    }

    /// <summary>Starts all the prepared channels. Returns how many started.</summary>
    public int Start()
    {
        lock (_lock)
        {
            foreach (var slot in _slots)
                slot.IsMainStream = _slots.Count <= MainStreamUpTo;
            StartSlots(_slots, 0);
            int started = _slots.Count(s => s.Started);
            Log.Info("MultiPlayback", $"Started {started} channels of {_slots.Count}");
            _syncTimer?.Dispose();
            _syncTimer = new Timer(_ => Sync(), null, SyncPeriodMs, SyncPeriodMs);
            return started;
        }
    }

    /// <summary>
    /// Moves a channel to the main stream (and moves the one promoted before back to the sub stream).
    /// With one or two channels it does nothing: they are all on the main stream already. Passing null removes the promotion.
    /// </summary>
    public void Promote(int? channel)
    {
        lock (_lock)
        {
            if (_slots.Count <= MainStreamUpTo || channel == _promoted) return;
            var position = PositionSeconds;
            var changed = _slots.Where(s => s.Started && s.IsMainStream != (s.Channel == channel)).ToList();
            foreach (var slot in changed)
                slot.IsMainStream = slot.Channel == channel;
            StartSlots(changed, position);                    // new session from the other stream, same point
            _promoted = channel;
            Log.Info("MultiPlayback", $"Main stream on {(channel == null ? "no channel" : $"CH{channel}")}");
        }
    }

    public void Pause()
    {
        lock (_lock)
        {
            if (_paused) return;
            _paused = true;
            foreach (var slot in _slots.Where(s => s.Started)) slot.Service.Hold(true);
        }
    }

    public void Resume()
    {
        lock (_lock)
        {
            if (!_paused) return;
            _paused = false;
            foreach (var slot in _slots.Where(s => s.Started))
            {
                slot.Held = false;
                slot.Service.Hold(false);
            }
        }
    }

    public void SetRate(int rate)
    {
        lock (_lock)
        {
            Rate = Math.Clamp(rate, 1, 8);
            foreach (var slot in _slots.Where(s => s.Started)) slot.Service.SetRate(Rate);
        }
    }

    /// <summary>Moves all the channels to the same point (a new session for each).</summary>
    public void Seek(double seconds)
    {
        lock (_lock)
        {
            seconds = Math.Clamp(seconds, 0, DurationSeconds);
            StartSlots(_slots, seconds);
        }
    }

    /// <summary>Stops everything and closes the sessions (TEARDOWN for each).</summary>
    public void Stop()
    {
        List<MultiPlaybackSlot> old;
        lock (_lock)
        {
            _syncTimer?.Dispose();
            _syncTimer = null;
            old = _slots.ToList();
            _slots.Clear();
            _promoted = null;
            _paused = false;
            Rate = 1;
        }
        if (old.Count == 0) return;
        Log.Info("MultiPlayback", $"Stop ({old.Count} channels)");
        // In parallel: each close waits for the recorder to stop sending
        Parallel.ForEach(old, slot => slot.Service.Dispose());
    }

    public bool TakeSnapshot(int channel, string filePath)
    {
        lock (_lock)
        {
            var slot = _slots.FirstOrDefault(s => s.Channel == channel && s.Started);
            return slot != null && slot.Service.TakeSnapshot(filePath);
        }
    }

    /// <summary>
    /// Starts (or restarts from another point) several channels in parallel: each one opens its own session,
    /// and doing it in a row would multiply the wait by the number of channels.
    /// </summary>
    private void StartSlots(IReadOnlyCollection<MultiPlaybackSlot> slots, double offsetSeconds)
    {
        // First ALL the sessions in progress of these channels are closed, then the new ones are opened:
        // the recorder has a ceiling of sessions and takes a moment to free them. Opening the
        // new ones while the old ones are still counted, some would be refused.
        if (slots.Any(s => s.Started))
        {
            Parallel.ForEach(slots, slot => slot.Service.Stop());
            Thread.Sleep(SessionReleaseMs);
        }

        Parallel.ForEach(slots, slot => slot.Started = StartSlot(slot, offsetSeconds));

        // A refusal can be just a matter of timing: a second attempt, one at a time
        foreach (var slot in slots.Where(s => !s.Started))
        {
            Thread.Sleep(RetryDelayMs);
            slot.Started = StartSlot(slot, offsetSeconds);
        }

        foreach (var slot in slots)
        {
            slot.Held = false;
            if (slot.Started && _paused) slot.Service.Hold(true);
        }
    }

    private bool StartSlot(MultiPlaybackSlot slot, double offsetSeconds)
    {
        var factory = _urlFactory!;
        bool sub = !slot.IsMainStream;
        slot.Error = null;
        // The normal mode is never needed here: if the fast path does not start the channel stays still
        bool ok = slot.Service.Play(_start, _stop,
            (a, b) => factory(slot.Channel, sub, a, b) ?? string.Empty,
            (a, b) => factory(slot.Channel, sub, a, b),
            preferFast: true, startOffset: offsetSeconds, rate: Rate);
        if (!ok)
        {
            slot.Error ??= RecordingsText.RecorderDidNotStartPlayback;
            Log.Warning("MultiPlayback", $"CH{slot.Channel} not started: {slot.Error}");
        }
        return ok;
    }

    /// <summary>Holds whoever is ahead of the channel furthest behind, releases whoever has been caught up.</summary>
    private void Sync()
    {
        if (!Monitor.TryEnter(_lock)) return;       // a command is in progress: it realigns at the next round
        try
        {
            if (_paused || _disposed) return;
            var running = _slots.Where(s => s.Started && !s.Service.HasEnded).ToList();
            if (running.Count < 2) return;

            var positions = running.ToDictionary(s => s, s => s.Service.PositionSeconds);
            double behind = positions.Values.Min();
            foreach (var slot in running)
            {
                double aheadSeconds = (positions[slot] - behind) / Rate;
                if (!slot.Held && aheadSeconds > HoldAboveSeconds)
                {
                    slot.Service.Hold(true);
                    slot.Held = true;
                }
                else if (slot.Held && aheadSeconds < ReleaseBelowSeconds)
                {
                    slot.Service.Hold(false);
                    slot.Held = false;
                }
            }
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _libVlc?.Dispose();
        _libVlc = null;
    }
}
