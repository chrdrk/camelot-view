using System.Collections.ObjectModel;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CamelotView.ViewModels;

/// <summary>
/// La pagina «Disposizioni»: l'elenco di tutte le disposizioni (automatiche, fotografie,
/// personalizzate) con la barra del dal vivo, le azioni sull'elenco e l'editor delle
/// personalizzate. Le azioni sull'elenco (barra, ordine, eliminazione, nuova fotografia) valgono
/// subito; l'editor lavora su una copia che vale da «Salva».
///
/// La disposizione a video la tiene <see cref="LiveLayoutViewModel"/>: «Salva la disposizione a
/// video» passa da lui, e tornando al dal vivo lui rivede ciò che qui è stato cambiato o eliminato.
/// Si crea e si usa dal thread dell'interfaccia.
/// </summary>
public sealed partial class LayoutsViewModel : ObservableObject
{
    private readonly AppConfig _config;
    private readonly Action _save;
    private readonly LiveLayoutViewModel _live;
    private readonly LayoutsEffects _effects;

    /// <param name="config">La configurazione: le disposizioni e la barra.</param>
    /// <param name="save">Scrive la configurazione su disco.</param>
    /// <param name="live">Lo stato del dal vivo, per fotografarlo.</param>
    /// <param name="effects">Le domande all'utente.</param>
    public LayoutsViewModel(AppConfig config, Action save, LiveLayoutViewModel live, LayoutsEffects effects)
    {
        _config = config;
        _save = save;
        _live = live;
        _effects = effects;
    }

