using System.Threading;
using CamelotView.Models;
using LibVLCSharp.Shared;

namespace CamelotView.Services;

/// <summary>
/// Service that manages the cameras' video streams
/// </summary>
public sealed class CameraService : IDisposable
{
    private LibVLC? _libVLC;
    private readonly Dictionary<int, MediaPlayer> _players = new();
    private readonly Dictionary<int, Media> _medias = new();
    private readonly Dictionary<int, CancellationTokenSource> _pendingStarts = new();
    // Stops in progress per channel (protected by _stateLock): a new start waits until
    // the previous one has sent the TEARDOWN, so no duplicate sessions are opened
    private readonly Dictionary<int, Task> _stopTasks = new();
    // Quality each channel is actually playing with (decided at Play)
    private readonly Dictionary<int, StreamQuality> _activeQuality = new();
    // RTSP address (with credentials) each channel is playing: the stream check needs it
    private readonly Dictionary<int, string> _activeUrl = new();
    private readonly Dictionary<int, int> _reconnectAttempts = new();
    // Quality resolved per channel when the config is "Auto" (decided by the UI from
    // the size of the tile). Stored so that reconnect/restart reuse it.
    private readonly Dictionary<int, StreamQuality> _resolvedQuality = new();
    // Channels stopped on purpose (StopStream/StopAll): auto-reconnect must not
    // restart them — a late Play on a destroyed VideoView makes VLC open
    // orphan standalone video windows on the desktop
    private readonly HashSet<int> _stoppedChannels = new();
    private readonly object _stateLock = new(); // protects _players, _medias, _pendingStarts, _reconnectAttempts, _stoppedChannels
    private readonly AppConfig _config;
    private bool _disposed;
    private int _streamStartCount;
    private const int STREAM_START_DELAY_MS = 500; // Delay between stream starts

    public event EventHandler<CameraStatusEventArgs>? StatusChanged;

    /// <summary>The channel being listened to changed (also: audio off everywhere).</summary>
    public event EventHandler? AudioChannelChanged;

    public CameraService(AppConfig config)
    {
        _config = config;
        Initialize();
    }

    /// <summary>
    /// Resets the stream start counter (to avoid accumulated delays)
    /// </summary>
    public void ResetStreamStartCounter()
    {
        Interlocked.Exchange(ref _streamStartCount, 0);
        Log.Debug("CameraService", "Stream start counter reset");
    }

    /// <summary>
    /// Initializes LibVLC
    /// </summary>
    private void Initialize()
    {
        Log.Debug("CameraService", "Initializing LibVLC...");

        // Extra LibVLC options for tests and diagnosis, separated by ";" (for example
        // CAMELOTVIEW_VLC_ARGS=--avcodec-threads=1). It is not a setting for the user
        string[]? added = null;
        var extra = Environment.GetEnvironmentVariable("CAMELOTVIEW_VLC_ARGS");
        if (!string.IsNullOrWhiteSpace(extra))
        {
            added = extra.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Log.Info("CameraService", $"LibVLC options added from CAMELOTVIEW_VLC_ARGS: {string.Join(' ', added)}");
        }

        _libVLC = VlcEngine.CreateLiveInstance(added);
        Log.Debug("CameraService", "LibVLC initialized");
    }

    /// <summary>
    /// Creates a MediaPlayer for a specific channel
    /// </summary>
    public MediaPlayer CreatePlayer(int channel)
    {
        if (_libVLC == null)
            throw new InvalidOperationException("LibVLC not initialized");

        lock (_stateLock)
        {
            // If a player already exists for this channel, return it
            if (_players.TryGetValue(channel, out var existingPlayer))
                return existingPlayer;

            var player = new MediaPlayer(_libVLC);

            // Events for status monitoring
            player.Playing += (s, e) =>
            {
                OnStatusChanged(channel, CameraStatus.Connected);
                // Reset the attempts outside the handler to avoid any risk
                // of lock inversion between the LibVLC thread and _stateLock
                Task.Run(() => ResetReconnectAttempts(channel));
            };
            player.EncounteredError += (s, e) =>
            {
                OnStatusChanged(channel, CameraStatus.Error);
                Task.Run(() => ScheduleReconnect(channel, player));
            };
            player.Stopped += (s, e) => OnStatusChanged(channel, CameraStatus.Disconnected);
            // EndReached on a live RTSP stream means the stream dropped
            player.EndReached += (s, e) =>
            {
                OnStatusChanged(channel, CameraStatus.Disconnected);
                Task.Run(() => ScheduleReconnect(channel, player));
            };

            _players[channel] = player;
            return player;
        }
    }

