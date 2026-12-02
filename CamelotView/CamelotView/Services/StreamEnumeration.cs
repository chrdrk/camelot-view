using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// Rileva una volta le risoluzioni dei flussi (principale e secondario) delle telecamere che non
/// le hanno ancora in configurazione: servono alla qualità «Auto» per scegliere il flusso adatto
/// alla dimensione del riquadro. Una telecamera alla volta, per non caricare il dispositivo.
/// </summary>
public static class StreamEnumeration
{
    /// <summary>Le telecamere a video di cui non si conoscono ancora le risoluzioni.</summary>
    public static List<CameraConfig> Missing(AppConfig config) =>
        config.Cameras.Where(c => c.Enabled && c.DetectedStreams.Count == 0 && config.HasSource(c.Channel)).ToList();

    /// <summary>
    /// Interroga i flussi delle telecamere date e scrive le risoluzioni trovate nella loro
    /// configurazione. Ritorna vero se qualcosa è cambiato (e la configurazione va salvata).
    /// </summary>
    /// <param name="stop">Chiesto prima di ogni telecamera: vero per smettere (chiusura del programma).</param>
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
