using System.Collections.Concurrent;
using System.Timers;

namespace CamelotView.Services;

/// <summary>
/// Motion source based on local pixel analysis (fallback).
/// Compares consecutive frames to detect motion.
/// Uses FrameCaptureService for in-memory capture (zero disk writes).
/// </summary>
public sealed class MotionDetectionService : IMotionSource
{
    private readonly IFrameSource _frames;
    private readonly Dictionary<int, byte[]> _previousFrames = new();
    private readonly Dictionary<int, bool> _motionState = new();
    private readonly Dictionary<int, bool> _enabledChannels = new();
    private readonly object _lock = new();

    private System.Timers.Timer? _analysisTimer;
    private int[] _channelsToAnalyze = Array.Empty<int>();
    private bool _isRunning;

    // Configuration
    public int AnalysisIntervalMs { get; set; } = 500;   // Timer every 500ms
    public int AnalysisWidth { get; set; } = 160;         // Analysis width
    public int AnalysisHeight { get; set; } = 120;        // Analysis height
    public double MotionThreshold { get; set; } = 0.02;   // 2% pixels changed = motion (default)
    public int PixelDiffThreshold { get; set; } = 25;     // Minimum difference per pixel
    public int MotionCooldownMs { get; set; } = 3000;     // Cooldown before resetting motion

    private readonly Dictionary<int, DateTime> _lastMotionTime = new();
    private readonly Dictionary<int, double> _channelSensitivity = new();

    /// <summary>The steps of the analysis round that are failing, with the last error (see <see cref="Guarded"/>).</summary>
    private readonly ConcurrentDictionary<string, string> _failingSteps = new(StringComparer.Ordinal);

    /// <summary>
    /// Event raised when the motion state of a channel changes
    /// </summary>
    public event EventHandler<MotionEventArgs>? MotionStateChanged;

    public MotionDetectionService(FrameCaptureService frameCaptureService)
        : this(new CapturedFrames(frameCaptureService))
    {
    }

    /// <summary>With any frame source: in the tests, frames written by hand.</summary>
    public MotionDetectionService(IFrameSource frames)
    {
        _frames = frames;
    }

    /// <summary>
    /// Starts motion monitoring for the given channels
    /// </summary>
    public void Start(IEnumerable<int> channels)
    {
        lock (_lock)
        {
            _channelsToAnalyze = channels.ToArray();
            foreach (var ch in _channelsToAnalyze)
            {
                _enabledChannels[ch] = true;
                // Enables in-memory frame capture for this channel
                _frames.EnableCapture(ch, AnalysisWidth, AnalysisHeight);
            }

            if (_channelsToAnalyze.Length == 0)
            {
                Log.Info("MotionDetection", "No channel to monitor");
                return;
            }

            Log.Info("MotionDetection", $"Starting monitoring for {_channelsToAnalyze.Length} channels");

            _isRunning = true;

            _analysisTimer = new System.Timers.Timer(AnalysisIntervalMs);
            _analysisTimer.Elapsed += OnAnalysisTimerElapsed;
            _analysisTimer.AutoReset = true;
            _analysisTimer.Start();
        }
    }

    /// <summary>
    /// Stops the monitoring
    /// </summary>
    public void Stop()
    {
        lock (_lock)
        {
            _isRunning = false;
            _analysisTimer?.Stop();
            _analysisTimer?.Dispose();
            _analysisTimer = null;

            // Disables frame capture for all channels
            foreach (var ch in _channelsToAnalyze)
            {
                _frames.DisableCapture(ch);
            }

            _previousFrames.Clear();
            _motionState.Clear();
            _lastMotionTime.Clear();
            _enabledChannels.Clear();
            _failingSteps.Clear();
            _channelsToAnalyze = Array.Empty<int>();

            Log.Info("MotionDetection", "Monitoring stopped");
        }
    }

