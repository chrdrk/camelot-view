using System.Diagnostics;
using System.Globalization;
using CamelotView.Localization;
using LibVLCSharp.Shared;

namespace CamelotView.Services;

/// <summary>
/// Playback of the NVR's recordings over RTSP with LibVLC.
///
/// Uses its own LibVLC instance and a single <see cref="MediaPlayer"/>: one RTSP
/// session at a time (the devices count the sessions). Stop sends the TEARDOWN.
///
/// Two modes, always only one active:
///  - <b>normal</b> (x1): LibVLC opens by itself the <c>recording</c> URL, which the recorder
///    sends at real speed. The server does not update the playback time
///    (player.Time stays still), so the position is estimated: starting point +
///    stopwatch.
///  - <b>fast</b> (x2/x4/x8): a <see cref="FastPlaybackSession"/> downloads the same
///    range from the <c>recording_comb</c> path, which arrives with no speed limit,
///    and LibVLC plays the extracted H.264 at the requested speed. Here the position is
///    exact: every frame reaches the player with its recording time.
///
/// Switching from one mode to the other, or seeking to a point in fast mode, closes the
/// session in progress and opens a new one from that point.
/// </summary>
public sealed class PlaybackService : IDisposable
{
    /// <summary>Pause beyond which, in fast mode, the session on the recorder is released.</summary>
    private const int FastPauseReleaseMs = 30000;

    private LibVLC? _libVLC;
    private readonly bool _ownsLibVlc;
    private MediaPlayer? _player;
    private Media? _media;
    private bool _disposed;

    /// <param name="sharedLibVlc">Shared LibVLC instance (playback of several channels together):
    /// in that case it is neither created nor released here. Null = own instance.</param>
    public PlaybackService(LibVLC? sharedLibVlc = null)
    {
        _libVLC = sharedLibVlc;
        _ownsLibVlc = sharedLibVlc == null;
    }

    /// <summary>Creates a LibVLC instance with the options used to play the recordings.</summary>
    public static LibVLC CreateLibVlc()
    {
        return VlcEngine.CreatePlaybackInstance();
    }

    // Range being played and way of building the URLs from any point
    private DateTime _start;
    private DateTime _stop;
    private Func<DateTime, DateTime, string>? _urlFactory;
    private Func<DateTime, DateTime, string?>? _fastUrlFactory;

    // Normal mode: position = _baseSeconds + stopwatch
    private readonly Stopwatch _clock = new();
    private double _baseSeconds;
    private double _sessionOffset;          // start of the current session, in seconds from the start of the range

    // Fast mode
    private FastPlaybackSession? _fast;
    private double _fastPosition;
    private bool _preferFast;               // stays on the fast path even at x1 (exact position, needed for synchronization)
    private Timer? _pauseTimer;
    private bool _fastReleasedByPause;

    /// <summary>
    /// The commands (start, speed, seek, pause, stop) can arrive from different threads:
    /// the interface runs them in background because opening or closing a session on the
    /// recorder can take seconds. Here they are queued, one at a time.
    /// LibVLC's events never take this lock (the player's Stop waits for them).
    /// </summary>
    private readonly object _commandLock = new();

    /// <summary>True while the service stops and restarts the player on its own: the events must be ignored.</summary>
    private volatile bool _transition;

    /// <summary>Duration of the requested range, in seconds.</summary>
    public double DurationSeconds { get; private set; }

    /// <summary>Current speed: 1 in normal mode, 2/4/8 in fast mode.</summary>
    public int Rate { get; private set; } = 1;

    /// <summary>Player to attach to the VideoView (null until a playback is started).</summary>
    public MediaPlayer? Player => _player;

    public bool IsPlaying => _player?.IsPlaying == true;
    public bool IsPaused => _player?.State == VLCState.Paused;
    public bool IsActive => _player != null && _player.State is VLCState.Playing or VLCState.Paused or VLCState.Opening or VLCState.Buffering;

    /// <summary>True if the playback has reached the end or has stopped because of an error.</summary>
    public bool HasEnded => _player != null && _player.State is VLCState.Ended or VLCState.Error;

