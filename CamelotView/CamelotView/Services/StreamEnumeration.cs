using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// Detects once the resolutions of the streams (main and sub) of the cameras that do not
/// have them in the configuration yet: the "Auto" quality needs them to choose the stream suited
/// to the size of the tile. One camera at a time, so as not to load the device.
/// </summary>
public static class StreamEnumeration
{
    /// <summary>The cameras on screen whose resolutions are not known yet.</summary>
    public static List<CameraConfig> Missing(AppConfig config) =>
        config.Cameras.Where(c => c.Enabled && c.DetectedStreams.Count == 0 && config.HasSource(c.Channel)).ToList();

    /// <summary>
    /// Queries the streams of the given cameras and writes the resolutions found into their
    /// configuration. Returns true if something changed (and the configuration must be saved).
    /// </summary>
    /// <param name="stop">Asked before every camera: true to stop (program shutdown).</param>
    public static async Task<bool> DetectAsync(AppConfig config, IReadOnlyList<CameraConfig> cameras, CameraService service, Func<bool> stop)
    {
        bool changed = false;
        foreach (var camera in cameras)
        {
            if (stop()) return changed;

            var streams = new List<StreamInfo>();
            foreach (var (quality, label) in new[] { (StreamQuality.MainStream, "main"), (StreamQuality.SubStream, "sub") })
            {
                var resolution = await service.ProbeResolutionAsync(config.GetRtspUrl(camera.Channel, quality));
                if (resolution.HasValue)
                    streams.Add(new StreamInfo { Quality = label, Width = resolution.Value.Width, Height = resolution.Value.Height });
            }

            if (streams.Count > 0)
            {
                camera.DetectedStreams = streams;
                changed = true;
                Log.Info("StreamEnumeration", $"CH{camera.Channel} risoluzioni: " +
                    string.Join(", ", streams.Select(s => $"{s.Quality} {s.Width}x{s.Height}")));
            }
        }
        return changed;
    }
}
