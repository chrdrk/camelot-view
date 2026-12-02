using System.Collections.ObjectModel;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CamelotView.ViewModels;

/// <summary>
/// The "Layouts" page: the list of all the layouts (built-in, named,
/// custom) with the live view bar, the actions on the list and the editor of the
/// custom layouts. The actions on the list (bar, order, deletion, new named layout) take effect
/// at once; the editor works on a copy that takes effect from "Save".
///
/// The layout on screen is held by <see cref="LiveLayoutViewModel"/>: "Save the layout on
/// screen" goes through it, and on returning to the live view it reviews what was changed or deleted here.
/// Created and used from the UI thread.
/// </summary>
public sealed partial class LayoutsViewModel : ObservableObject
{
    private readonly AppConfig _config;
    private readonly Action _save;
    private readonly LiveLayoutViewModel _live;
    private readonly LayoutsEffects _effects;

    /// <param name="config">The configuration: the layouts and the bar.</param>
    /// <param name="save">Writes the configuration to disk.</param>
    /// <param name="live">The state of the live view, to take a snapshot of it.</param>
    /// <param name="effects">The questions to the user.</param>
    public LayoutsViewModel(AppConfig config, Action save, LiveLayoutViewModel live, LayoutsEffects effects)
    {
        _config = config;
        _save = save;
        _live = live;
        _effects = effects;
    }