    /// <summary>Position in seconds from the start of the range (estimated in normal mode, exact in fast mode).</summary>
    public double PositionSeconds
    {
        get
        {
            var fast = _fast;
            if (fast == null)
                return Math.Min(DurationSeconds, _baseSeconds + _clock.Elapsed.TotalSeconds);

            // The frames reach LibVLC with their true time (see H264TsMuxer), counted
            // from the first frame of the session: the position is that instant plus the time
            // reported by the player. Until the player has a time the last known one stays.
            var first = fast.FirstFrameTime;
            long playerMs = _player != null ? VlcEngine.GetTimeMs(_player) : -1;
            if (first != null && playerMs > 0)
                _fastPosition = (first.Value - _start).TotalSeconds + playerMs / 1000.0;
            return Math.Clamp(_fastPosition, 0, DurationSeconds);
        }
    }

    public event EventHandler? Playing;
    public event EventHandler? Stopped;
    public event EventHandler? EndReached;
    public event EventHandler<string>? Error;

    private void EnsureInitialized()
    {
        if (_player != null) return;
        _libVLC ??= CreateLibVlc();
        _player = new MediaPlayer(_libVLC);
        _player.Playing += (s, e) =>
        {
            if (_fast == null) _clock.Start();
            else if (Rate > 1) _player.SetRate(Rate);     // set again: at the start it may not be applied yet
            Playing?.Invoke(this, EventArgs.Empty);
        };
        _player.Paused += (s, e) => _clock.Stop();
        _player.Stopped += (s, e) =>
        {
            if (_transition) return;
            _clock.Reset();
            Stopped?.Invoke(this, EventArgs.Empty);
        };
        _player.EndReached += (s, e) =>
        {
            if (_transition) return;
            _clock.Stop();
            // In fast mode the end of the stream can also be a session dropped halfway
            var fastError = _fast?.Error;
            if (fastError != null) Error?.Invoke(this, TextLookup.Format(RecordingsText.FastPlaybackInterrupted, fastError));
            else EndReached?.Invoke(this, EventArgs.Empty);
        };
        _player.EncounteredError += (s, e) =>
        {
            if (_transition) return;
            _clock.Stop();
            Error?.Invoke(this, RecordingsText.PlaybackStreamError);
        };
        Log.Debug("Playback", "LibVLC initialized");
    }

    /// <summary>
    /// Creates (if needed) and returns the player, to attach to the VideoView BEFORE
    /// starting the playback: otherwise LibVLC opens a window of its own.
    /// </summary>
    public MediaPlayer EnsurePlayer()
    {
        EnsureInitialized();
        return _player!;
    }

    /// <summary>
    /// Starts the playback of a range at normal speed. First stops any playback
    /// in progress.
    /// </summary>
    /// <param name="start">Start of the range (local time of the recorder).</param>
    /// <param name="stop">End of the range.</param>
    /// <param name="urlFactory">Real-speed RTSP URL for a sub-range.</param>
    /// <param name="fastUrlFactory"><c>recording_comb</c> URL for the same sub-range, or null if the
    /// device does not provide it: in that case <see cref="SetRate"/> answers false.</param>
    /// <param name="preferFast">Uses the fast path even at x1: the position is exact, as needed to
    /// keep several channels aligned. If the fast session does not start the playback fails.</param>
    /// <param name="startOffset">Seconds from the start of the range to start from.</param>
    /// <param name="rate">Initial speed (1, 2, 4, 8).</param>
    /// <returns>False if the playback did not start.</returns>
    public bool Play(DateTime start, DateTime stop, Func<DateTime, DateTime, string> urlFactory,
        Func<DateTime, DateTime, string?>? fastUrlFactory = null, bool preferFast = false,
        double startOffset = 0, int rate = 1)
    {
        lock (_commandLock) return PlayCore(start, stop, urlFactory, fastUrlFactory, preferFast, startOffset, rate);
    }

    private bool PlayCore(DateTime start, DateTime stop, Func<DateTime, DateTime, string> urlFactory,
        Func<DateTime, DateTime, string?>? fastUrlFactory, bool preferFast, double startOffset, int rate)
    {
        if (_disposed) return false;
        EnsureInitialized();
        Stop();

        _start = start;
        _stop = stop;
        _urlFactory = urlFactory;
        _fastUrlFactory = fastUrlFactory;
        _preferFast = preferFast && fastUrlFactory != null;
        DurationSeconds = Math.Max(1, (stop - start).TotalSeconds);
        rate = Math.Clamp(rate, 1, 8);
        Rate = 1;

        if (_preferFast || rate > 1)
        {
            if (StartFast(startOffset, rate)) return true;
            if (_preferFast)
            {
                Error?.Invoke(this, RecordingsText.RecorderDidNotStartPlayback);
                return false;
            }
        }
        StartNormal(startOffset);
        return true;
    }

