using System.Windows;
using System.Windows.Media;

namespace CamelotView.Themes;

/// <summary>
/// The theme brushes (<c>Themes/DarkTheme.xaml</c>) for code that colors or draws by hand.
/// It is the only place where the code names colors: the views and the rest of the code contain
/// no color values, so changing the theme means changing a single file.
/// </summary>
public static class ThemeBrushes
{
    /// <summary>The brush with that key; transparent if the theme is not loaded.</summary>
    public static Brush Get(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Transparent;

    public static Brush BgWindow => Get("Brush.Bg.Window");
    public static Brush FgSecondary => Get("Brush.Fg.Secondary");
    public static Brush FgMuted => Get("Brush.Fg.Muted");

    /// <summary>The highlighted slots in the layout thumbnails.</summary>
    public static Brush AccentHover => Get("Brush.Accent.Hover");
    public static Brush Success => Get("Brush.Success");
    public static Brush Danger => Get("Brush.Danger");

    /// <summary>Semi-transparent bar over the video.</summary>
    public static Brush Overlay => Get("Brush.Overlay");

    /// <summary>The same bar when it is the grip for dragging the tile.</summary>
    public static Brush OverlayAccent => Get("Brush.Overlay.Accent");

    /// <summary>Dimmed icon over the video.</summary>
    public static Brush FgOnVideoDim => Get("Brush.Fg.OnVideo.Dim");

    /// <summary>Frame and icon of a tile with motion in progress.</summary>
    public static Brush MotionFrame => Get("Brush.Motion.Frame");

    public static Brush StatusPlaying => Get("Brush.Status.Playing");
    public static Brush StatusConnecting => Get("Brush.Status.Connecting");
    public static Brush StatusError => Get("Brush.Status.Error");
    public static Brush StatusStopped => Get("Brush.Status.Stopped");
}
