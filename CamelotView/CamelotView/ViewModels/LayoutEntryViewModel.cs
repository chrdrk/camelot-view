using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>A row of the list of the "Layouts" page: the layout and its place in the live view bar.</summary>
public sealed partial class LayoutEntryViewModel : ObservableObject
{
    public LayoutEntryViewModel(LayoutEntry entry) => Entry = entry;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(KindText), nameof(Preview))]
    public partial LayoutEntry Entry { get; internal set; }

    public string Key => Entry.Key;

    public string Name => Entry.Name;

    public string KindText => Entry.KindText;

    public LayoutPreview Preview => Entry.Preview;

    public bool IsAutomatic => Entry.Kind == LayoutSpecies.Automatic;

    public bool IsCustom => Entry.Kind == LayoutSpecies.Custom;

    /// <summary>True if the layout has a button in the live view bar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BarChecked))]
    public partial bool InBar { get; internal set; }

    /// <summary>
    /// The "In the live view bar" tick: it reads <see cref="InBar"/>; written by the check box, it asks
    /// the page to add or remove (which can refuse: the bar holds at most six).
    /// </summary>
    public bool BarChecked
    {
        get => InBar;
        set
        {
            if (value != InBar) BarRequested?.Invoke(this);
        }
    }

    /// <summary>Who decides when the check box asks to change (the page).</summary>
    internal Action<LayoutEntryViewModel>? BarRequested { get; set; }

    /// <summary>Repeats the bar state to whoever shows it, even if it did not change (a refused request).</summary>
    internal void AnnounceInBar()
    {
        OnPropertyChanged(nameof(InBar));
        OnPropertyChanged(nameof(BarChecked));
    }

    /// <summary>The shortcut of its button ("Ctrl+1"), empty outside the bar.</summary>
    [ObservableProperty]
    public partial string Shortcut { get; internal set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanMoveUp { get; internal set; }

    [ObservableProperty]
    public partial bool CanMoveDown { get; internal set; }

    /// <summary>The name that UI Automation and the accessibility tools read for the row.</summary>
    public override string ToString() => Name;
}