    /// <summary>
    /// Holds or releases the fast playback without touching the pause state wanted
    /// by the user: it serves to make a channel that is ahead of the others wait.
    /// </summary>
    public void Hold(bool hold)
    {
        lock (_commandLock) HoldCore(hold);
    }

    private void HoldCore(bool hold)
    {
        if (_player == null || _fast == null) return;
        if (hold) _fastPosition = PositionSeconds;
        _player.SetPause(hold);
    }

    /// <summary>
    /// Changes speed. Returns true if the requested speed is in progress smoothly;
    /// false if the device does not offer the fast format (the playback stays at x1 and
    /// the caller can fall back on a scan by seeks).
    /// </summary>
    public bool SetRate(int rate)
    {
        lock (_commandLock) return SetRateCore(rate);
    }

    private bool SetRateCore(int rate)
    {
        if (_disposed || _player == null || _urlFactory == null) return rate <= 1;
        rate = Math.Clamp(rate, 1, 8);
        if (rate == Rate) return true;
        if (!IsActive && _fast == null)
            return rate == 1;                       // nothing playing: there is nothing to speed up

        var position = PositionSeconds;
        var wasPaused = IsPaused;

        if (rate == 1 && !_preferFast)
        {
            StopSessions();
            Rate = 1;
            StartNormal(position);
            return true;
        }

        if (_fast != null && !_fastReleasedByPause)
        {
            Rate = rate;
            _player.SetRate(rate);
            Log.Info("Playback", $"Speed x{rate}");
            return true;
        }

        if (_fastUrlFactory == null) return false;
        StopSessions();
        if (StartFast(position, rate))
        {
            if (wasPaused) Pause();
            return true;
        }
        Rate = 1;
        StartNormal(position);                      // fast format not available: it stays at x1
        return false;
    }

    public void Pause()
    {
        lock (_commandLock) PauseCore();
    }

    private void PauseCore()
    {
        if (_player == null || !_player.IsPlaying) return;
        if (_fast != null)
        {
            _fastPosition = PositionSeconds;
            _player.SetPause(true);
            // Whoever is paused does not read: the recorder would be left with a hanging session.
            // After a while it is released; on resume a new one is opened from here.
            var session = _fast;
            _pauseTimer?.Dispose();
            _pauseTimer = new Timer(_ =>
            {
                _fastReleasedByPause = true;
                session.CloseNetwork();
                Log.Info("Playback", "Long pause: fast session released");
            }, null, FastPauseReleaseMs, Timeout.Infinite);
            Log.Info("Playback", "Pause (fast)");
        }
        else if (_player.CanPause)
        {
            _player.Pause();
            Log.Info("Playback", "Pause");
        }
    }

    public void Resume()
    {
        lock (_commandLock) ResumeCore();
    }

    private void ResumeCore()
    {
        if (_player == null || _player.State != VLCState.Paused) return;
        if (_fast != null)
        {
            _pauseTimer?.Dispose();
            _pauseTimer = null;
            if (_fastReleasedByPause)
            {
                var position = _fastPosition;
                var rate = Rate;
                StopSessions();
                if (!StartFast(position, rate))
                {
                    Rate = 1;
                    StartNormal(position);
                }
                return;
            }
            _player.SetPause(false);
        }
        else
        {
            _player.Play();
        }
        Log.Info("Playback", "Resume");
    }

    /// <summary>Seeks to a position in seconds from the start of the range.</summary>
    public void Seek(double seconds)
    {
        lock (_commandLock) SeekCore(seconds);
    }

    private void SeekCore(double seconds)
    {
        if (_player == null || _urlFactory == null) return;
        if (!IsActive && _fast == null) return;
        seconds = Math.Clamp(seconds, 0, DurationSeconds);

        if (_fast != null)
        {
            // The extracted H.264 is not seekable: new session from that point
            var rate = Rate;
            var wasPaused = IsPaused;
            StopSessions();
            if (!StartFast(seconds, rate))
            {
                Rate = 1;
                StartNormal(seconds);
            }
            else if (wasPaused)
            {
                Pause();
            }
            return;
        }

        if (seconds < _sessionOffset)
        {
            // The session in progress starts from further ahead (coming from a fast stretch)
            StopSessions();
            StartNormal(seconds);
            return;
        }

        VlcEngine.SeekMs(_player, (long)((seconds - _sessionOffset) * 1000));
        _baseSeconds = seconds;
        _clock.Restart();
        if (_player.State == VLCState.Paused) _clock.Stop();
        Log.Info("Playback", $"Seek {seconds:F0} s");
    }

