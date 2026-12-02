using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// Le disposizioni con nome: una fotografia di come sono messe le telecamere (posizione e
/// visibilità di ognuna, telecamera principale, tipo di disposizione) che si può richiamare.
/// Lavora sulla configurazione e basta: chi la usa salva e ridisegna.
/// </summary>
public static class LayoutPresets
{
    /// <summary>La disposizione con quel nome, senza distinguere maiuscole e minuscole.</summary>
    public static LayoutPreset? Find(AppConfig config, string? name) => name == null
        ? null
        : config.LayoutPresets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>I nomi nell'ordine in cui vanno mostrati.</summary>
    public static List<string> Names(AppConfig config) =>
        config.LayoutPresets.Select(p => p.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Fotografa lo stato corrente in una disposizione.</summary>
    /// <param name="layoutType">Il tipo di disposizione a video, nella forma salvata in configurazione.</param>
    public static LayoutPreset Capture(AppConfig config, string name, string layoutType) => new()
    {
        Name = name,
        LayoutType = layoutType,
        FocusCamera = config.Layout.FocusCamera,
        Positions = config.Cameras.ToDictionary(c => c.Channel, c => c.Position),
        HiddenChannels = config.Cameras.Where(c => !c.Enabled).Select(c => c.Channel).ToList()
    };

    /// <summary>
    /// Salva una disposizione; una con lo stesso nome viene sostituita, tenendo il nome com'era
    /// scritto la prima volta. Ritorna quella salvata.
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
    /// Riporta posizioni, visibilità e telecamera principale a quelle della disposizione. Le
    /// telecamere aggiunte dopo che è stata salvata restano come sono.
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
    /// Vero se telecamera principale, posizioni e visibilità sono ancora quelle della disposizione
    /// (il tipo di disposizione a video lo confronta chi chiama).
    /// </summary>
    public static bool Matches(AppConfig config, LayoutPreset preset) =>
        preset.FocusCamera == config.Layout.FocusCamera
        && config.Cameras.All(c => !preset.Positions.TryGetValue(c.Channel, out var position)
                                   || (position == c.Position && c.Enabled == !preset.HiddenChannels.Contains(c.Channel)));
}
