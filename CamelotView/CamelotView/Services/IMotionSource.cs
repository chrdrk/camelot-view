namespace CamelotView.Services;

/// <summary>
/// Source of motion detection events.
/// Two interchangeable implementations:
///   - <see cref="MotionDetectionService"/> (local pixel analysis, fallback)
///   - <see cref="MetadataMotionSource"/> (native NVR events via ONVIF RTSP metadata)
/// The UI consumes only <see cref="MotionStateChanged"/> and does not know which source is active.
/// </summary>
public interface IMotionSource : IDisposable
{
    /// <summary>
    /// Raised when the motion state of a channel changes (true=start, false=end).
    /// It can arrive from a background thread: the handlers must use the Dispatcher.
    /// </summary>
    event EventHandler<MotionEventArgs>? MotionStateChanged;

    /// <summary>
    /// Starts monitoring the given channels.
    /// </summary>
    void Start(IEnumerable<int> channels);

    /// <summary>
    /// Stops monitoring and releases the associated network/capture resources
    /// (the object stays reusable with a new Start).
    /// </summary>
    void Stop();

    /// <summary>
    /// Sets the per-channel sensitivity. Relevant only to the pixel analysis;
    /// in the metadata source the sensitivity lives on the camera (no-op).
    /// </summary>
    void SetChannelSensitivity(int channel, double sensitivity);
}
