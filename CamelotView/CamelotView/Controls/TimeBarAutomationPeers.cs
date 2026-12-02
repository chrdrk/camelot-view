using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using CamelotView.Localization;

namespace CamelotView.Controls;

/// <summary>
/// The two hand-drawn bars of the Recordings as seen by automation (screen readers,
/// UI tests): a slider with a value in seconds. Reading the value gives the
/// position; setting it does what the click at that point does.
/// </summary>
public abstract class TimeBarAutomationPeer(FrameworkElement owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

    protected override bool IsControlElementCore() => true;

    protected override bool IsContentElementCore() => true;

    /// <summary>The name given by the view (<c>AutomationProperties.Name</c>) or, if missing, the bar's default one.</summary>
    protected override string GetNameCore()
    {
        var name = base.GetNameCore();
        return string.IsNullOrEmpty(name) ? DefaultName : name;
    }

    protected abstract string DefaultName { get; }

    public override object GetPattern(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.RangeValue ? this : base.GetPattern(patternInterface);

    public bool IsReadOnly => !Owner.IsEnabled;

    public double Minimum => 0;

    public abstract double Maximum { get; }

    public abstract double Value { get; }

    public abstract double SmallChange { get; }

    public abstract double LargeChange { get; }

    /// <summary>Like the click on the bar at that point: the request goes to whoever listens to the bar.</summary>
    public void SetValue(double value)
    {
        if (!IsEnabled()) throw new ElementNotEnabledException();
        if (double.IsNaN(value) || value < Minimum || value > Maximum) throw new ArgumentOutOfRangeException(nameof(value));
        Choose(value);
    }

    protected abstract void Choose(double value);

    /// <summary>Tells whoever listens (a screen reader) that the value has changed.</summary>
    internal void RaiseValueChanged(double oldValue, double newValue) =>
        RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, oldValue, newValue);
}

/// <summary>The position bar: value = seconds from the start of the interval being played.</summary>
public sealed class PlaybackBarAutomationPeer(PlaybackBar owner) : TimeBarAutomationPeer(owner)
{
    private PlaybackBar Bar => (PlaybackBar)Owner;

    protected override string GetClassNameCore() => nameof(PlaybackBar);

    protected override string DefaultName => RecordingsText.PositionBarName;

    public override double Maximum => Bar.DurationSeconds;

    public override double Value => Bar.Position;

    public override double SmallChange => 1;

    public override double LargeChange => 10;

    protected override void Choose(double value) => Bar.RequestSeek(value);
}

/// <summary>
/// The bar of a day: value = seconds from midnight of the last time chosen. Setting it
/// chooses that time, like the click: the playback starts from there.
/// </summary>
public sealed class DayTimelineBarAutomationPeer(DayTimelineBar owner) : TimeBarAutomationPeer(owner)
{
    private DayTimelineBar Bar => (DayTimelineBar)Owner;

    protected override string GetClassNameCore() => nameof(DayTimelineBar);

    protected override string DefaultName => RecordingsText.DayTimelineDefaultName;

    protected override string GetHelpTextCore()
    {
        var help = base.GetHelpTextCore();
        return string.IsNullOrEmpty(help) ? Bar.Description : help;
    }

    public override double Maximum => DayTimelineBar.LastSecond;

    public override double Value => Bar.ChosenTime.TotalSeconds;

    public override double SmallChange => 60;

    public override double LargeChange => 3600;

    protected override void Choose(double value) => Bar.Choose(TimeSpan.FromSeconds(value));
}
