using System.Diagnostics;
using System.IO;
using CamelotView.Localization;
using LibVLCSharp.Shared;

namespace CamelotView.Services;

/// <summary>Outcome of a clip export.</summary>
public enum ClipExportOutcome
{
    /// <summary>The server closed the stream: interval downloaded in full.</summary>
    Completed,
    /// <summary>Duration reached but no EndReached: stopped by the local stopwatch.</summary>
    CompletedByTimeout,
    /// <summary>Stopped by the user (or by a view change/app exit): partial file.</summary>
    Cancelled,
    /// <summary>Network or muxer error.</summary>
    Failed
}

public class ClipExportResult
{
    public ClipExportOutcome Outcome { get; init; }
    public string FilePath { get; init; } = string.Empty;
    public long FileBytes { get; init; }
    public double SecondsRecorded { get; init; }
    public string? Error { get; init; }
    public bool HasData => FileBytes > 0;
}

/// <summary>
/// Export to file of a recorded interval of the NVR, **without re-encoding**:
/// the H.264 stream that arrives over RTSP is remuxed by LibVLC into MP4 (or MPEG-TS)
/// with a <c>sout</c> output.
///
/// Device constraints respected:
/// - only one RTSP session at a time (dedicated LibVLC instance, a single MediaPlayer);
///   the caller must first stop any playback in progress;
/// - <see cref="Stop"/> sends the TEARDOWN and closes the muxer (for MP4 that is where the
///   <c>moov</c> is written: without Stop the file stays unreadable).
///
/// Timing: on the normal path the server sends **in real time** (a 3-minute interval
/// takes 3 minutes) and <c>player.Time</c> does not advance: progress is estimated with a
/// local stopwatch started at the first frame.
///
/// If the caller also passes the URL of the fast path (<c>recording_comb</c>), the export
/// uses it: a <see cref="FastPlaybackSession"/> downloads the interval at the speed the
/// recorder allows (20-45 times real time) and LibVLC remuxes it the same way.
/// Progress is then the recording time of the last downloaded frame. If the fast
/// session does not start, it falls back to the normal path.
/// </summary>
public sealed class ClipExportService : IDisposable
{
    /// <summary>Margin beyond the nominal duration before closing by stopwatch.</summary>
    public const double GraceSeconds = 3.0;

    /// <summary>Maximum wait for the first frame before declaring the connection failed.</summary>
    public const double ConnectTimeoutSeconds = 25.0;

    private LibVLC? _libVLC;
    private MediaPlayer? _player;
    private Media? _media;
    private bool _disposed;

    private readonly Stopwatch _wall = new();   // since the start (includes the connection)
    private readonly Stopwatch _clock = new();  // since the first frame: estimate of the seconds recorded
    private string _path = string.Empty;
    private int _finished;                      // 0 = export in progress

    // Export from the fast path (null = normal real-time path)
    private FastPlaybackSession? _fast;
    private DateTime _fastStart;
    private double _fastSeconds;                // last known progress, stays valid after closing
    private double _fastStallAt;                // WallSeconds of the last progress seen by Poll

    /// <summary>With no data for this long, a fast export is closed as completed.</summary>
    private const double FastStallSeconds = 30.0;

    /// <summary>True if the export in progress uses the fast path.</summary>
    public bool IsFast => _fast != null;

    /// <summary>Export in progress (from the start until completion/cancellation/error).</summary>
    public bool IsActive { get; private set; }

    /// <summary>The server has started sending data.</summary>
    public bool HasStarted => _clock.IsRunning || _clock.Elapsed > TimeSpan.Zero;

    /// <summary>Nominal duration of the interval, in seconds.</summary>
    public double DurationSeconds { get; private set; }

    /// <summary>Seconds of video received (local estimate).</summary>
    public double ElapsedSeconds
    {
        get
        {
            var fast = _fast;
            if (fast == null) return _fastSeconds > 0 ? _fastSeconds : _clock.Elapsed.TotalSeconds;
            if (fast.LastPulledTime is { } pulled)
                _fastSeconds = Math.Clamp((pulled - _fastStart).TotalSeconds, 0, DurationSeconds);
            return _fastSeconds;
        }
    }

