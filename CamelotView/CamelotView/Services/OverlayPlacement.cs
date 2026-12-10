using System.Globalization;

namespace CamelotView.Services;

/// <summary>A rectangle on the desktop in physical pixels, the unit Windows positions windows in.</summary>
public readonly record struct PixelRect(int Left, int Top, int Width, int Height)
{
    /// <summary>The rectangle between two corners given in fractions of a pixel.</summary>
    public static PixelRect FromCorners(double left, double top, double right, double bottom)
    {
        var l = (int)Math.Round(left);
        var t = (int)Math.Round(top);
        return new PixelRect(l, t, (int)Math.Round(right) - l, (int)Math.Round(bottom) - t);
    }

    public bool IsEmpty => Width <= 0 || Height <= 0;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Left},{Top} {Width}x{Height}");
}

/// <summary>
/// Whether the floating window that carries what is drawn over a video (name bar, buttons) is
/// where its video is. LibVLCSharp places that window in logical units; with monitors at
/// different scales the two can disagree by the ratio of the scales, so the comparison is made
/// in physical pixels.
/// </summary>
public static class OverlayPlacement
{
    /// <summary>
    /// A difference within this many pixels is rounding (the library and Windows round
    /// separately), not a misplacement: correcting it would start a tug of war.
    /// </summary>
    public const int TolerancePixels = 2;

    public static bool IsAligned(PixelRect video, PixelRect overlay) =>
        Math.Abs(video.Left - overlay.Left) <= TolerancePixels
        && Math.Abs(video.Top - overlay.Top) <= TolerancePixels
        && Math.Abs(video.Width - overlay.Width) <= TolerancePixels
        && Math.Abs(video.Height - overlay.Height) <= TolerancePixels;
}

/// <summary>
/// How many corrections in a row are allowed before giving up: if the window keeps moving
/// away, insisting would only make the two sides chase each other forever. After a pause the
/// count starts again, because the cause may be gone (the window is on another monitor).
/// </summary>
public sealed class OverlayCorrectionBudget(int maxInARow, TimeSpan pause)
{
    private int _asked;
    private long _firstAtMs;

    /// <summary>What to do with a misplaced window found now.</summary>
    public OverlayCorrection Ask(long nowMs)
    {
        if (_asked > 0 && nowMs - _firstAtMs > pause.TotalMilliseconds) _asked = 0;
        if (_asked == 0) _firstAtMs = nowMs;
        _asked++;
        if (_asked <= maxInARow) return OverlayCorrection.Correct;
        return _asked == maxInARow + 1 ? OverlayCorrection.GiveUp : OverlayCorrection.AlreadyGivenUp;
    }

    /// <summary>The window is in place: the next misplacement is a new story.</summary>
    public void Reset() => _asked = 0;
}

public enum OverlayCorrection
{
    /// <summary>Move the window over its video.</summary>
    Correct,

    /// <summary>Too many corrections in a row: stop, and say so (this answer comes once).</summary>
    GiveUp,

    /// <summary>Still stopped; nothing to say again.</summary>
    AlreadyGivenUp
}
