using System.Windows;
using System.Windows.Media;

namespace CamelotView.Themes;

/// <summary>
/// I pennelli del tema (<c>Themes/DarkTheme.xaml</c>) per il codice che colora o disegna a mano.
/// È l'unico posto in cui il codice nomina i colori: nelle viste e nel resto del codice non si
/// scrivono valori di colore, così cambiare il tema vuol dire cambiare un file solo.
/// </summary>
public static class ThemeBrushes
{
    /// <summary>Il pennello con quella chiave; trasparente se il tema non è caricato.</summary>
    public static Brush Get(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Transparent;

    public static Brush BgWindow => Get("Brush.Bg.Window");
    public static Brush FgSecondary => Get("Brush.Fg.Secondary");
    public static Brush FgMuted => Get("Brush.Fg.Muted");

    /// <summary>I posti in evidenza nelle miniature delle disposizioni.</summary>
    public static Brush AccentHover => Get("Brush.Accent.Hover");
    public static Brush Success => Get("Brush.Success");
    public static Brush Danger => Get("Brush.Danger");

    /// <summary>Barra semitrasparente sopra il video.</summary>
    public static Brush Overlay => Get("Brush.Overlay");

    /// <summary>La stessa barra quando è il punto di presa per trascinare il riquadro.</summary>
    public static Brush OverlayAccent => Get("Brush.Overlay.Accent");

    /// <summary>Icona spenta sopra il video.</summary>
    public static Brush FgOnVideoDim => Get("Brush.Fg.OnVideo.Dim");

    /// <summary>Cornice e icona di un riquadro con movimento in corso.</summary>
    public static Brush MotionFrame => Get("Brush.Motion.Frame");

    public static Brush StatusPlaying => Get("Brush.Status.Playing");
    public static Brush StatusConnecting => Get("Brush.Status.Connecting");
    public static Brush StatusError => Get("Brush.Status.Error");
    public static Brush StatusStopped => Get("Brush.Status.Stopped");
}