    /// <summary>
    /// Starts the stream for a channel with a progressive delay to avoid overloading the GPU
    /// </summary>
    public void StartStream(int channel, MediaPlayer player, StreamQuality? resolvedAutoQuality = null)
    {
        if (_libVLC == null)
        {
            Log.Warning("CameraService", $"StartStream CH{channel}: LibVLC is null!");
            return;
        }

        // Compute a progressive delay so as not to overload the video drivers
        int streamIndex = Interlocked.Increment(ref _streamStartCount);
        int delay = (streamIndex - 1) * STREAM_START_DELAY_MS;

        // Record the start as pending: StopStream/Dispose cancel it,
        // otherwise a delayed start can open a ghost RTSP session
        // on a channel no longer displayed
        CancellationToken token;
        Task? pendingStop;
        lock (_stateLock)
        {
            if (_disposed) return;

            // Quality resolved for "Auto" (decided by the UI from the size of the tile);
            // stored so that reconnect/restart reuse the same choice
            if (resolvedAutoQuality.HasValue)
                _resolvedQuality[channel] = resolvedAutoQuality.Value;

            // Explicit start: reset the attempts. Auto-reconnect is re-armed only at Play
            // (StartStreamInternal): while the previous stop is in progress, its error
            // events must not start a reconnection in place of this start
            _reconnectAttempts[channel] = 0;

            if (_pendingStarts.Remove(channel, out var previous))
            {
                previous.Cancel();
                previous.Dispose();
            }
            var cts = new CancellationTokenSource();
            _pendingStarts[channel] = cts;
            // Take the token right away: after a StopStream the CancellationTokenSource is disposed
            token = cts.Token;
            _stopTasks.TryGetValue(channel, out pendingStop);
        }

        bool stopInProgress = pendingStop != null && !pendingStop.IsCompleted;
        if (delay > 0 || stopInProgress)
        {
            if (delay > 0)
                Log.Debug("CameraService", $"StartStream CH{channel}: waiting {delay}ms...");
            Task.Run(async () =>
            {
                try
                {
                    if (pendingStop != null) await pendingStop.WaitAsync(token);
                    if (delay > 0) await Task.Delay(delay, token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                StartStreamInternal(channel, player, token);
            });
        }
        else
        {
            StartStreamInternal(channel, player, token);
        }
    }

    /// <summary>
    /// Actually starts the stream
    /// </summary>
    private void StartStreamInternal(int channel, MediaPlayer player, CancellationToken ct)
    {
        if (_libVLC == null) return;

        // Determine the stream quality from the camera configuration
        var cameraConfig = _config.Cameras.FirstOrDefault(c => c.Channel == channel);
        var quality = cameraConfig?.StreamQuality ?? StreamQuality.MainStream;

        // "Auto": use the quality resolved by the UI from the size of the tile
        // (MainStream by default until it has been computed, so it never degrades)
        if (quality == StreamQuality.Auto)
        {
            lock (_stateLock)
                quality = _resolvedQuality.GetValueOrDefault(channel, StreamQuality.MainStream);
        }

        var url = _config.GetRtspUrl(channel, quality);

        lock (_stateLock)
        {
            // Cancelled by StopStream/Dispose while it was waiting
            if (_disposed || ct.IsCancellationRequested) return;

            // From here the channel is "wanted" again: re-arm auto-reconnect
            _stoppedChannels.Remove(channel);
            _activeQuality[channel] = quality;
            _activeUrl[channel] = url;

            // Release the previous media if there is one
            if (_medias.Remove(channel, out var oldMedia))
                oldMedia.Dispose();

            // Audio stays off on all channels except the one the user chose: no useless
            // audio decoding or output. Even when off, LibVLC lists the stream's audio
            // track: that is how we know whether a camera has one (HasAudioTrack).
            var media = VlcEngine.CreateLiveMedia(_libVLC, url, audio: _audioChannel == channel, hardwareDecoding: UsesHardwareDecoding);

            _medias[channel] = media;

            // Play inside the lock (non-blocking, unlike Stop): makes the start
            // atomic with respect to Dispose, which therefore cannot run into
            // a late Play on an already disposed player
            player.Media = media;
            player.Play();
        }

        Log.Info("CameraService", $"StartStream CH{channel} ({quality}): {LogWriter.MaskCredentials(url)}");
        Log.Debug("CameraService", $"StartStream CH{channel}: Play() called");

        OnStatusChanged(channel, CameraStatus.Connecting);
    }

    /// <summary>
    /// Stops the stream for a channel and releases the resources, without blocking the caller.
    /// The pending start is cancelled right away; the Stop (which sends the RTSP TEARDOWN and
    /// frees the slot on the device) runs in the background. <b>It is the version to use from
    /// the UI thread</b>: a LibVLC Stop called there while the stream is creating its video
    /// output blocks forever, because the video output waits for the window (that is, the
    /// UI thread) to respond.
    /// </summary>
    public Task StopStreamAsync(int channel)
    {
        lock (_stateLock)
        {
            // Intentional stop: disarm auto-reconnect for this channel
            // (the Stop can make a connecting stream raise EncounteredError)
            _stoppedChannels.Add(channel);

            if (_pendingStarts.Remove(channel, out var cts))
            {
                cts.Cancel();
                cts.Dispose();
            }

            if (!_players.TryGetValue(channel, out var player))
                return Task.CompletedTask;

            // Stops of the same channel are queued, and StartStream waits for them
            var previous = _stopTasks.GetValueOrDefault(channel) ?? Task.CompletedTask;
            var task = Task.Run(async () =>
            {
                await previous;
                StopPlayer(channel, player);
            });
            _stopTasks[channel] = task;
            return task;
        }
    }

    private void StopPlayer(int channel, MediaPlayer player)
    {
        try
        {
            // Blocking native calls: outside the lock and outside the UI thread
            VlcEngine.StopAndWait(player);
            player.Media = null;
        }
        catch (ObjectDisposedException)
        {
            // The application is closing and the player has already been disposed
        }

        lock (_stateLock)
        {
            if (_medias.Remove(channel, out var media))
                media.Dispose();
        }

        OnStatusChanged(channel, CameraStatus.Disconnected);
    }

    /// <summary>
    /// Stops all streams and releases the resources.
    /// The Stops happen in parallel: in sequence, with streams in error,
    /// the teardown can take tens of seconds.
    /// </summary>
    public void StopAll()
    {
        MediaPlayer[] players;
        lock (_stateLock)
        {
            foreach (var cts in _pendingStarts.Values)
            {
                cts.Cancel();
                cts.Dispose();
            }
            _pendingStarts.Clear();

            // Intentional stop of all channels: disarm auto-reconnect
            foreach (var channel in _players.Keys)
            {
                _stoppedChannels.Add(channel);
            }

            players = _players.Values.ToArray();
        }

        // Each Stop sends the RTSP TEARDOWN that frees the slot on the NVR/camera
        Parallel.ForEach(players, p =>
        {
            try
            {
                VlcEngine.StopAndWait(p);
                p.Media = null;
            }
            catch (Exception ex) when (ExpectedFailures.IsVlc(ex))
            {
                // Best-effort teardown: the process must be able to exit anyway
            }
        });

        lock (_stateLock)
        {
            foreach (var media in _medias.Values)
            {
                media.Dispose();
            }
            _medias.Clear();
        }
    }

    /// <summary>
    /// Returns the quality currently resolved for an "Auto" channel
    /// (null if never resolved). Used to decide whether a monitor change really
    /// requires a stream restart or whether the choice stayed the same.
    /// </summary>
    public StreamQuality? GetResolvedQuality(int channel)
    {
        lock (_stateLock)
            return _resolvedQuality.TryGetValue(channel, out var q) ? q : null;
    }

    /// <summary>
    /// Updates the resolved quality of a channel and restarts its stream in the background.
    /// The Stop (blocking: it sends the TEARDOWN that frees the RTSP slot) happens outside
    /// the UI thread; the new SETUP starts afterwards, so no duplicate sessions are created
    /// on the same channel (limit of ~5 connections per device).
    /// </summary>
    public void RestartStreamWithQuality(int channel, StreamQuality quality)
    {
        MediaPlayer? player;
        lock (_stateLock)
        {
            // Set before the restart: StartStream (without override) reads it again
            _resolvedQuality[channel] = quality;
            _players.TryGetValue(channel, out player);
        }
        if (player == null) return;

        Task.Run(async () =>
        {
            await StopStreamAsync(channel);
            await Task.Delay(100); // breathing room between TEARDOWN and new SETUP for the NVR
            StartStream(channel, player);
        });
    }

    private int? _audioChannel;

    /// <summary>Channel whose audio is being listened to, or null if it is off everywhere.</summary>
    public int? AudioChannel => _audioChannel;

    /// <summary>
    /// True if the stream playing on that channel contains an audio track.
    /// What counts is what is really in the stream, not what the device declares:
    /// antsvision cameras declare an audio source even when they do not send it.
    /// </summary>
    public bool HasAudioTrack(int channel)
    {
        MediaPlayer? player;
        lock (_stateLock)
        {
            _players.TryGetValue(channel, out player);
        }
        try
        {
            return player != null && VlcEngine.HasAudioTrack(player);
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Chooses the channel to listen to (only one at a time) or turns audio off with null.
    /// The channels involved are restarted: audio is decided when the stream is opened.
    /// </summary>
    public void SetAudioChannel(int? channel)
    {
        var previous = _audioChannel;
        if (previous == channel) return;
        _audioChannel = channel;
        Log.Info("CameraService", $"Audio: {(channel == null ? "off" : $"CH{channel}")}");
        AudioChannelChanged?.Invoke(this, EventArgs.Empty);
        if (previous != null) RestartStream(previous.Value);
        if (channel != null) RestartStream(channel.Value);
    }

    /// <summary>
    /// Stream (main or sub) the channel is playing with, or null if it never
    /// started. For channels on "Auto" it is the choice made at the last start.
    /// </summary>
    public StreamQuality? GetActiveQuality(int channel)
    {
        lock (_stateLock)
            return _activeQuality.TryGetValue(channel, out var quality) ? quality : null;
    }

    /// <summary>
    /// RTSP address, credentials included, the channel is playing, or null if it never
    /// started. It must not be written to the log: use <see cref="LogWriter.MaskCredentials"/>.
    /// </summary>
    public string? GetActiveUrl(int channel)
    {
        lock (_stateLock)
            return _activeUrl.TryGetValue(channel, out var url) ? url : null;
    }

    /// <summary>
    /// True if the live streams are decoded by the graphics card: from the setting,
    /// unless the app was started with --no-hwdec.
    /// </summary>
    public bool UsesHardwareDecoding => _config.HardwareDecoding && !App.NoHardwareDecodingArg;

    /// <summary>
    /// LibVLC counters for a channel's stream (frames displayed and lost, bytes
    /// received from the network, stream errors), or null if the channel is not playing. Absolute values
    /// since the stream started: they restart from zero at every reconnection.
    /// </summary>
    public StreamCounters? GetStreamCounters(int channel)
    {
        // Inside the lock: so the media cannot be disposed during the read
        lock (_stateLock)
        {
            if (_disposed || !_medias.TryGetValue(channel, out var media)) return null;
            return VlcEngine.ReadCounters(media);
        }
    }

    /// <summary>
    /// Restarts the stream for a channel
    /// </summary>
    public void RestartStream(int channel)
    {
        MediaPlayer? player;
        lock (_stateLock)
        {
            _players.TryGetValue(channel, out player);
        }
        if (player == null) return;

        // Blocking Stop outside the UI thread; the pause gives the NVR breathing room
        // between the TEARDOWN and the new SETUP
        Task.Run(async () =>
        {
            await StopStreamAsync(channel);
            await Task.Delay(100);
            StartStream(channel, player);
        });
    }

    /// <summary>
    /// Detects the video resolution of an RTSP stream. For RTSP parsing alone is not
    /// enough: the stream has to be started briefly and the size of the vout read
    /// (as ffprobe does). Uses a dedicated, temporary MediaPlayer. Returns null
    /// if it does not succeed within the timeout. Used for the resolution map of Auto quality.
    /// </summary>
    public async Task<(int Width, int Height)?> ProbeResolutionAsync(string url, int timeoutMs = 8000)
    {
        if (_libVLC == null || _disposed) return null;

        Media? media = null;
        MediaPlayer? probePlayer = null;
        VlcDiscardOutput? output = null;
        try
        {
            media = VlcEngine.CreateProbeMedia(_libVLC, url);

            probePlayer = new MediaPlayer(_libVLC) { Media = media };
            output = new VlcDiscardOutput(probePlayer); // without it, LibVLC opens a window of its own on the desktop
            probePlayer.Play();

            int waited = 0;
            const int step = 200;
            while (waited < timeoutMs && !_disposed)
            {
                uint w = 0, h = 0;
                // Size(0, ...) returns the dimensions of the first vout, available as soon as
                // the first frame is decoded
                if (probePlayer.Size(0, ref w, ref h) && w > 0 && h > 0)
                    return ((int)w, (int)h);

                await Task.Delay(step);
                waited += step;
            }

            // Fallback: the media's tracks, populated after the start
            return VlcEngine.VideoSizeFromTracks(media);
        }
        catch (Exception ex) when (ExpectedFailures.IsVlc(ex) || ex is UriFormatException or OperationCanceledException)
        {
            Log.Warning("CameraService", $"Resolution probe failed ({LogWriter.MaskCredentials(url)}): {ex.Message}");
            return null;
        }
        finally
        {
            // The probe player is isolated (no handler with Dispatcher), Stop is safe;
            // it sends the TEARDOWN and frees the connection slot
            try { if (probePlayer != null) VlcEngine.StopAndWait(probePlayer); } catch (Exception ex) when (ExpectedFailures.IsVlc(ex)) { }
            probePlayer?.Dispose();
            output?.Dispose(); // after the player: while it lives, LibVLC can still write into its buffer
            media?.Dispose();
        }
    }

    /// <summary>
    /// Takes a snapshot from the player
    /// </summary>
    public bool TakeSnapshot(int channel, string filePath)
    {
        MediaPlayer? player;
        lock (_stateLock)
        {
            _players.TryGetValue(channel, out player);
        }
        return player != null && player.TakeSnapshot(0, filePath, 0, 0);
    }

    /// <summary>
    /// Resets the reconnection attempt counter for a channel.
    /// Called via Task.Run from the Playing handler to avoid lock inversions.
    /// </summary>
    private void ResetReconnectAttempts(int channel)
    {
        lock (_stateLock)
        {
            _reconnectAttempts[channel] = 0;
        }
    }

    /// <summary>
    /// Schedules an automatic reconnection with progressive backoff.
    /// Called via Task.Run from the EncounteredError/EndReached handlers.
    /// </summary>
    private void ScheduleReconnect(int channel, MediaPlayer player)
    {
        if (_disposed) return;

        var cameraConfig = _config.Cameras.FirstOrDefault(c => c.Channel == channel);
        if (cameraConfig == null || !cameraConfig.Enabled) return;

        int attempt;
        int delaySeconds;
        CancellationTokenSource cts;

        lock (_stateLock)
        {
            if (_disposed) return;

            // Channel stopped on purpose (layout change, settings,
            // manual disconnection): no automatic reconnection
            if (_stoppedChannels.Contains(channel)) return;

            attempt = _reconnectAttempts.GetValueOrDefault(channel) + 1;
            _reconnectAttempts[channel] = attempt;

            delaySeconds = attempt switch
            {
                1 => 5,
                2 => 15,
                3 => 30,
                _ => 60
            };

            // Cancel any pending retry and record the new one
            if (_pendingStarts.Remove(channel, out var previous))
            {
                previous.Cancel();
                previous.Dispose();
            }
            cts = new CancellationTokenSource();
            _pendingStarts[channel] = cts;
        }

        Log.Warning("CameraService", $"CH{channel}: stream dropped, reconnecting in {delaySeconds}s (attempt {attempt})");

        Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delaySeconds * 1000, cts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            // Stop before the restart: clears the player's internal state
            // (safe: outside the lock, outside the event handlers)
            try { VlcEngine.StopAndWait(player); } catch (Exception ex) when (ExpectedFailures.IsVlc(ex)) { }

            StartStreamInternal(channel, player, cts.Token);
        });
    }

    private void OnStatusChanged(int channel, CameraStatus status)
    {
        StatusChanged?.Invoke(this, new CameraStatusEventArgs(channel, status));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // First stop all streams: sends the RTSP TEARDOWNs in parallel
        StopAll();

        // Then dispose the players
        MediaPlayer[] players;
        lock (_stateLock)
        {
            players = _players.Values.ToArray();
            _players.Clear();
        }
        foreach (var player in players)
        {
            player.Dispose();
        }

        _libVLC?.Dispose();
    }
}

/// <summary>
/// Possible states of a camera
/// </summary>
public enum CameraStatus
{
    Disconnected,
    Connecting,
    Connected,
    Error
}

/// <summary>
/// Event arguments for a camera status change
/// </summary>
public class CameraStatusEventArgs : EventArgs
{
    public int Channel { get; }
    public CameraStatus Status { get; }

    public CameraStatusEventArgs(int channel, CameraStatus status)
    {
        Channel = channel;
        Status = status;
    }
}
