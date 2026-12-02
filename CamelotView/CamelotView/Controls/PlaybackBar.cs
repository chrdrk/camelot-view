using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using CamelotView.Models;
using CamelotView.Themes;

namespace CamelotView.Controls;

/// <summary>
/// Barra di avanzamento della riproduzione con:
///  - gli intervalli registrati (continua/movimento/allarme) dell'intervallo in corso,
///  - il cursore di posizione,
///  - zoom (rotellina del mouse attorno al cursore, o metodi ZoomIn/ZoomOut/ZoomReset)
///    e scorrimento (trascinamento con tasto destro o centrale),
///  - tooltip che segue il mouse con tempo relativo e ora assoluta,
///  - click sinistro = richiesta di seek.
/// Tutti i tempi sono in secondi dall'inizio dell'intervallo (RangeStart).
/// </summary>
public class PlaybackBar : FrameworkElement
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IEnumerable<RecordingSegment>), typeof(PlaybackBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PositionProperty = DependencyProperty.Register(
        nameof(Position), typeof(double), typeof(PlaybackBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, OnPositionChanged));

    public IEnumerable<RecordingSegment>? Segments
    {
        get => (IEnumerable<RecordingSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    /// <summary>Posizione corrente in secondi dall'inizio dell'intervallo.</summary>
    public double Position
    {
        get => (double)GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    private DateTime _rangeStart;
    private double _duration = 1;
    private double _viewStart;
    private double _viewEnd = 1;
    private const double MinViewSeconds = 10;

    private readonly ToolTip _tip = new() { Placement = PlacementMode.Relative };
    private Point? _panOrigin;
    private double _panViewStart;

    /// <summary>Richiesta di seek (secondi dall'inizio dell'intervallo) dopo un click o dall'automazione.</summary>
    public event EventHandler<SeekRequestedEventArgs>? SeekRequested;

    /// <summary>Fattore di zoom corrente (1 = intervallo intero).</summary>
    public double ZoomFactor => _duration / Math.Max(1e-6, _viewEnd - _viewStart);
    public event EventHandler? ZoomChanged;

    public PlaybackBar()
    {
        Height = 40;
        SnapsToDevicePixels = true;
        Cursor = Cursors.Hand;
        Focusable = false;
        _tip.PlacementTarget = this;
        MouseLeave += (s, e) => { _tip.IsOpen = false; if (_panOrigin == null) Cursor = Cursors.Hand; };
    }

    /// <summary>Imposta l'intervallo riprodotto e azzera lo zoom.</summary>
    public void SetRange(DateTime start, double durationSeconds, IEnumerable<RecordingSegment>? segments)
    {
        _rangeStart = start;
        _duration = Math.Max(1, durationSeconds);
        Segments = segments;
        _viewStart = 0;
        _viewEnd = _duration;
        Position = 0;
        InvalidateVisual();
        ZoomChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ zoom

    public void ZoomIn() => ZoomAround(Position, 2.0);
    public void ZoomOut() => ZoomAround(Position, 0.5);
    public void ZoomReset() { _viewStart = 0; _viewEnd = _duration; InvalidateVisual(); ZoomChanged?.Invoke(this, EventArgs.Empty); }

    /// <summary>Zoom attorno a un istante (secondi), mantenendolo alla stessa posizione a schermo.</summary>
    private void ZoomAround(double anchor, double factor)
    {
        var span = _viewEnd - _viewStart;
        var newSpan = Math.Clamp(span / factor, Math.Min(MinViewSeconds, _duration), _duration);
        if (Math.Abs(newSpan - span) < 1e-6) return;
        var frac = span > 0 ? (anchor - _viewStart) / span : 0.5;
        _viewStart = anchor - frac * newSpan;
        _viewEnd = _viewStart + newSpan;
        ClampView();
        InvalidateVisual();
        ZoomChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ClampView()
    {
        var span = _viewEnd - _viewStart;
        if (_viewStart < 0) { _viewStart = 0; _viewEnd = span; }
        if (_viewEnd > _duration) { _viewEnd = _duration; _viewStart = Math.Max(0, _duration - span); }
    }

    /// <summary>Se zoomata, fa scorrere la vista per tenere visibile la posizione corrente.</summary>
    private static void OnPositionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var bar = (PlaybackBar)d;
        if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged))
            (UIElementAutomationPeer.FromElement(bar) as PlaybackBarAutomationPeer)?.RaiseValueChanged((double)e.OldValue, (double)e.NewValue);
        var span = bar._viewEnd - bar._viewStart;
        if (span >= bar._duration) return;
        var pos = (double)e.NewValue;
        if (pos < bar._viewStart || pos > bar._viewEnd)
        {
            bar._viewStart = Math.Max(0, pos - span * 0.2);
            bar._viewEnd = bar._viewStart + span;
            bar.ClampView();
        }
    }

    // ------------------------------------------------------------------ coordinate

    private double SecondsAt(double x) => _viewStart + x / Math.Max(1, ActualWidth) * (_viewEnd - _viewStart);
    private double XOf(double seconds) => (seconds - _viewStart) / Math.Max(1e-6, _viewEnd - _viewStart) * ActualWidth;

    // ------------------------------------------------------------------ mouse

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        ZoomAround(SecondsAt(e.GetPosition(this).X), e.Delta > 0 ? 1.5 : 1 / 1.5);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.ClickCount == 2) { ZoomReset(); e.Handled = true; return; }
        RequestSeek(SecondsAt(e.GetPosition(this).X));
        e.Handled = true;
    }

    /// <summary>Durata dell'intervallo riprodotto, in secondi: il fondo della barra.</summary>
    public double DurationSeconds => _duration;

    /// <summary>
    /// Chiede un salto a un punto (secondi dall'inizio dell'intervallo): lo fa il clic, e lo fa
    /// l'automazione (lettore di schermo, prove) impostando il valore della barra.
    /// </summary>
    internal void RequestSeek(double seconds) => SeekRequested?.Invoke(this, new SeekRequestedEventArgs(Math.Clamp(seconds, 0, _duration)));

    protected override AutomationPeer OnCreateAutomationPeer() => new PlaybackBarAutomationPeer(this);

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton is MouseButton.Right or MouseButton.Middle)
        {
            _panOrigin = e.GetPosition(this);
            _panViewStart = _viewStart;
            Cursor = Cursors.SizeWE;
            CaptureMouse();
            e.Handled = true;
        }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_panOrigin != null && e.ChangedButton is MouseButton.Right or MouseButton.Middle)
        {
            _panOrigin = null;
            ReleaseMouseCapture();
            Cursor = Cursors.Hand;
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (ActualWidth <= 0) return;
        var p = e.GetPosition(this);

        if (_panOrigin != null)
        {
            var span = _viewEnd - _viewStart;
            var dx = (p.X - _panOrigin.Value.X) / ActualWidth * span;
            _viewStart = _panViewStart - dx;
            _viewEnd = _viewStart + span;
            ClampView();
            InvalidateVisual();
            _tip.IsOpen = false;
            return;
        }

        var sec = Math.Clamp(SecondsAt(p.X), 0, _duration);
        var t = TimeSpan.FromSeconds(sec);
        var abs = _rangeStart.AddSeconds(sec);
        var hit = FindSegment(abs);
        var text = $"{t:hh\\:mm\\:ss}  ·  {abs:HH:mm:ss}";
        if (hit != null) text += $"\n{hit.TypeLabel}";
        _tip.Content = text;
        _tip.HorizontalOffset = p.X + 14;
        _tip.VerticalOffset = -36;
        if (!_tip.IsOpen) _tip.IsOpen = true;
    }

    private RecordingSegment? FindSegment(DateTime abs)
    {
        if (Segments == null) return null;
        foreach (var s in Segments)
            if (abs >= s.StartDateTime && abs <= s.EndDateTime) return s;
        return null;
    }

    // ------------------------------------------------------------------ rendering

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1502:Avoid excessive complexity", Justification = "Debito contato: metodo con troppi rami, da spezzare")]
    protected override void OnRender(DrawingContext drawingContext)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        var bg = ThemeBrushes.Get("Brush.Bg.Control");
        var tick = ThemeBrushes.Get("Brush.Border.Control");
        var label = ThemeBrushes.Get("Brush.Fg.Muted");
        var regular = ThemeBrushes.Get("Brush.Rec.Regular");
        var motion = ThemeBrushes.Get("Brush.Rec.Motion");
        var alarm = ThemeBrushes.Get("Brush.Rec.Alarm");
        var head = ThemeBrushes.Get("Brush.Fg.Primary");

        const double labelsH = 14;
        var barTop = 0.0;
        var barH = h - labelsH;
        drawingContext.DrawRoundedRectangle(bg, null, new Rect(0, barTop, w, barH), 3, 3);

        // Segmenti (clip alla vista), prima continua poi eventi sopra
        if (Segments != null)
        {
            foreach (var pass in new[] { 0, 1 })
            {
                foreach (var s in Segments)
                {
                    var isEvent = s.Type.HasFlag(RecordingType.Motion) || s.Type.HasFlag(RecordingType.Alarm);
                    if ((pass == 0) == isEvent) continue;
                    var s0 = (s.StartDateTime - _rangeStart).TotalSeconds;
                    var s1 = (s.EndDateTime - _rangeStart).TotalSeconds + 1;
                    if (s1 < _viewStart || s0 > _viewEnd) continue;
                    var x1 = Math.Max(0, XOf(Math.Max(s0, _viewStart)));
                    var x2 = Math.Min(w, XOf(Math.Min(s1, _viewEnd)));
                    var brush = s.Type.HasFlag(RecordingType.Alarm) ? alarm : s.Type.HasFlag(RecordingType.Motion) ? motion : regular;
                    var top = isEvent ? barTop + 3 : barTop + 8;
                    var hh = isEvent ? barH - 6 : barH - 16;
                    drawingContext.DrawRectangle(brush, null, new Rect(x1, top, Math.Max(1, x2 - x1), hh));
                }
            }
        }

        // Tacche e etichette con passo "bello" in base allo span visibile
        var span = _viewEnd - _viewStart;
        var step = PickStep(span, w);
        var pen = new Pen(tick, 1);
        var typeface = new Typeface("Segoe UI");
        var first = Math.Ceiling(_viewStart / step) * step;
        for (var t = first; t <= _viewEnd + 1e-6; t += step)
        {
            var x = Math.Round(XOf(t)) + 0.5;
            if (x < 0 || x > w) continue;
            drawingContext.DrawLine(pen, new Point(x, barTop), new Point(x, barTop + barH));
            var abs = _rangeStart.AddSeconds(t);
            var txt = step >= 60 ? abs.ToString("HH:mm", CultureInfo.InvariantCulture) : abs.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            var ft = new FormattedText(txt, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, label,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var tx = Math.Min(w - ft.Width, Math.Max(0, x - ft.Width / 2));
            drawingContext.DrawText(ft, new Point(tx, barTop + barH + 1));
        }

        // Cursore di posizione
        if (Position >= _viewStart && Position <= _viewEnd)
        {
            var x = Math.Round(XOf(Position)) + 0.5;
            drawingContext.DrawLine(new Pen(head, 2), new Point(x, barTop), new Point(x, barTop + barH));
            var tri = new StreamGeometry();
            using (var g = tri.Open())
            {
                g.BeginFigure(new Point(x - 5, barTop), true, true);
                g.LineTo(new Point(x + 5, barTop), false, false);
                g.LineTo(new Point(x, barTop + 6), false, false);
            }
            drawingContext.DrawGeometry(head, null, tri);
        }
    }

    /// <summary>Passo delle tacche (secondi) per avere etichette leggibili (~1 ogni 70 px).</summary>
    private static double PickStep(double spanSeconds, double width)
    {
        double[] steps = { 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 14400 };
        var target = spanSeconds / Math.Max(1, width / 70);
        foreach (var s in steps)
            if (s >= target) return s;
        return steps[^1];
    }

}

/// <summary>Richiesta di salto dalla barra: il punto, in secondi dall'inizio dell'intervallo.</summary>
public sealed class SeekRequestedEventArgs(double seconds) : EventArgs
{
    public double Seconds { get; } = seconds;
}
