using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using CamelotView.Localization;

namespace CamelotView.Controls;

/// <summary>
/// Le due barre disegnate a mano delle Registrazioni viste dall'automazione (lettori di schermo,
/// prove dell'interfaccia): un cursore con un valore in secondi. Leggere il valore dice la
/// posizione; impostarlo fa ciò che fa il clic in quel punto.
/// </summary>
public abstract class TimeBarAutomationPeer(FrameworkElement owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

    protected override bool IsControlElementCore() => true;

    protected override bool IsContentElementCore() => true;

    /// <summary>Il nome dato dalla vista (<c>AutomationProperties.Name</c>) o, se manca, quello di serie della barra.</summary>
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

    /// <summary>Come il clic sulla barra in quel punto: la richiesta va a chi ascolta la barra.</summary>
    public void SetValue(double value)
    {
        if (!IsEnabled()) throw new ElementNotEnabledException();
        if (double.IsNaN(value) || value < Minimum || value > Maximum) throw new ArgumentOutOfRangeException(nameof(value));
        Choose(value);
    }

    protected abstract void Choose(double value);

    /// <summary>Avvisa chi ascolta (un lettore di schermo) che il valore è cambiato.</summary>
    internal void RaiseValueChanged(double oldValue, double newValue) =>
        RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, oldValue, newValue);
}

/// <summary>La barra della posizione: valore = secondi dall'inizio dell'intervallo riprodotto.</summary>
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
/// La barra di una giornata: valore = secondi dalla mezzanotte dell'ultima ora scelta. Impostarlo
/// sceglie quell'ora, come il clic: la riproduzione parte da lì.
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
