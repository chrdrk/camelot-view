using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>A camera as it comes out of the "Cameras" tab of the Settings.</summary>
public sealed record CameraEdit(
    int Channel, string Name, string RecorderName, bool Enabled, bool MotionDetectionEnabled,
    string Quality, double MotionSensitivity, string DirectIp);

/// <summary>
/// Carries into the configuration the camera list edited in the Settings: which channels
/// there are, the options of each one, and the number of channels typed by hand. It works only
/// on the configuration, without interface.
/// </summary>
public static class CameraListEditor
{
    /// <param name="config">The configuration to update.</param>
    /// <param name="edits">The cameras of the panel: those missing are removed, new ones are added at the end.</param>
    /// <param name="desiredCount">
    /// The "Number of channels" typed by hand, if it is a valid number. If it differs from the list,
    /// it adds channels at the end of the numbering or removes those with the highest number.
    /// </param>
    /// <param name="detectedNames">The names read from the recorder, for the channels added by the number.</param>
    public static void Apply(AppConfig config, IReadOnlyList<CameraEdit> edits, int? desiredCount, IReadOnlyDictionary<int, string> detectedNames)
    {
        SyncChannels(config, edits);
        foreach (var edit in edits) ApplyOptions(config, edit);
        if (desiredCount is int count && count != config.Cameras.Count) Resize(config, count, detectedNames);
        CompactPositions(config);
    }

    /// <summary>The channel list becomes the panel's; new ones go at the end of the layout.</summary>
    private static void SyncChannels(AppConfig config, IReadOnlyList<CameraEdit> edits)
    {
        var kept = edits.Select(e => e.Channel).ToHashSet();
        config.Cameras.RemoveAll(c => !kept.Contains(c.Channel));
        foreach (var edit in edits.Where(e => config.Cameras.All(c => c.Channel != e.Channel)))
            config.Cameras.Add(new CameraConfig { Channel = edit.Channel, Position = NextPosition(config) });
    }

    private static void ApplyOptions(AppConfig config, CameraEdit edit)
    {
        var camera = config.Cameras.FirstOrDefault(c => c.Channel == edit.Channel);
        if (camera == null) return;

        var name = edit.Name.Trim();
        camera.Name = name.Length == 0 ? $"Camera {edit.Channel}" : name;
        camera.RecorderName = edit.RecorderName;
        camera.Enabled = edit.Enabled;
        camera.MotionDetectionEnabled = edit.MotionDetectionEnabled;
        camera.Quality = edit.Quality;
        camera.MotionSensitivity = edit.MotionSensitivity;
        camera.DirectIp = edit.DirectIp.Trim();
    }

    private static void Resize(AppConfig config, int count, IReadOnlyDictionary<int, string> detectedNames)
    {
        while (config.Cameras.Count < count)
        {
            int channel = config.Cameras.Count > 0 ? config.Cameras.Max(c => c.Channel) + 1 : 1;
            config.Cameras.Add(new CameraConfig
            {
                Channel = channel,
                Name = detectedNames.TryGetValue(channel, out var detected) ? detected : $"Camera {channel}",
                Enabled = true,
                Position = NextPosition(config)
            });
        }

        // Too many: remove those with the highest channel number
        foreach (var camera in config.Cameras.OrderByDescending(c => c.Channel).Take(config.Cameras.Count - count).ToList())
            config.Cameras.Remove(camera);
    }

    private static int NextPosition(AppConfig config) => config.Cameras.Count > 0 ? config.Cameras.Max(c => c.Position) + 1 : 0;

    /// <summary>The positions go back to 0, 1, 2… in the same order.</summary>
    private static void CompactPositions(AppConfig config)
    {
        var ordered = config.Cameras.OrderBy(c => c.Position).ToList();
        for (int i = 0; i < ordered.Count; i++) ordered[i].Position = i;
    }
}
