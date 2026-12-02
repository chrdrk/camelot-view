using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// The named layouts: a photo of how the cameras are arranged (position and
/// visibility of each, main camera, layout type) that can be recalled.
/// It works on the configuration and nothing else: the caller saves and redraws.
/// </summary>
public static class LayoutPresets
{
    /// <summary>The layout with that name, case-insensitively.</summary>
    public static LayoutPreset? Find(AppConfig config, string? name) => name == null
        ? null
        : config.LayoutPresets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The names in the order in which they are to be shown.</summary>
    public static List<string> Names(AppConfig config) =>
        config.LayoutPresets.Select(p => p.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Captures the current state in a layout.</summary>
    /// <param name="layoutType">The type of the layout on screen, in the form saved in the configuration.</param>
    public static LayoutPreset Capture(AppConfig config, string name, string layoutType) => new()
    {
        Name = name,
        LayoutType = layoutType,
        FocusCamera = config.Layout.FocusCamera,
        Positions = config.Cameras.ToDictionary(c => c.Channel, c => c.Position),
        HiddenChannels = config.Cameras.Where(c => !c.Enabled).Select(c => c.Channel).ToList()
    };

    /// <summary>
    /// Saves a layout; one with the same name is replaced, keeping the name as it was
    /// written the first time. Returns the saved one.
    /// </summary>
    public static LayoutPreset Save(AppConfig config, string name, string layoutType)
    {
        var existing = Find(config, name);
        if (existing != null) config.LayoutPresets.Remove(existing);

        var preset = Capture(config, existing?.Name ?? name, layoutType);
        config.LayoutPresets.Add(preset);
        return preset;
    }

    /// <summary>
    /// Restores positions, visibility and main camera to those of the layout. The
    /// cameras added after it was saved stay as they are.
    /// </summary>
    public static void Apply(AppConfig config, LayoutPreset preset)
    {
        foreach (var camera in config.Cameras)
        {
            if (!preset.Positions.TryGetValue(camera.Channel, out var position)) continue;
            camera.Position = position;
            camera.Enabled = !preset.HiddenChannels.Contains(camera.Channel);
        }
        config.Layout.FocusCamera = preset.FocusCamera;
    }

    /// <summary>
    /// True if main camera, positions and visibility are still those of the layout
    /// (the type of the layout on screen is compared by the caller).
    /// </summary>
    public static bool Matches(AppConfig config, LayoutPreset preset) =>
        preset.FocusCamera == config.Layout.FocusCamera
        && config.Cameras.All(c => !preset.Positions.TryGetValue(c.Channel, out var position)
                                   || (position == c.Position && c.Enabled == !preset.HiddenChannels.Contains(c.Channel)));
}
