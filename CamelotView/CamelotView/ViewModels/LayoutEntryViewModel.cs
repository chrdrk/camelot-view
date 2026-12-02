using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>Una riga dell'elenco della pagina «Disposizioni»: la disposizione e il suo posto nella barra del dal vivo.</summary>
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

    /// <summary>Vero se la disposizione ha un pulsante nella barra del dal vivo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BarChecked))]
    public partial bool InBar { get; internal set; }

    /// <summary>
    /// La spunta «Nella barra del dal vivo»: legge <see cref="InBar"/>; scritta dalla casella, chiede
    /// alla pagina di mettere o togliere (che può rifiutare: la barra ne tiene al massimo sei).
    /// </summary>
    public bool BarChecked
    {
        get => InBar;
        set
        {
            if (value != InBar) BarRequested?.Invoke(this);
        }
    }

    /// <summary>Chi decide quando la casella chiede di cambiare (la pagina).</summary>
    internal Action<LayoutEntryViewModel>? BarRequested { get; set; }

    /// <summary>Ripete lo stato della barra a chi lo mostra, anche se non è cambiato (una richiesta rifiutata).</summary>
    internal void AnnounceInBar()
    {
        OnPropertyChanged(nameof(InBar));
        OnPropertyChanged(nameof(BarChecked));
    }

    /// <summary>La scorciatoia del suo pulsante («Ctrl+1»), vuota fuori dalla barra.</summary>
    [ObservableProperty]
    public partial string Shortcut { get; internal set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanMoveUp { get; internal set; }

    [ObservableProperty]
    public partial bool CanMoveDown { get; internal set; }

    /// <summary>Il nome che leggono UI Automation e gli strumenti di accessibilità per la riga.</summary>
    public override string ToString() => Name;
}