    /// <summary>
    /// Enables or disables the monitoring for a specific channel
    /// </summary>
    public void EnableChannel(int channel, bool enabled)
    {
        bool raiseMotionReset = false;
        lock (_lock)
        {
            _enabledChannels[channel] = enabled;
            if (enabled)
            {
                _frames.EnableCapture(channel, AnalysisWidth, AnalysisHeight);
            }
            else
            {
                _frames.DisableCapture(channel);
                _previousFrames.Remove(channel);
                if (_motionState.TryGetValue(channel, out var wasMotion) && wasMotion)
                {
                    _motionState[channel] = false;
                    raiseMotionReset = true;
                }
            }
        }

        // Notifies outside the lock
        if (raiseMotionReset)
        {
            MotionStateChanged?.Invoke(this, new MotionEventArgs(channel, false));
        }
    }

    /// <summary>
    /// Sets the motion detection sensitivity for a specific channel
    /// </summary>
    /// <param name="channel">Channel number</param>
    /// <param name="sensitivity">Threshold (e.g. 0.02 = 2%, lower values = more sensitive)</param>
    public void SetChannelSensitivity(int channel, double sensitivity)
    {
        lock (_lock)
        {
            _channelSensitivity[channel] = sensitivity;
            Log.Info("MotionDetection", $"CH{channel} sensitivity set to {sensitivity:P1}");
        }
    }

    /// <summary>
    /// Gets the sensitivity for a channel (default if not set)
    /// </summary>
    private double GetChannelSensitivity(int channel)
    {
        lock (_lock)
        {
            return _channelSensitivity.GetValueOrDefault(channel, MotionThreshold);
        }
    }

    /// <summary>
    /// Timer tick, on a pool thread. It is not <c>async</c>: an exception from an
    /// <c>async void</c> on a pool thread closes the process, while the one from a synchronous
    /// handler is swallowed by the timer without saying so. That is why the round goes through
    /// <see cref="Guarded"/>, which writes it to the log.
    /// </summary>
    private void OnAnalysisTimerElapsed(object? sender, ElapsedEventArgs e) => AnalyzeOnce();

    /// <summary>
    /// One analysis round: all the enabled channels, then the end of the expired motions. At 160x120
    /// in grayscale the comparison costs very little; the old round-robin with N channels
    /// made the round (N x interval) longer than the cooldown, losing motion events.
    /// An error on one channel stops neither the other channels nor the following rounds. The timer calls it;
    /// it is internal so that the tests can call it without waiting for the timer.
    /// </summary>
    internal void AnalyzeOnce() => Guarded("analysis round", () =>
    {
        int[] channels;
        lock (_lock)
        {
            if (!_isRunning) return;
            channels = _channelsToAnalyze
                .Where(ch => _enabledChannels.GetValueOrDefault(ch, false))
                .ToArray();
        }

        foreach (var channel in channels)
            Guarded($"CH{channel}", () => AnalyzeChannel(channel));
        Guarded("end of motion", CheckMotionCooldown);
    });

    /// <summary>
    /// The boundary of the analysis round: runs a step and, if it fails, writes the error to the log
    /// and lets it go on. The round repeats twice a second: the same error repeated
    /// on the same step is written in full only the first time, then only with <c>--verbose</c>,
    /// until the step succeeds again.
    /// </summary>
    private void Guarded(string step, Action action)
    {
        try
        {
            action();
            _failingSteps.TryRemove(step, out _);
        }
        catch (Exception ex)
        {
            // Boundary of a loop that must stay alive: nothing that happens in a round
            // (unexpected frame, error of whoever listens to the event) must stop the detection
            var signature = $"{ex.GetType().FullName}: {ex.Message}";
            bool repeated = _failingSteps.TryGetValue(step, out var previous) && previous == signature;
            _failingSteps[step] = signature;
            if (repeated)
                Log.Debug("MotionDetection", $"{step}: same error as the previous round: {signature}");
            else
                Log.Warning("MotionDetection", $"{step}: error in motion detection, retrying at the next round", ex);
        }
    }

