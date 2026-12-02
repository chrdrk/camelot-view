using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>Una telecamera come esce dalla scheda «Telecamere» delle Impostazioni.</summary>
public sealed record CameraEdit(
    int Channel, string Name, string RecorderName, bool Enabled, bool MotionDetectionEnabled,
    string Quality, double MotionSensitivity, string DirectIp);

/// <summary>
/// Porta nella configurazione l'elenco delle telecamere modificato nelle Impostazioni: quali
/// canali ci sono, le opzioni di ognuno, e il numero di canali scritto a mano. Lavora solo sulla
/// configurazione, senza interfaccia.
/// </summary>
public static class CameraListEditor
{
    /// <param name="config">La configurazione da aggiornare.</param>
    /// <param name="edits">Le telecamere del pannello: quelle che non ci sono vengono tolte, le nuove aggiunte in fondo.</param>
    /// <param name="desiredCount">
    /// Il «Numero canali» scritto a mano, se è un numero valido. Se differisce dall'elenco, aggiunge
    /// canali in fondo alla numerazione o toglie quelli con il numero più alto.
    /// </param>
    /// <param name="detectedNames">I nomi letti dal registratore, per i canali aggiunti dal numero.</param>
    public static void Apply(AppConfig config, IReadOnlyList<CameraEdit> edits, int? desiredCount, IReadOnlyDictionary<int, string> detectedNames)
    {
        SyncChannels(config, edits);
        foreach (var edit in edits) ApplyOptions(config, edit);
        if (desiredCount is int count && count != config.Cameras.Count) Resize(config, count, detectedNames);
        CompactPositions(config);
    }

    /// <summary>L'elenco dei canali diventa quello del pannello; i nuovi vanno in fondo alla disposizione.</summary>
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

        // In eccesso: via quelle con il numero di canale più alto
        foreach (var camera in config.Cameras.OrderByDescending(c => c.Channel).Take(config.Cameras.Count - count).ToList())
            config.Cameras.Remove(camera);
    }

    private static int NextPosition(AppConfig config) => config.Cameras.Count > 0 ? config.Cameras.Max(c => c.Position) + 1 : 0;

    /// <summary>Le posizioni tornano 0, 1, 2… nello stesso ordine.</summary>
    private static void CompactPositions(AppConfig config)
    {
        var ordered = config.Cameras.OrderBy(c => c.Position).ToList();
        for (int i = 0; i < ordered.Count; i++) ordered[i].Position = i;
    }
}