    /// <summary>Tutte le disposizioni: prima quelle della barra nel loro ordine, poi le altre.</summary>
    public ObservableCollection<LayoutEntryViewModel> Entries { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedInfo), nameof(ShowsInfo))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateCommand), nameof(DeleteCommand))]
    public partial LayoutEntryViewModel? Selected { get; set; }

    /// <summary>L'editor aperto (una personalizzata selezionata, o una nuova), null se nessuno.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditor), nameof(ShowsInfo))]
    [NotifyCanExecuteChangedFor(nameof(SaveEditorCommand), nameof(CancelEditorCommand))]
    public partial CustomLayoutEditorViewModel? Editor { get; private set; }

    public bool HasEditor => Editor != null;

    /// <summary>Vero quando è selezionata una disposizione che non si modifica qui: se ne mostra la spiegazione.</summary>
    public bool ShowsInfo => Editor == null && Selected != null;

    /// <summary>Cosa si può fare con la disposizione selezionata, se non è una personalizzata.</summary>
    public string SelectedInfo => Selected?.Entry.Kind switch
    {
        LayoutSpecies.Automatic => "Disposizione automatica: si calcola dalle telecamere visibili (Impostazioni, scheda Telecamere) e non si modifica. Per una disposizione tua, con le telecamere che scegli posto per posto, usa «Duplica».",
        LayoutSpecies.Photo => "Fotografia: ricorda disposizione, posizioni, telecamere nascoste e telecamera principale del momento in cui è stata salvata. Per cambiarla, applicala nel dal vivo, sistema e salva di nuovo con lo stesso nome.",
        _ => string.Empty,
    };

    /// <summary>Quante disposizioni ci sono nella barra.</summary>
    [ObservableProperty]
    public partial string BarSummary { get; private set; } = string.Empty;

    /// <summary>L'esito dell'ultima azione.</summary>
    public StatusLine Message { get; } = new();

    // ------------------------------------------------------------------ caricamento

    /// <summary>Entrando nella pagina: l'elenco dalla configurazione, nessuna selezione, nessun editor.</summary>
    public void Load()
    {
        Editor = null;
        Selected = null;
        Entries.Clear();
        Message.Set(string.Empty);
        Refresh();
    }

    /// <summary>
    /// Riallinea l'elenco alla configurazione senza rifarlo: le righe che restano sono le stesse
    /// (selezione ed editor restano), quelle tolte spariscono, le nuove entrano al loro posto.
    /// </summary>
    private void Refresh()
    {
        var bar = LayoutCatalog.BarKeys(_config);
        var all = LayoutCatalog.All(_config);
        var wanted = bar.Select(k => all.First(e => e.Key == k)).Concat(all.Where(e => !bar.Contains(e.Key))).ToList();

        for (int i = Entries.Count - 1; i >= 0; i--)
            if (!wanted.Any(e => e.Key == Entries[i].Key)) Entries.RemoveAt(i);

        for (int i = 0; i < wanted.Count; i++)
        {
            var row = Entries.FirstOrDefault(r => r.Key == wanted[i].Key);
            if (row == null) Entries.Insert(i, row = new LayoutEntryViewModel(wanted[i]) { BarRequested = ToggleBar });
            else if (Entries.IndexOf(row) != i) Entries.Move(Entries.IndexOf(row), i);

            row.Entry = wanted[i];
            int position = bar.IndexOf(row.Key);
            row.InBar = position >= 0;
            row.Shortcut = position >= 0 ? $"Ctrl+{position + 1}" : string.Empty;
            row.CanMoveUp = position > 0;
            row.CanMoveDown = position >= 0 && position < bar.Count - 1;
        }
        BarSummary = $"Nella barra del dal vivo: {bar.Count} su {LayoutCatalog.MaxInBar}";
    }

    private LayoutEntryViewModel? Row(string key) => Entries.FirstOrDefault(r => LayoutCatalog.SameKey(r.Key, key));

    // ------------------------------------------------------------------ selezione

    partial void OnSelectedChanged(LayoutEntryViewModel? value)
    {
        // La riga dell'editor già aperto (dopo un salvataggio, o riallineando l'elenco): l'editor resta
        if (value != null && Editor?.Key == value.Key) return;

        var custom = value == null ? null : LayoutCatalog.FindCustom(_config, value.Key);
        Editor = custom == null ? null : CustomLayoutEditorViewModel.For(custom, _config.Cameras);
    }

    // ------------------------------------------------------------------ barra

    /// <summary>La spunta «Nella barra del dal vivo» di una riga.</summary>
    [RelayCommand]
    private void ToggleBar(LayoutEntryViewModel? row)
    {
        if (row == null) return;
        if (LayoutCatalog.SetInBar(_config, row.Key, !row.InBar))
        {
            _save();
            Message.Set(row.InBar ? $"«{row.Name}» tolta dalla barra" : $"«{row.Name}» aggiunta alla barra");
        }
        else if (!row.InBar)
        {
            Message.Set($"La barra tiene al massimo {LayoutCatalog.MaxInBar} disposizioni: togline prima una", error: true);
        }
        Refresh();
        // La casella si è già girata da sé al clic: torna allo stato del modello anche quando non cambia
        row.AnnounceInBar();
    }

    [RelayCommand]
    private void MoveUp(LayoutEntryViewModel? row) => Move(row, -1);

    [RelayCommand]
    private void MoveDown(LayoutEntryViewModel? row) => Move(row, +1);

    private void Move(LayoutEntryViewModel? row, int delta)
    {
        if (row == null || !LayoutCatalog.Move(_config, row.Key, delta)) return;
        _save();
        Refresh();
    }

    // ------------------------------------------------------------------ azioni sull'elenco

    /// <summary>«Nuova»: l'editor di una personalizzata 2×2 con le prime telecamere visibili; si salva con «Salva».</summary>
    [RelayCommand]
    private void New()
    {
        var channels = _config.Cameras.Where(c => c.Enabled).OrderBy(c => c.Position).Select(c => (int?)c.Channel);
        OpenDraft(LayoutCatalog.UniqueName(_config, "Nuova disposizione"), "2x2", channels);
    }

    /// <summary>
    /// «Duplica»: una personalizzata nuova a partire da quella selezionata; da un'automatica o da una
    /// fotografia prende la forma del catalogo più vicina e le stesse telecamere nello stesso ordine.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDuplicate))]
    private void Duplicate()
    {
        if (Selected == null) return;
        var name = LayoutCatalog.UniqueName(_config, $"{Selected.Name} (copia)");
        if (LayoutCatalog.FindCustom(_config, Selected.Key) is { } custom)
        {
            OpenDraft(name, custom.Shape, custom.Channels);
            return;
        }
        var definition = LayoutCatalog.DefinitionOf(_config, Selected.Key);
        if (definition == null) return;
        var channels = definition.Cells.OrderBy(c => c.Position).Where(c => c.CameraChannel != null).Select(c => c.CameraChannel);
        OpenDraft(name, LayoutCatalog.ShapeLike(definition).Id, channels);
    }

    private bool CanDuplicate() => Selected != null;

    private void OpenDraft(string name, string shapeId, IEnumerable<int?> channels)
    {
        Selected = null;
        Editor = new CustomLayoutEditorViewModel(null, name, shapeId, channels, _config.Cameras);
        Message.Set("Scegli forma e telecamere, poi «Salva»");
    }

    /// <summary>«Elimina»: una personalizzata o una fotografia, dopo la conferma. Le automatiche restano.</summary>
    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        if (Selected == null || Selected.IsAutomatic) return;
        var name = Selected.Name;
        if (!_effects.Confirm("Elimina disposizione", $"Eliminare la disposizione «{name}»?")) return;

        if (!LayoutCatalog.Remove(_config, Selected.Key)) return;
        _save();
        Log.Info("Disposizioni", $"Eliminata «{name}»");
        Selected = null;
        Refresh();
        Message.Set($"Disposizione «{name}» eliminata");
    }

    private bool CanDelete() => Selected is { IsAutomatic: false };

    /// <summary>
    /// «Salva la disposizione a video»: una fotografia di ciò che il dal vivo mostrava. Un nome già
    /// usato da un'altra fotografia la sostituisce, dopo la conferma; quello di una disposizione
    /// di un'altra specie no.
    /// </summary>
    [RelayCommand]
    private void SavePhoto()
    {
        var plan = _live.PlanPresetSave(_effects.AskName("Salva la disposizione a video",
            "Nome della fotografia (un nome esistente la sovrascrive):", _live.SuggestedPresetName));
        if (plan == null) return;

        if (LayoutCatalog.All(_config).Any(e => e.Kind != LayoutSpecies.Photo && string.Equals(e.Name, plan.Name, StringComparison.OrdinalIgnoreCase)))
        {
            Message.Set($"Il nome «{plan.Name}» è già di un'altra disposizione: scegline un altro", error: true);
            return;
        }
        if (plan.Overwrites != null
            && !_effects.Confirm("Salva la disposizione a video", $"La disposizione «{plan.Overwrites}» esiste già. Vuoi sovrascriverla?"))
            return;

        var outcome = _live.SavePreset(plan.Name);
        Refresh();
        Selected = Row(LayoutCatalog.PhotoKey(plan.Name));
        Message.Set(outcome.Message ?? string.Empty);
    }

    // ------------------------------------------------------------------ editor

    /// <summary>«Salva» dell'editor: scrive la personalizzata in configurazione (nuova o sostituita).</summary>
    [RelayCommand(CanExecute = nameof(HasEditor))]
    private void SaveEditor()
    {
        var editor = Editor;
        if (editor == null) return;
        var name = editor.Name.Trim();
        editor.Error = name.Length == 0 ? "Scrivi un nome"
            : LayoutCatalog.IsNameTaken(_config, name, editor.Key) ? $"Il nome «{name}» è già di un'altra disposizione"
            : string.Empty;
        if (editor.Error.Length > 0)
        {
            Message.Set(editor.Error, error: true);
            return;
        }

        var layout = LayoutCatalog.FindCustom(_config, editor.Key);
        if (layout == null)
        {
            layout = new CustomLayout { Id = LayoutCatalog.NewCustomId(_config) };
            _config.CustomLayouts.Add(layout);
        }
        layout.Name = name;
        layout.Shape = editor.Shape.Id;
        layout.Channels = editor.Channels;
        _save();
        Log.Info("Disposizioni", $"Salvata «{name}»: forma {layout.Shape}, telecamere {string.Join(",", layout.Channels.Select(c => c?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"))}");

        Editor = CustomLayoutEditorViewModel.For(layout, _config.Cameras);
        Refresh();
        Selected = Row(LayoutCatalog.CustomKey(layout.Id));
        Message.Set($"Disposizione «{name}» salvata");
    }

    /// <summary>«Annulla» dell'editor: una nuova sparisce, una salvata torna com'era.</summary>
    [RelayCommand(CanExecute = nameof(HasEditor))]
    private void CancelEditor()
    {
        var custom = LayoutCatalog.FindCustom(_config, Editor?.Key);
        Editor = custom == null ? null : CustomLayoutEditorViewModel.For(custom, _config.Cameras);
        Message.Set("Modifiche annullate");
    }
}
