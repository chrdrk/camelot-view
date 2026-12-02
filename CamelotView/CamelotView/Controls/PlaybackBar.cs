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
/// Progress bar of the playback with:
///  - the recorded intervals (continuous/motion/alarm) of the current interval,
///  - the position cursor,
///  - zoom (mouse wheel around the cursor, or methods ZoomIn/ZoomOut/ZoomReset)
///    and scrolling (dragging with the right or middle button),
///  - tooltip that follows the mouse with relative time and absolute time of day,
///  - left click = seek request.
/// All the times are in seconds from the start of the interval (RangeStart).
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

    /// <summary>Current position in seconds from the start of the interval.</summary>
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

    /// <summary>Seek request (seconds from the start of the interval) after a click or from automation.</summary>
    public event EventHandler<SeekRequestedEventArgs>? SeekRequested;

    /// <summary>Current zoom factor (1 = whole interval).</summary>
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

    /// <summary>Sets the interval being played and resets the zoom.</summary>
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

    /// <summary>Zoom around an instant (seconds), keeping it at the same position on screen.</summary>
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

    /// <summary>If zoomed, scrolls the view to keep the current position visible.</summary>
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

    /// <summary>Duration of the interval being played, in seconds: the end of the bar.</summary>
    public double DurationSeconds => _duration;

    /// <summary>
    /// Asks for a seek to a point (seconds from the start of the interval): the click does it, and
    /// automation (screen reader, tests) does it by setting the value of the bar.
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

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1502:Avoid excessive complexity", Justification = "Counted debt: method with too many branches, to be split")]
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

        // Segments (clipped to the view), first continuous then events on top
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

        // Ticks and labels with a "nice" step based on the visible span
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

        // Position cursor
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

    /// <summary>Step of the ticks (seconds) to have readable labels (~1 every 70 px).</summary>
    private static double PickStep(double spanSeconds, double width)
    {
        double[] steps = { 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 14400 };
        var target = spanSeconds / Math.Max(1, width / 70);
        foreach (var s in steps)
            if (s >= target) return s;
        return steps[^1];
    }

}

/// <summary>Seek request from the bar: the point, in seconds from the start of the interval.</summary>
public sealed class SeekRequestedEventArgs(double seconds) : EventArgs
{
    public double Seconds { get; } = seconds;
}