    /// <summary>Seconds since the start, connection included.</summary>
    public double WallSeconds => _wall.Elapsed.TotalSeconds;

    /// <summary>Progress 0..1 over the duration of the interval.</summary>
    public double Progress => DurationSeconds <= 0 ? 0 : Math.Clamp(ElapsedSeconds / DurationSeconds, 0, 1);

    public string FilePath => _path;

    /// <summary>Bytes already written to the file (grows during the export).</summary>
    public long FileBytes
    {
        get
        {
            try { return _path.Length > 0 && File.Exists(_path) ? new FileInfo(_path).Length : 0; }
            catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex)) { return 0; }
        }
    }

    /// <summary>First frame received: the progress estimate starts from here.</summary>
    public event EventHandler? Started;

    /// <summary>Export finished, in whatever way. Raised only once per export.</summary>
    public event EventHandler<ClipExportResult>? Finished;

    /// <summary>
    /// Starts the export. <paramref name="outputPath"/> determines the muxer:
    /// <c>.ts</c> → MPEG-TS, any other extension → MP4.
    /// </summary>
    /// <param name="fastUrl">URL of the fast path for the same interval, or null for the normal path.</param>
    /// <param name="start">Start of the interval (needed with <paramref name="fastUrl"/>).</param>
    /// <param name="stop">End of the interval (needed with <paramref name="fastUrl"/>).</param>
    public void Start(string url, double durationSeconds, string outputPath,
        string? fastUrl = null, DateTime start = default, DateTime stop = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsActive) throw new InvalidOperationException(RecordingsText.ExportAlreadyRunning);

        EnsureInitialized();

        _path = outputPath;
        DurationSeconds = Math.Max(1, durationSeconds);
        _finished = 0;
        _clock.Reset();
        _wall.Restart();
        _fast = null;
        _fastSeconds = 0;
        _fastStallAt = 0;
        IsActive = true;

        // The mp4 muxer writes the index (moov) on closing: it needs a writable and
        // seekable file. A leftover of a previous export must be removed, otherwise the
        // muxer would write after old data.
        try { if (File.Exists(_path)) File.Delete(_path); } catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex)) { /* the sout will fail and report it */ }

        var mux = Path.GetExtension(_path).Equals(".ts", StringComparison.OrdinalIgnoreCase) ? "ts" : "mp4";

        if (fastUrl != null)
        {
            var session = new FastPlaybackSession(fastUrl, stop);
            session.Start();
            if (session.WaitForFirstFrame(4000))
            {
                _fast = session;
                _fastStart = start;
            }
            else
            {
                Log.Warning("ClipExport", $"Fast path not available ({session.Error ?? "no data"}): using the real-time one");
                session.Dispose();
            }
        }

        // No re-encoding, and no video window (the instance's dummy outputs are
        // an additional safety net, see EnsureInitialized)
        _media = VlcEngine.CreateExportMedia(_libVLC!, url, _fast?.Input, mux, _path);

        Log.Info("ClipExport", $"Start mux={mux} duration={DurationSeconds:F0}s {(_fast != null ? "fast path" : "real time")} dst={_path}");
        Log.Info("ClipExport", $"URL {LogWriter.MaskCredentials(url)}");
        _player!.Play(_media);
    }

    /// <summary>
    /// To be called periodically (UI timer): closes the export when the duration
    /// has been reached or when the server does not respond. The server does not always send
    /// EndReached, so the local stopwatch is the only reliable termination.
    /// </summary>
    public void Poll()
    {
        if (!IsActive) return;
        if (!HasStarted)
        {
            if (WallSeconds > ConnectTimeoutSeconds)
                Complete(ClipExportOutcome.Failed, RecordingsText.NoResponseFromDevice);
            return;
        }
        var fast = _fast;
        if (fast != null)
        {
            // The end comes from LibVLC (EndReached) when the session has delivered everything.
            // Here the two cases in which it would not arrive are covered: session dropped, or stalled.
            if (fast.Error != null)
            {
                Complete(ClipExportOutcome.Failed, fast.Error);
                return;
            }
            double seconds = ElapsedSeconds;
            if (seconds > _fastProgressSeen)
            {
                _fastProgressSeen = seconds;
                _fastStallAt = WallSeconds;
            }
            else if (WallSeconds - _fastStallAt > FastStallSeconds)
            {
                Complete(ClipExportOutcome.CompletedByTimeout, null);
            }
            return;
        }
        if (ElapsedSeconds >= DurationSeconds + GraceSeconds)
            Complete(ClipExportOutcome.CompletedByTimeout, null);
    }

    /// <summary>Cancels the export in progress: closes the file anyway (the downloaded part remains).</summary>
    public void Cancel() => Complete(ClipExportOutcome.Cancelled, null);

    /// <summary>
    /// Stops the RTSP session without raising <see cref="Finished"/> (app exit).
    /// Synchronous: when it returns the TEARDOWN has been sent and the file is closed.
    /// It must NOT be called from a LibVLC event handler (see <see cref="Complete"/>).
    /// </summary>
    public void Stop()
    {
        Interlocked.Exchange(ref _finished, 1);
        StopPlayer();
        IsActive = false;
    }

    private void EnsureInitialized()
    {
        if (_libVLC != null) return;
        _libVLC = VlcEngine.CreateExportInstance();
        _player = new MediaPlayer(_libVLC);
        _player.Playing += (s, e) =>
        {
            if (!_clock.IsRunning) _clock.Start();
            Log.Info("ClipExport", "First frame: recording in progress");
            Started?.Invoke(this, EventArgs.Empty);
        };
        _player.EndReached += (s, e) => Complete(ClipExportOutcome.Completed, null);
        _player.EncounteredError += (s, e) => Complete(ClipExportOutcome.Failed, RecordingsText.RtspStreamError);
        Log.Debug("ClipExport", "LibVLC initialized");
    }

    /// <summary>
    /// Finishes the export only once, from any thread (LibVLC events included).
    ///
    /// WARNING (verified): calling <c>MediaPlayer.Stop()</c> from the thread that
    /// runs the LibVLC events (EndReached/EncounteredError) stalls the closing
    /// of the sout chain — the MP4 is left **without the moov atom**, hence
    /// unreadable. The Stop is therefore always run on a separate thread.
    /// </summary>
    private void Complete(ClipExportOutcome outcome, string? error)
    {
        if (Interlocked.Exchange(ref _finished, 1) != 0) return;

        var seconds = ElapsedSeconds;
        _clock.Stop();
        _wall.Stop();

        Task.Run(() =>
        {
            // The Stop sends the TEARDOWN and closes the muxer: the final size
            // of the file (for MP4, complete with moov) is known only afterwards.
            StopPlayer();
            IsActive = false;

            var result = new ClipExportResult
            {
                Outcome = outcome,
                FilePath = _path,
                FileBytes = FileBytes,
                SecondsRecorded = seconds,
                Error = error
            };
            Log.Info("ClipExport", $"End: {outcome} {result.FileBytes} bytes, {seconds:F1}s recorded{(error != null ? $" — {error}" : "")}");
            Finished?.Invoke(this, result);
        });
    }

    private readonly object _stopLock = new();
    private double _fastProgressSeen;

    private void StopPlayer()
    {
        lock (_stopLock)
        {
            try
            {
                // FIRST unblock the read: LibVLC does not stop if it is blocked reading from the session
                _fast?.Abort();
                if (_player != null && _player.State != VLCState.NothingSpecial && _player.State != VLCState.Stopped)
                    VlcEngine.StopAndWait(_player);
            }
            catch (Exception ex) when (ExpectedFailures.IsVlc(ex) || ExpectedFailures.IsNetwork(ex))
            {
                Log.Warning("ClipExport", $"Stop: {ex.Message}");
            }
            _media?.Dispose();
            _media = null;
            var fast = _fast;
            if (fast != null)
            {
                _ = ElapsedSeconds;            // pins the last progress before closing
                _fast = null;
                fast.Dispose();                // TEARDOWN of the fast session
            }
            _fastProgressSeen = 0;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            Stop();
            _player?.Dispose();
            _libVLC?.Dispose();
        }
        catch (Exception ex) when (ExpectedFailures.IsVlc(ex) || ExpectedFailures.IsNetwork(ex))
        {
            Log.Warning("ClipExport", $"Dispose: {ex.Message}");
        }
        _player = null;
        _libVLC = null;
    }
}