    /// <summary>
    /// Analyzes a single channel for motion
    /// </summary>
    private void AnalyzeChannel(int channel)
    {
        // 1. Get the frame already in grayscale from memory (zero disk I/O)
        var currentFrame = _frames.GetLastFrame(channel);
        if (currentFrame == null || currentFrame.Length == 0)
            return;

        // 2. Compare with the previous frame
        bool isMotion = false;
        bool raiseMotionStarted = false;
        lock (_lock)
        {
            // A frame of a different size from the previous one is not compared: it becomes the new reference
            if (_previousFrames.TryGetValue(channel, out var previousFrame) && currentFrame.Length == previousFrame.Length)
            {
                isMotion = DetectMotion(currentFrame, previousFrame, channel);
            }

            // Save a copy of the current frame
            _previousFrames[channel] = (byte[])currentFrame.Clone();

            var previousState = _motionState.GetValueOrDefault(channel, false);
            if (isMotion && !previousState)
            {
                _motionState[channel] = true;
                _lastMotionTime[channel] = DateTime.Now;
                raiseMotionStarted = true;
            }
            else if (isMotion)
            {
                // Update the time of the last motion
                _lastMotionTime[channel] = DateTime.Now;
            }
        }

        // 3. Notify outside the lock: the handler touches the Dispatcher and with the
        // lock held a wait cycle arises with Stop() called from the UI thread
        if (raiseMotionStarted)
        {
            Log.Info("MotionDetection", $"MOTION CH{channel}");
            MotionStateChanged?.Invoke(this, new MotionEventArgs(channel, true));
        }
    }

    /// <summary>
    /// Checks the cooldown and resets motion if needed
    /// </summary>
    private void CheckMotionCooldown()
    {
        var now = DateTime.Now;
        List<int> channelsToReset = new();

        lock (_lock)
        {
            foreach (var kvp in _lastMotionTime)
            {
                if (_motionState.GetValueOrDefault(kvp.Key, false) &&
                    (now - kvp.Value).TotalMilliseconds > MotionCooldownMs)
                {
                    channelsToReset.Add(kvp.Key);
                }
            }

            foreach (var channel in channelsToReset)
            {
                _motionState[channel] = false;
            }
        }

        // Notifies outside the lock
        foreach (var channel in channelsToReset)
        {
            Log.Info("MotionDetection", $"Motion reset CH{channel}");
            MotionStateChanged?.Invoke(this, new MotionEventArgs(channel, false));
        }
    }

    /// <summary>
    /// Detects motion by comparing two frames
    /// </summary>
    private bool DetectMotion(byte[] currentFrame, byte[] previousFrame, int channel)
    {
        if (currentFrame.Length != previousFrame.Length)
            return false;

        int changedPixels = 0;
        int totalPixels = currentFrame.Length;

        for (int i = 0; i < totalPixels; i++)
        {
            var diff = Math.Abs(currentFrame[i] - previousFrame[i]);
            if (diff > PixelDiffThreshold)
                changedPixels++;
        }

        double changeRatio = (double)changedPixels / totalPixels;

        // Uses the channel's specific sensitivity (or the default)
        var threshold = GetChannelSensitivity(channel);
        return changeRatio > threshold;
    }

    public void Dispose()
    {
        Stop();
    }

    /// <summary>The frames captured by LibVLC: the source used by the program.</summary>
    private sealed class CapturedFrames(FrameCaptureService capture) : IFrameSource
    {
        public void EnableCapture(int channel, int width, int height) => capture.EnableCapture(channel, width, height);
        public void DisableCapture(int channel) => capture.DisableCapture(channel);
        public byte[]? GetLastFrame(int channel) => capture.GetLastFrame(channel);
    }
}

/// <summary>
/// Where <see cref="MotionDetectionService"/> takes the frames to compare from, in
/// grayscale: in the program <see cref="FrameCaptureService"/>, in the tests frames written by hand.
/// </summary>
public interface IFrameSource
{
    void EnableCapture(int channel, int width, int height);

    void DisableCapture(int channel);

    /// <summary>The channel's last frame, one byte per pixel; null if there is none yet.</summary>
    byte[]? GetLastFrame(int channel);
}

/// <summary>
/// Motion detection event arguments
/// </summary>
public class MotionEventArgs : EventArgs
{
    public int Channel { get; }
    public bool IsMotionDetected { get; }
    public DateTime Timestamp { get; }

    public MotionEventArgs(int channel, bool isMotionDetected)
    {
        Channel = channel;
        IsMotionDetected = isMotionDetected;
        Timestamp = DateTime.Now;
    }
}
