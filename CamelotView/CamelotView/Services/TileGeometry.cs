using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// How wide the video inside a tile really is, in screen pixels: the "Auto" quality
/// needs it to choose between main and sub stream. Only geometry, no interface.
/// </summary>
public static class TileGeometry
{
    private const double DefaultAspect = 16.0 / 9.0;

    /// <param name="areaWidth">Width of the tiles area, in device-independent units.</param>
    /// <param name="areaHeight">Height of the tiles area.</param>
    /// <param name="dpiScale">Screen scale (1.5 = 150%).</param>
    /// <param name="columns">Columns of the layout.</param>
    /// <param name="rows">Rows of the layout.</param>
    /// <param name="columnSpan">Columns taken by the tile.</param>
    /// <param name="rowSpan">Rows taken by the tile.</param>
    /// <param name="videoAspect">Width/height ratio of the video; 0 or less = 16:9.</param>
    public static int EffectiveVideoWidthPx(double areaWidth, double areaHeight, double dpiScale,
        int columns, int rows, int columnSpan, int rowSpan, double videoAspect)
    {
        double cellWidth = areaWidth * dpiScale * columnSpan / Math.Max(1, columns);
        double cellHeight = areaHeight * dpiScale * rowSpan / Math.Max(1, rows);
        double aspect = videoAspect > 0 ? videoAspect : DefaultAspect;

        // If the tile is "wider" than the video, black bars remain at the sides: the height rules
        return (int)Math.Min(cellWidth, cellHeight * aspect);
    }

    /// <summary>
    /// When the layout changes, a stream already open is restarted only to go up in quality: the
    /// tile has grown and the sub stream is no longer enough. To go down nothing is
    /// interrupted: the main stream in a small tile costs a bit more decoding and that is all.
    /// </summary>
    public static bool NeedsBetterStream(StreamQuality open, StreamQuality wanted) =>
        open == StreamQuality.SubStream && wanted == StreamQuality.MainStream;

    /// <summary>The width/height ratio of a camera's detected streams, or 0 if they are not known.</summary>
    public static double VideoAspect(CameraConfig camera)
    {
        var stream = camera.DetectedStreams.FirstOrDefault(s => s.Height > 0);
        return stream == null ? 0 : (double)stream.Width / stream.Height;
    }
}