    /// <summary>All the layouts: first those of the bar in their order, then the others.</summary>
    public ObservableCollection<LayoutEntryViewModel> Entries { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedInfo), nameof(ShowsInfo), nameof(DeleteTip))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateCommand), nameof(DeleteCommand))]
    public partial LayoutEntryViewModel? Selected { get; set; }

    /// <summary>The open editor (a selected custom layout, or a new one), null if none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditor), nameof(ShowsInfo))]
    [NotifyCanExecuteChangedFor(nameof(SaveEditorCommand), nameof(CancelEditorCommand))]
    public partial CustomLayoutEditorViewModel? Editor { get; private set; }

    public bool HasEditor => Editor != null;

    /// <summary>True when a layout that is not edited here is selected: its explanation is shown.</summary>
    public bool ShowsInfo => Editor == null && Selected != null;

    /// <summary>What can be done with the selected layout, if it is not a custom one.</summary>
    public string SelectedInfo => Selected?.Entry.Kind switch
    {
        LayoutSpecies.Automatic => LayoutsText.InfoAutomatic,
        LayoutSpecies.Photo => LayoutsText.InfoPhoto,
        _ => string.Empty,
    };

    /// <summary>The tooltip of "Delete": what it does, or why it cannot (shown also when it is disabled).</summary>
    public string DeleteTip => Entries.Count <= 1 ? LayoutsText.DeleteButtonTipLast
        : Selected == null ? LayoutsText.DeleteButtonTipNoSelection
        : LayoutsText.DeleteButtonTip;

    /// <summary>The tooltip of "Restore built-in layouts": what it does, or why there is nothing to do.</summary>
    public string RestoreTip => LayoutCatalog.HasRemovedAutomatics(_config)
        ? LayoutsText.RestoreButtonTip
        : LayoutsText.RestoreButtonTipNothing;

    /// <summary>How many layouts are in the bar.</summary>
    [ObservableProperty]
    public partial string BarSummary { get; private set; } = string.Empty;

    /// <summary>The outcome of the last action.</summary>
    public StatusLine Message { get; } = new();

    // ------------------------------------------------------------------ loading

    /// <summary>Entering the page: the list from the configuration, no selection, no editor.</summary>
    public void Load()
    {
        Editor = null;
        Selected = null;
        Entries.Clear();
        Message.Set(string.Empty);
        Refresh();
    }

    /// <summary>
    /// Realigns the list with the configuration without rebuilding it: the rows that stay are the same
    /// (selection and editor stay), the removed ones disappear, the new ones go into their place.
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
        BarSummary = TextLookup.Format(LayoutsText.BarSummary, bar.Count, LayoutCatalog.MaxInBar);

        // Deleting depends on how many layouts are left, restoring on the deleted built-in ones
        DeleteCommand.NotifyCanExecuteChanged();
        RestoreAutomaticsCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(DeleteTip));
        OnPropertyChanged(nameof(RestoreTip));
    }

    private LayoutEntryViewModel? Row(string key) => Entries.FirstOrDefault(r => LayoutCatalog.SameKey(r.Key, key));

    // ------------------------------------------------------------------ selection

    partial void OnSelectedChanged(LayoutEntryViewModel? value)
    {
        // The row of the editor already open (after a save, or when realigning the list): the editor stays
        if (value != null && Editor?.Key == value.Key) return;

        var custom = value == null ? null : LayoutCatalog.FindCustom(_config, value.Key);
        Editor = custom == null ? null : CustomLayoutEditorViewModel.For(custom, _config.Cameras);
    }

    // ------------------------------------------------------------------ bar

    /// <summary>The "In the bar" tick of a row.</summary>
    [RelayCommand]
    private void ToggleBar(LayoutEntryViewModel? row)
    {
        if (row == null) return;
        if (LayoutCatalog.SetInBar(_config, row.Key, !row.InBar))
        {
            _save();
            Message.Set(TextLookup.Format(row.InBar ? LayoutsText.RemovedFromBar : LayoutsText.AddedToBar, row.Name));
        }
        else if (!row.InBar)
        {
            Message.Set(TextLookup.Format(LayoutsText.BarFull, LayoutCatalog.MaxInBar), error: true);
        }
        Refresh();
        // The check box has already flipped by itself on the click: it goes back to the model state even when it does not change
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

    // ------------------------------------------------------------------ actions on the list

    /// <summary>"New": the editor of a 2×2 custom layout with the first visible cameras; it is saved with "Save".</summary>
    [RelayCommand]
    private void New()
    {
        var channels = _config.Cameras.Where(c => c.Enabled).OrderBy(c => c.Position).Select(c => (int?)c.Channel);
        OpenDraft(LayoutCatalog.UniqueName(_config, LayoutsText.NewLayoutName), "2x2", channels);
    }

    /// <summary>
    /// "Duplicate": a new custom layout starting from the selected one; from a built-in or a
    /// named layout it takes the nearest catalog shape and the same cameras in the same order.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDuplicate))]
    private void Duplicate()
    {
        if (Selected == null) return;
        var name = LayoutCatalog.UniqueName(_config, TextLookup.Format(LayoutsText.CopyName, Selected.Name));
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
        Message.Set(LayoutsText.ChooseShapeAndCameras);
    }

    /// <summary>
    /// "Delete": any layout but the last one, after confirmation. A built-in one comes back with
    /// "Restore built-in layouts", and the question says so.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        if (!CanDelete()) return;
        var name = Selected!.Name;
        var question = Selected.IsAutomatic ? LayoutsText.DeleteAutomaticQuestion : LayoutsText.DeleteQuestion;
        if (!_effects.Confirm(LayoutsText.DeleteTitle, TextLookup.Format(question, name))) return;

        if (!LayoutCatalog.Remove(_config, Selected.Key)) return;
        _save();
        Log.Info("Layouts", $"Deleted \"{name}\"");
        Selected = null;
        Refresh();
        Message.Set(TextLookup.Format(LayoutsText.Deleted, name));
    }

    private bool CanDelete() => Selected != null && Entries.Count > 1;

    /// <summary>"Restore built-in layouts": the deleted built-in layouts come back into the list.</summary>
    [RelayCommand(CanExecute = nameof(CanRestoreAutomatics))]
    private void RestoreAutomatics()
    {
        int count = LayoutCatalog.RestoreAutomatics(_config);
        if (count == 0) return;
        _save();
        Log.Info("Layouts", $"Restored {count} built-in layouts");
        Refresh();
        Message.Set(TextLookup.FormatCount(count, LayoutsText.RestoredOne, LayoutsText.RestoredMany));
    }

    private bool CanRestoreAutomatics() => LayoutCatalog.HasRemovedAutomatics(_config);

    /// <summary>
    /// "Save the layout on screen": a snapshot of what the live view was showing. A name already
    /// used by another named layout replaces it, after confirmation; that of a layout
    /// of another kind does not.
    /// </summary>
    [RelayCommand]
    private void SavePhoto()
    {
        var plan = _live.PlanPresetSave(_effects.AskName(LayoutsText.SavePhotoTitle,
            LayoutsText.SavePhotoPrompt, _live.SuggestedPresetName));
        if (plan == null) return;

        // The name of a layout of another kind (built-in ones included, also when deleted) is not replaced
        if (LayoutCatalog.IsNameTaken(_config, plan.Name, LayoutCatalog.PhotoKey(plan.Name)))
        {
            Message.Set(TextLookup.Format(LayoutsText.NameTakenChooseAnother, plan.Name), error: true);
            return;
        }
        if (plan.Overwrites != null
            && !_effects.Confirm(LayoutsText.SavePhotoTitle, TextLookup.Format(LayoutsText.OverwriteQuestion, plan.Overwrites)))
            return;

        var outcome = _live.SavePreset(plan.Name);
        Refresh();
        Selected = Row(LayoutCatalog.PhotoKey(plan.Name));
        Message.Set(outcome.Message ?? string.Empty);
    }

    // ------------------------------------------------------------------ editor

    /// <summary>"Save" of the editor: writes the custom layout into the configuration (new or replaced).</summary>
    [RelayCommand(CanExecute = nameof(HasEditor))]
    private void SaveEditor()
    {
        var editor = Editor;
        if (editor == null) return;
        var name = editor.Name.Trim();
        editor.Error = name.Length == 0 ? LayoutsText.ErrorNameRequired
            : LayoutCatalog.IsNameTaken(_config, name, editor.Key) ? TextLookup.Format(LayoutsText.ErrorNameTaken, name)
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
        Log.Info("Layouts", $"Saved \"{name}\": shape {layout.Shape}, cameras {string.Join(",", layout.Channels.Select(c => c?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"))}");

        Editor = CustomLayoutEditorViewModel.For(layout, _config.Cameras);
        Refresh();
        Selected = Row(LayoutCatalog.CustomKey(layout.Id));
        Message.Set(TextLookup.Format(LayoutsText.Saved, name));
    }

    /// <summary>"Cancel" of the editor: a new one disappears, a saved one goes back to how it was.</summary>
    [RelayCommand(CanExecute = nameof(HasEditor))]
    private void CancelEditor()
    {
        var custom = LayoutCatalog.FindCustom(_config, Editor?.Key);
        Editor = custom == null ? null : CustomLayoutEditorViewModel.For(custom, _config.Cameras);
        Message.Set(LayoutsText.ChangesDiscarded);
    }
}
