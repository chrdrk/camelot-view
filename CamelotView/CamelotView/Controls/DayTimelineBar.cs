using System.Windows;
using System.Windows.Media;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Themes;

namespace CamelotView.Controls;

/// <summary>
/// 24-hour bar that draws the recording segments of a channel.
/// Colors: continuous = blue, motion = orange (wins if the segment is mixed),
/// alarm = yellow. Ticks every hour, highlighted every 6.
/// </summary>
public class DayTimelineBar : FrameworkElement
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IEnumerable<RecordingSegment>), typeof(DayTimelineBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable<RecordingSegment>? Segments
    {
        get => (IEnumerable<RecordingSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    private const double DaySeconds = 86400.0;

    /// <summary>Event (bubbling) raised on click: the time of day clicked.</summary>
    public static readonly RoutedEvent TimeClickedEvent = EventManager.RegisterRoutedEvent(
        nameof(TimeClicked), RoutingStrategy.Bubble, typeof(EventHandler<TimeClickedEventArgs>), typeof(DayTimelineBar));

    public event EventHandler<TimeClickedEventArgs> TimeClicked
    {
        add => AddHandler(TimeClickedEvent, value);
        remove => RemoveHandler(TimeClickedEvent, value);
    }

    // Tooltip that follows the cursor (the standard one stays still where it opened)
    private readonly System.Windows.Controls.ToolTip _tip = new()
    {
        Placement = System.Windows.Controls.Primitives.PlacementMode.Relative
    };

    public DayTimelineBar()
    {
        Height = 22;
        SnapsToDevicePixels = true;
        Cursor = System.Windows.Input.Cursors.Hand;
        _tip.PlacementTarget = this;
        MouseLeave += (s, e) => _tip.IsOpen = false;
    }

    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (ActualWidth <= 0) return;
        Choose(TimeSpan.FromSeconds(e.GetPosition(this).X / ActualWidth * DaySeconds));
        e.Handled = true;
    }

    /// <summary>The last second of the day (23:59:59), the end of the bar.</summary>
    public const double LastSecond = DaySeconds - 1;

    /// <summary>The last time chosen on the bar (with the click or from automation).</summary>
    public TimeSpan ChosenTime { get; private set; }

    /// <summary>
    /// Chooses a time of the day: the click does it, and automation (screen reader,
    /// tests) does it by setting the value of the bar. Raises <see cref="TimeClickedEvent"/> with
    /// the recorded interval that contains it, if there is one.
    /// </summary>
    internal void Choose(TimeSpan time)
    {
        var t = TimeSpan.FromSeconds(Math.Clamp(time.TotalSeconds, 0, LastSecond));
        ChosenTime = t;
        RaiseEvent(new TimeClickedEventArgs(TimeClickedEvent, this, t, SegmentAt(t)));
    }

    private RecordingSegment? SegmentAt(TimeSpan t) => Segments?.FirstOrDefault(s => t >= s.Start && t <= s.End);

    /// <summary>The intervals of the day in words, for those who cannot see the bar.</summary>
    public string Description
    {
        get
        {
            var segments = Segments?.ToList() ?? [];
            if (segments.Count == 0) return RecordingsText.NoRecordings;
            var shown = segments.Take(6).Select(s => $"{s.Start:hh\\:mm\\:ss} → {s.End:hh\\:mm\\:ss} {s.TypeLabel}");
            var more = segments.Count > 6 ? TextLookup.FormatCount(segments.Count - 6, RecordingsText.MoreSegmentsOne, RecordingsText.MoreSegmentsMany) : string.Empty;
            return TextLookup.Format(TextLookup.Plural(segments.Count, RecordingsText.TimelineDescriptionOne, RecordingsText.TimelineDescriptionMany), segments.Count, string.Join(", ", shown), more);
        }
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new DayTimelineBarAutomationPeer(this);

    protected override void OnRender(DrawingContext drawingContext)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        var bg = ThemeBrushes.Get("Brush.Bg.Control");
        var tick = ThemeBrushes.Get("Brush.Border");
        var regular = ThemeBrushes.Get("Brush.Rec.Regular");
        var motion = ThemeBrushes.Get("Brush.Rec.Motion");
        var alarm = ThemeBrushes.Get("Brush.Rec.Alarm");

        drawingContext.DrawRoundedRectangle(bg, null, new Rect(0, 0, w, h), 3, 3);

        // Segments: first the continuous recording (below), then motion/alarm (above)
        var segs = Segments?.ToList() ?? new List<RecordingSegment>();
        foreach (var pass in new[] { 0, 1 })
        {
            foreach (var s in segs)
            {
                var isEvent = s.Type.HasFlag(RecordingType.Motion) || s.Type.HasFlag(RecordingType.Alarm);
                if ((pass == 0) == isEvent) continue;

                var x1 = s.Start.TotalSeconds / DaySeconds * w;
                var x2 = (s.End.TotalSeconds + 1) / DaySeconds * w;
                var width = Math.Max(1.0, x2 - x1);
                var brush = s.Type.HasFlag(RecordingType.Alarm) ? alarm
                          : s.Type.HasFlag(RecordingType.Motion) ? motion
                          : regular;
                var top = isEvent ? 2 : 6;
                var height = isEvent ? h - 4 : h - 8;
                drawingContext.DrawRectangle(brush, null, new Rect(x1, top, width, height));
            }
        }

        // Hour ticks
        var pen = new Pen(tick, 1);
        for (int hour = 1; hour < 24; hour++)
        {
            var x = Math.Round(hour / 24.0 * w) + 0.5;
            var len = hour % 6 == 0 ? h : 4;
            drawingContext.DrawLine(pen, new Point(x, 0), new Point(x, len));
        }
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (ActualWidth <= 0) return;
        var pos = e.GetPosition(this).X;
        var seconds = pos / ActualWidth * DaySeconds;
        var t = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, LastSecond));
        var hit = SegmentAt(t);
        _tip.Content = hit != null
            ? $"{t:hh\\:mm\\:ss} — {hit.TypeLabel}\n{hit.Start:hh\\:mm\\:ss} → {hit.End:hh\\:mm\\:ss} ({hit.Duration:hh\\:mm\\:ss})\n{RecordingsText.TimelineTipPlayFromHere}"
            : $"{t:hh\\:mm\\:ss} — {RecordingsText.TimelineTipNoRecording}";
        _tip.HorizontalOffset = pos + 14;
        _tip.VerticalOffset = -40;
        if (!_tip.IsOpen) _tip.IsOpen = true;
    }

}

/// <summary>Arguments of the click on the timeline: time and segment under the cursor (if any).</summary>
public class TimeClickedEventArgs : RoutedEventArgs
{
    public TimeSpan Time { get; }
    public RecordingSegment? Segment { get; }
    public TimeClickedEventArgs(RoutedEvent evt, object source, TimeSpan time, RecordingSegment? segment) : base(evt, source)
    {
        Time = time;
        Segment = segment;
    }
}
