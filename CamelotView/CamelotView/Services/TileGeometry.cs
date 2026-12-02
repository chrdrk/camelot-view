using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// Quanto è largo davvero, in pixel dello schermo, il video dentro un riquadro: serve alla qualità
/// «Auto» per scegliere fra flusso principale e secondario. Solo geometria, niente interfaccia.
/// </summary>
public static class TileGeometry
{
    private const double DefaultAspect = 16.0 / 9.0;

    /// <param name="areaWidth">Larghezza dell'area dei riquadri, in unità indipendenti dallo schermo.</param>
    /// <param name="areaHeight">Altezza dell'area dei riquadri.</param>
    /// <param name="dpiScale">Scala dello schermo (1,5 = 150%).</param>
    /// <param name="columns">Colonne della disposizione.</param>
    /// <param name="rows">Righe della disposizione.</param>
    /// <param name="columnSpan">Colonne occupate dal riquadro.</param>
    /// <param name="rowSpan">Righe occupate dal riquadro.</param>
    /// <param name="videoAspect">Rapporto larghezza/altezza del video; 0 o meno = 16:9.</param>
    public static int EffectiveVideoWidthPx(double areaWidth, double areaHeight, double dpiScale,
        int columns, int rows, int columnSpan, int rowSpan, double videoAspect)
    {
        double cellWidth = areaWidth * dpiScale * columnSpan / Math.Max(1, columns);
        double cellHeight = areaHeight * dpiScale * rowSpan / Math.Max(1, rows);
        double aspect = videoAspect > 0 ? videoAspect : DefaultAspect;

        // Se il riquadro è più «largo» del video, ai lati restano bande nere: comanda l'altezza
        return (int)Math.Min(cellWidth, cellHeight * aspect);
    }

    /// <summary>
    /// Cambiando disposizione, un flusso già aperto va riavviato solo per salire di qualità: il
    /// riquadro è cresciuto e il flusso secondario non basta più. Per scendere non si interrompe
    /// niente: il principale in un riquadro piccolo costa un po' di decodifica in più e basta.
    /// </summary>
    public static bool NeedsBetterStream(StreamQuality open, StreamQuality wanted) =>
        open == StreamQuality.SubStream && wanted == StreamQuality.MainStream;

    /// <summary>Il rapporto larghezza/altezza dei flussi rilevati di una telecamera, o 0 se non sono noti.</summary>
    public static double VideoAspect(CameraConfig camera)
    {
        var stream = camera.DetectedStreams.FirstOrDefault(s => s.Height > 0);
        return stream == null ? 0 : (double)stream.Width / stream.Height;
    }
}