    /// <summary>Stops the playback (TEARDOWN of the RTSP session) and releases the media.</summary>
    public void Stop()
    {
        lock (_commandLock) StopCore();
    }

    private void StopCore()
    {
        if (_player == null) return;
        if (IsActive || _fast != null) Log.Info("Playback", "Stop");
        StopSessions();
        _baseSeconds = 0;
        _sessionOffset = 0;
        _fastPosition = 0;
        Rate = 1;
        _preferFast = false;
        _urlFactory = null;
        _fastUrlFactory = null;
    }

    public bool TakeSnapshot(string filePath) =>
        _player != null && _player.TakeSnapshot(0, filePath, 0, 0);

    // ---- start and close of the sessions ------------------------------------------

    private void StartNormal(double offsetSeconds)
    {
        // The URL has a resolution of one second: the session starts from a whole second
        var offset = Math.Floor(Math.Clamp(offsetSeconds, 0, Math.Max(0, DurationSeconds - 1)));
        var url = _urlFactory!(_start.AddSeconds(offset), _stop);

        _sessionOffset = offset;
        _baseSeconds = offset;
        _clock.Reset();
        _media = VlcEngine.CreateRecordingMedia(_libVLC!, url);
        _player!.SetRate(1);
        _player.Play(_media);
        Log.Info("Playback", $"Play {LogWriter.MaskCredentials(url)} (from {offset:F0} s of {DurationSeconds:F0} s)");
    }

    /// <summary>Opens a fast session from a point of the range. False if it does not start.</summary>
    private bool StartFast(double offsetSeconds, int rate)
    {
        var offset = Math.Floor(Math.Clamp(offsetSeconds, 0, Math.Max(0, DurationSeconds - 1)));
        var url = _fastUrlFactory?.Invoke(_start.AddSeconds(offset), _stop);
        if (url == null) return false;

        var session = new FastPlaybackSession(url, _stop);
        session.Start();
        if (!session.WaitForFirstFrame(4000))
        {
            Log.Warning("Playback", $"Fast mode not available: {session.Error ?? "no data from the recorder"}");
            session.Dispose();
            return false;
        }

        _fast = session;
        _fastReleasedByPause = false;
        _sessionOffset = offset;
        _fastPosition = offset;
        _clock.Reset();
        Rate = rate;

        // The session delivers an MPEG-TS with the true times of the frames
        _media = VlcEngine.CreateFastRecordingMedia(_libVLC!, session.Input);
        // The speed must be given BEFORE Play: so the playback starts already at xN, without the
        // initial second at x1 followed by a realignment (which discards about twenty frames)
        _player!.SetRate(rate);
        _player.Play(_media);
        _player.SetRate(rate);
        Log.Info("Playback", $"Play fast x{rate} {LogWriter.MaskCredentials(url)} (from {offset:F0} s)");
        return true;
    }

    /// <summary>Stops the player and closes the session in progress, whatever the mode.</summary>
    private void StopSessions()
    {
        _transition = true;
        try
        {
            _pauseTimer?.Dispose();
            _pauseTimer = null;

            // FIRST the reading is unblocked: LibVLC cannot stop if it is blocked reading
            _fast?.Abort();
            var player = _player;
            if (player != null && player.State != VLCState.NothingSpecial && player.State != VLCState.Stopped)
            {
                // Stops and waits for the session to close: the order of the commands must be kept.
                // From the UI thread the native Stop is run by another thread (see VlcEngine)
                VlcEngine.StopAndWait(player);
            }

            _media?.Dispose();
            _media = null;
            _fast?.Dispose();              // TEARDOWN of the fast session
            _fast = null;
            _fastReleasedByPause = false;
            _clock.Reset();
        }
        finally
        {
            _transition = false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            lock (_commandLock)
            {
                StopCore();
                _player?.Dispose();
                if (_ownsLibVlc) _libVLC?.Dispose();
            }
        }
        catch (Exception ex) when (ExpectedFailures.IsVlc(ex) || ExpectedFailures.IsNetwork(ex))
        {
            Log.Warning("Playback", $"Dispose: {ex.Message}");
        }
        _player = null;
        _libVLC = null;
    }
}
