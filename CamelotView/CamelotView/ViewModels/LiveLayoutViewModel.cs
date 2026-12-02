using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>What the window has to redo with the tiles after an operation on the layout.</summary>
public enum LayoutRedraw
{
    /// <summary>Nothing: the tiles stay as they are.</summary>
    None,

    /// <summary>Bring <see cref="LiveLayoutViewModel.Layout"/> back on screen (the tiles that stay keep their stream).</summary>
    Layout,

    /// <summary>Swap only the two given tiles, without touching the streams.</summary>
    SwapTiles,
}

/// <summary>
/// The outcome of an operation on the layout.
/// </summary>
/// <param name="Changed">False if the request changed nothing (for example a control aligned from code).</param>
/// <param name="Redraw">What to redo with the tiles.</param>
/// <param name="Message">The caption for the status bar, if any.</param>
/// <param name="First">With <see cref="LayoutRedraw.SwapTiles"/>: the first channel to swap.</param>
/// <param name="Second">With <see cref="LayoutRedraw.SwapTiles"/>: the second.</param>
public sealed record LayoutOutcome(bool Changed, LayoutRedraw Redraw = LayoutRedraw.None, string? Message = null, int First = 0, int Second = 0)
{
    /// <summary>Nothing to do.</summary>
    public static LayoutOutcome Unchanged { get; } = new(false);

    /// <summary>The state changed (to align in the controls), the tiles stay.</summary>
    public static LayoutOutcome StateOnly(string? message = null) => new(true, LayoutRedraw.None, message);

    /// <summary>The layout has to be brought back on screen.</summary>
    public static LayoutOutcome Redrawn(string? message = null) => new(true, LayoutRedraw.Layout, message);
}

/// <summary>An item of the "Camera" list (the main camera).</summary>
public sealed record FocusCameraChoice(int Channel, string Label);

/// <summary>Before saving a named layout: the name and, if it replaces another one, which (to be asked).</summary>
public sealed record PresetSavePlan(string Name, string? Overwrites);

/// <summary>
/// The state of the live view layout and the decisions on how it changes: built-in
/// or custom layout, main camera, single view and return, lock,
/// named layouts. The window brings here every request through the method of whoever makes it
/// (button, double click on the tile, named layout, drag), aligns the controls
/// to this state and redraws the tiles according to the <see cref="LayoutOutcome"/>.
///
/// The requests have different effects depending on who makes them, and here they are spelled out:
/// <list type="bullet">
/// <item>button (<see cref="ChooseEntry"/>, which leads to <see cref="ChooseLayout"/>,
/// <see cref="ChooseCustom"/> or <see cref="SelectPreset"/>): towards the single view it remembers where
/// it comes from, towards the others it forgets; it saves the layout as the one to reopen at the next
/// start-up; it deselects the named layout;</item>
/// <item>double click (<see cref="ToggleSingleView"/>): it remembers, changes the main camera,
/// and does not touch the layout to reopen: with the program closed in single view, on restart
/// the previous layout is there (<see cref="RecoverAfterRestart"/>);</item>
/// <item>named layout (<see cref="SelectPreset"/>): it forgets the return and stays selected;</item>
/// <item>return from the single view: it reselects the named layout that was there, if on screen
/// that one is still there.</item>
/// </list>
/// A request that changes nothing (the control the window has just aligned fires
/// its event) returns <see cref="LayoutOutcome.Unchanged"/>: so no
/// re-entrancy switches are needed.
///
/// It works on the configuration like <see cref="LayoutPresets"/> and <see cref="CameraArrangement"/>;
/// it saves it with the function received. Created and used from the UI thread.
/// </summary>
public sealed partial class LiveLayoutViewModel : ObservableObject
{
    private readonly AppConfig _config;
    private readonly Action _save;

    /// <summary>Named layout selected before the single view (in memory only).</summary>
    private string? _returnPresetName;

    /// <param name="config">The configuration: initial state and place of the changes.</param>
    /// <param name="save">Writes the configuration to disk.</param>
    public LiveLayoutViewModel(AppConfig config, Action save)
    {
        _config = config;
        _save = save;
        RecoverAfterRestart();
        Layout = ParseLayout(config.Layout.Current);
        ActiveCustomId = LayoutCatalog.FindCustom(config, config.Layout.Current)?.Id;
        IsLocked = config.Layout.Locked;
    }

    // ------------------------------------------------------------------ state

    /// <summary>
    /// The built-in layout on screen. With a custom layout on screen (<see cref="ActiveCustomId"/>)
    /// it does not count and it is the grid.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMainCamera))]
    public partial LayoutType Layout { get; private set; }

    /// <summary>The custom layout on screen, null if a built-in one is on screen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMainCamera))]
    public partial string? ActiveCustomId { get; private set; }

    private CustomLayout? ActiveCustom => LayoutCatalog.FindCustom(_config, CustomKeyOrNull);

    private string? CustomKeyOrNull => ActiveCustomId == null ? null : LayoutCatalog.CustomKey(ActiveCustomId);

    /// <summary>
    /// The layout on screen in the form saved in the configuration: the key of the custom layout
    /// or the name of the built-in one.
    /// </summary>
    public string CurrentCode => CustomKeyOrNull ?? ToConfigName(Layout);

    /// <summary>
    /// The key of the layout to show as chosen in the bar: the selected named
    /// layout, otherwise the one on screen.
    /// </summary>
    public string ActiveKey => ActivePresetName is string preset ? LayoutCatalog.PhotoKey(preset) : CurrentCode;

    /// <summary>The layouts in the buttons of the bar, in order.</summary>
    public IReadOnlyList<LayoutEntry> BarEntries => LayoutCatalog.BarEntries(_config);

    /// <summary>The layouts of the "More" gallery: those that are not in the bar.</summary>
    public IReadOnlyList<LayoutEntry> OtherEntries => LayoutCatalog.OtherEntries(_config);

    /// <summary>True in the built-in single view ("Single" button or double click).</summary>
    public bool IsSingleView => ActiveCustomId == null && Layout == LayoutType.Fullscreen;

    /// <summary>What the layout is called in the log: the built-in type, or "Personalizzata".</summary>
    public string LogName => ActiveCustomId == null ? Layout.ToString() : "Personalizzata";

    /// <summary>Layout locked: no dragging and no swaps.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LockButtonText))]
    public partial bool IsLocked { get; private set; }

    /// <summary>The selected named layout, null if none.</summary>
    [ObservableProperty]
    public partial string? ActivePresetName { get; private set; }

    /// <summary>
    /// Built-in layouts with a main camera: the "Camera" list is visible. The
    /// custom layouts have the cameras chosen slot by slot and have no main one.
    /// </summary>
    public bool HasMainCamera => ActiveCustomId == null && Layout is LayoutType.Focus or LayoutType.Fullscreen;

    /// <summary>The lock button shows the available action.</summary>
    public string LockButtonText => IsLocked ? LiveText.UnlockButton : LiveText.LockButton;

    public int FocusCamera => _config.Layout.FocusCamera;

    /// <summary>True if, leaving the single view, there is a remembered layout to return to.</summary>
    public bool HasReturnLayout => _config.Layout.ReturnLayout != null;

    /// <summary>The visible cameras, in the order of the layout: the items of the "Camera" list.</summary>
    public IReadOnlyList<FocusCameraChoice> FocusChoices => EnabledCameras()
        .Select(c => new FocusCameraChoice(c.Channel, $"CH{c.Channel}: {c.Name}"))
        .ToList();

    /// <summary>
    /// The cameras a tile can be swapped with ("Swap with…"): the visible ones; in a
    /// custom layout all of them, because there the choice made slot by slot is what counts.
    /// </summary>
    public List<CameraConfig> SwapCandidates => ActiveCustomId == null ? EnabledCameras() : _config.Cameras.ToList();

    // ------------------------------------------------------------------ encoding in the configuration

    /// <summary>The layout type saved in the configuration ("5x2" and "3x3" are the historical names).</summary>
    public static LayoutType ParseLayout(string? value) => LayoutCatalog.ParseAutomatic(value);

    /// <summary>The layout type in the form saved in the configuration.</summary>
    public static string ToConfigName(LayoutType layout) => LayoutCatalog.AutomaticKey(layout);

    /// <summary>
    /// The computed layout on screen: rows, columns and the camera of each cell. The built-in ones
    /// on the visible cameras, the custom ones on their slots.
    /// </summary>
    public LayoutDefinition BuildDefinition() => ActiveCustom is { } custom
        ? LayoutCatalog.CustomDefinition(custom)
        : LayoutCatalog.AutomaticDefinition(_config.Cameras, Layout, _config.Layout.FocusCamera);

    // ------------------------------------------------------------------ start-up and settings

    /// <summary>
    /// Program closed while a camera was enlarged with the double click: that view is not
    /// the saved layout, so it starts again from the previous layout and gives it back
    /// its main camera. With the single view chosen from the button the memory stays.
    /// </summary>
    private void RecoverAfterRestart()
    {
        if (ParseLayout(_config.Layout.Current) == LayoutType.Fullscreen || _config.Layout.ReturnLayout == null) return;
        if (_config.Layout.ReturnFocusCamera is int focus && _config.Cameras.Any(c => c.Channel == focus))
            _config.Layout.FocusCamera = focus;
        ForgetReturn();
    }

    /// <summary>
    /// The main camera must be among the visible ones: if it was hidden or removed it
    /// falls back to the first. To be called when the camera list may have changed.
    /// </summary>
    public void ReviewFocusCamera()
    {
        var enabled = EnabledCameras();
        if (enabled.Count > 0 && enabled.All(c => c.Channel != _config.Layout.FocusCamera))
            _config.Layout.FocusCamera = enabled[0].Channel;
    }


    /// <summary>
    /// Settings saved: cameras, names and visibility may have changed, so the
    /// layout on screen no longer matches the selected named layout. The tiles
    /// are rebuilt by the return to the live view.
    /// </summary>
    public LayoutOutcome AfterSettingsSaved()
    {
        ReviewFocusCamera();
        ClearPreset();
        return LayoutOutcome.StateOnly();
    }

    /// <summary>
    /// Return to the live view from another view: in the "Layouts" page the layout on screen, or
    /// the selected named one, may have been changed or deleted. The one that no longer exists
    /// gives way to the grid; the tiles are rebuilt anyway (on leaving the live view they were closed).
    /// </summary>
    public LayoutOutcome EnterLive()
    {
        if (ActivePresetName != null && LayoutPresets.Find(_config, ActivePresetName) == null)
            ActivePresetName = null;
        if (ActiveCustomId != null && ActiveCustom == null)
        {
            Log.Info("MainWindow", "The custom layout on screen no longer exists: back to the grid");
            ActiveCustomId = null;
            Layout = LayoutType.Grid;
            _config.Layout.Current = ToConfigName(Layout);
            _save();
        }
        ReviewFocusCamera();
        return LayoutOutcome.Redrawn();
    }

    // ------------------------------------------------------------------ who asks for a change

    /// <summary>
    /// A button of the bar, an item of the "More" gallery or a shortcut: the layout with
    /// that key (<see cref="LayoutCatalog"/>), of any kind.
    /// </summary>
    public LayoutOutcome ChooseEntry(string key)
    {
        if (LayoutCatalog.SameKey(key, ActiveKey)) return LayoutOutcome.Unchanged;
        if (LayoutCatalog.AutomaticOf(key) is LayoutType layout) return ChooseLayout(layout);
        if (LayoutCatalog.FindCustom(_config, key) is { } custom) return ChooseCustom(custom.Id);
        if (LayoutCatalog.FindPhoto(_config, key) is { } photo) return SelectPreset(photo.Name);

        Log.Warning("MainWindow", $"Layout \"{key}\" not found");
        return LayoutOutcome.Unchanged;
    }

    /// <summary>Ctrl+1 … Ctrl+9: the layout in that position of the bar; nothing if there is none.</summary>
    public LayoutOutcome ChooseShortcut(int number)
    {
        var bar = LayoutCatalog.BarKeys(_config);
        return number >= 1 && number <= bar.Count ? ChooseEntry(bar[number - 1]) : LayoutOutcome.Unchanged;
    }

    /// <summary>A built-in layout chosen with its button.</summary>
    public LayoutOutcome ChooseLayout(LayoutType layout)
    {
        if (layout == Layout && ActiveCustomId == null)
        {
            // The layout is already on screen: at most the named one stops applying
            if (ActivePresetName == null) return LayoutOutcome.Unchanged;
            ClearPreset();
            return LayoutOutcome.StateOnly();
        }

        // Towards the single view it remembers where it comes from; a layout chosen by hand
        // instead closes the matter: there is nothing left to return to
        if (layout == LayoutType.Fullscreen) RememberBeforeSingleView();
        else ForgetReturn();

        ActiveCustomId = null;
        Layout = layout;
        _config.Layout.Current = ToConfigName(layout);
        _save();
        ClearPreset();
        return LayoutOutcome.Redrawn();
    }

    /// <summary>A custom layout chosen with its button: as for the built-in ones, nothing to return to.</summary>
    public LayoutOutcome ChooseCustom(string id)
    {
        var custom = LayoutCatalog.FindCustom(_config, LayoutCatalog.CustomKey(id));
        if (custom == null)
        {
            Log.Warning("MainWindow", $"Custom layout {id} not found");
            return LayoutOutcome.Unchanged;
        }
        if (id == ActiveCustomId && ActivePresetName == null) return LayoutOutcome.Unchanged;

        ForgetReturn();
        ShowCustom(custom);
        _save();
        ClearPreset();
        return LayoutOutcome.Redrawn();
    }

    /// <summary>The "Camera" list: changes the main camera.</summary>
    public LayoutOutcome ChooseFocusCamera(int channel)
    {
        if (channel == _config.Layout.FocusCamera) return LayoutOutcome.Unchanged;

        _config.Layout.FocusCamera = channel;
        _save();
        ClearPreset();
        return HasMainCamera ? LayoutOutcome.Redrawn() : LayoutOutcome.StateOnly();
    }

    /// <summary>
    /// Double click on a tile: enlarges that camera; in the single view it goes back to the
    /// previous layout, built-in or custom.
    /// </summary>
    public LayoutOutcome ToggleSingleView(int channel)
    {
        if (IsSingleView) return ReturnFromSingleView();

        RememberBeforeSingleView();
        _config.Layout.FocusCamera = channel;
        // The layout to reopen at start-up stays the previous one (see RecoverAfterRestart)
        ActiveCustomId = null;
        Layout = LayoutType.Fullscreen;
        _save();
        ClearPreset();
        return LayoutOutcome.Redrawn();
    }

    /// <summary>Leaves the single view: the remembered layout, or the grid if there is none.</summary>
    private LayoutOutcome ReturnFromSingleView()
    {
        var custom = LayoutCatalog.FindCustom(_config, _config.Layout.ReturnLayout);
        var layout = ParseLayout(_config.Layout.ReturnLayout);
        if (layout == LayoutType.Fullscreen) layout = LayoutType.Grid;
        var focus = _config.Layout.ReturnFocusCamera;
        var presetName = _returnPresetName;
        ForgetReturn();

        // The previous camera may have been removed or hidden by the settings
        if (focus is int channel && _config.Cameras.Any(c => c.Channel == channel && c.Enabled))
            _config.Layout.FocusCamera = channel;
        if (custom != null)
        {
            ShowCustom(custom);
        }
        else
        {
            _config.Layout.Current = ToConfigName(layout);
            Layout = layout;
        }
        Log.Info("MainWindow", $"Leaving the single view: back to {LogName}");
        ReviewFocusCamera();
        _save();

        // The named layout is selected again only if it really is the one on screen
        var preset = LayoutPresets.Find(_config, presetName);
        ActivePresetName = preset != null && MatchesCurrentState(preset) ? preset.Name : null;
        return LayoutOutcome.Redrawn();
    }

    /// <summary>
    /// A named layout: <paramref name="name"/> null clears the selection. It applies
    /// positions and visibility of the saved channels, layout and main camera; the channels
    /// added after the save stay as they are.
    /// </summary>
    public LayoutOutcome SelectPreset(string? name)
    {
        if (string.Equals(name, ActivePresetName, StringComparison.Ordinal)) return LayoutOutcome.Unchanged;
        if (name == null)
        {
            ActivePresetName = null;
            return LayoutOutcome.StateOnly();
        }

        var preset = LayoutPresets.Find(_config, name);
        if (preset == null)
        {
            Log.Warning("Preset", $"Layout \"{name}\" not found in the configuration");
            return LayoutOutcome.StateOnly();
        }

        Log.Info("Preset", $"Applying \"{preset.Name}\": layout={preset.LayoutType}, " +
                          $"main=CH{preset.FocusCamera}, {preset.Positions.Count} positions, " +
                          $"{preset.HiddenChannels.Count} hidden channels");

        ActivePresetName = preset.Name;
        // A layout chosen by hand replaces everything: nothing to return to
        ForgetReturn();
        LayoutPresets.Apply(_config, preset);
        if (LayoutCatalog.FindCustom(_config, preset.LayoutType) is { } custom)
        {
            ShowCustom(custom);
        }
        else
        {
            ActiveCustomId = null;
            Layout = ParseLayout(preset.LayoutType);
            _config.Layout.Current = ToConfigName(Layout);
        }
        ReviewFocusCamera();
        _save();
        return LayoutOutcome.Redrawn(TextLookup.Format(LiveText.PresetApplied, preset.Name));
    }

    /// <summary>
    /// Drag of a tile onto another, or "Swap with…" from the tile menu. What
    /// changes is decided by <see cref="CameraArrangement"/>; in a grid it is enough to move the two
    /// tiles, in the layouts with a main camera (tiles of different sizes) it redraws.
    /// In a custom layout the slots are swapped, saved in the custom layout.
    /// </summary>
    public LayoutOutcome Exchange(int source, int target)
    {
        if (IsLocked)
        {
            Log.Debug("MainWindow", "Swap ignored: layout locked");
            return LayoutOutcome.Unchanged;
        }
        if (ActiveCustom is { } custom) return ExchangeInCustom(custom, source, target);

        var result = CameraArrangement.Exchange(_config, HasMainCamera, source, target);
        Log.Debug("MainWindow", $"Swap CH{source} -> CH{target}: {result.Change}");
        if (result.Change == ArrangementChange.None)
        {
            Log.Warning("MainWindow", $"Swap CH{source} -> CH{target} ignored: camera not found");
            return LayoutOutcome.Unchanged;
        }

        _save();
        ClearPreset();
        if (result.Change == ArrangementChange.FocusChanged)
            return LayoutOutcome.Redrawn(TextLookup.Format(LiveText.MainCameraChanged, result.FocusCamera));

        var message = TextLookup.Format(LiveText.CamerasSwapped, result.FirstName, result.SecondName);
        return HasMainCamera
            ? LayoutOutcome.Redrawn(message)
            : new LayoutOutcome(true, LayoutRedraw.SwapTiles, message, source, target);
    }

    /// <summary>
    /// Swap in a custom layout: the two channels swap places. With a camera that is not
    /// there ("Swap with…"), that one takes the place of the other. Slots of the same size: only
    /// the two tiles move; otherwise it redraws.
    /// </summary>
    private LayoutOutcome ExchangeInCustom(CustomLayout custom, int source, int target)
    {
        var slots = LayoutCatalog.CustomDefinition(custom).Cells;
        var from = slots.FindIndex(c => c.CameraChannel == source);
        var to = slots.FindIndex(c => c.CameraChannel == target);
        var first = _config.Cameras.FirstOrDefault(c => c.Channel == source);
        var second = _config.Cameras.FirstOrDefault(c => c.Channel == target);
        if (source == target || from < 0 || first == null || second == null)
        {
            Log.Warning("MainWindow", $"Swap CH{source} -> CH{target} ignored: camera not found in the layout");
            return LayoutOutcome.Unchanged;
        }

        // The shape has at least as many slots as the saved list: the list is extended up to the slots used
        while (custom.Channels.Count < slots.Count) custom.Channels.Add(null);
        custom.Channels[from] = target;
        if (to >= 0) custom.Channels[to] = source;
        _save();
        ClearPreset();

        var message = TextLookup.Format(LiveText.CamerasSwapped, first.Name, second.Name);
        bool sameSize = to >= 0 && slots[from].RowSpan == slots[to].RowSpan && slots[from].ColumnSpan == slots[to].ColumnSpan;
        return sameSize ? new LayoutOutcome(true, LayoutRedraw.SwapTiles, message, source, target) : LayoutOutcome.Redrawn(message);
    }

    /// <summary>The lock button.</summary>
    public LayoutOutcome SetLocked(bool locked)
    {
        if (locked == IsLocked) return LayoutOutcome.Unchanged;

        IsLocked = locked;
        _config.Layout.Locked = locked;
        _save();
        return LayoutOutcome.StateOnly(locked
            ? LiveText.LayoutLocked
            : LiveText.LayoutUnlocked);
    }

    // ------------------------------------------------------------------ named layouts: saving

    /// <summary>The name proposed when saving: that of the selected layout.</summary>
    public string SuggestedPresetName => ActivePresetName ?? string.Empty;

    /// <summary>
    /// Checks the name typed by the user. Null if it is empty (nothing to save). Replacing a
    /// layout other than the selected one has to be confirmed; the selected one is overwritten
    /// without asking (the name was already proposed: the intent is explicit).
    /// </summary>
    public PresetSavePlan? PlanPresetSave(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var name = input.Trim();
        var existing = LayoutPresets.Find(_config, name);
        bool isActive = existing != null && string.Equals(existing.Name, ActivePresetName, StringComparison.OrdinalIgnoreCase);
        return new PresetSavePlan(name, existing != null && !isActive ? existing.Name : null);
    }

    /// <summary>
    /// Saves the state on screen with that name (a layout with the same name is replaced) and
    /// selects it. With a custom layout on screen the named layout remembers that one.
    /// </summary>
    public LayoutOutcome SavePreset(string name)
    {
        var preset = LayoutPresets.Save(_config, name, CurrentCode);
        _save();
        ActivePresetName = preset.Name;
        Log.Info("Preset", $"Saved \"{preset.Name}\": layout={preset.LayoutType}, " +
                          $"main=CH{preset.FocusCamera}, {preset.Positions.Count} positions, " +
                          $"{preset.HiddenChannels.Count} hidden channels");
        return LayoutOutcome.StateOnly(TextLookup.Format(LiveText.PresetSaved, preset.Name));
    }

    // ------------------------------------------------------------------ internals

    private List<CameraConfig> EnabledCameras() =>
        _config.Cameras.Where(c => c.Enabled).OrderBy(c => c.Position).ToList();

    /// <summary>Brings a custom layout on screen and marks it as the one to reopen at start-up.</summary>
    private void ShowCustom(CustomLayout custom)
    {
        ActiveCustomId = custom.Id;
        Layout = LayoutType.Grid;
        _config.Layout.Current = LayoutCatalog.CustomKey(custom.Id);
    }

    /// <summary>
    /// Before switching to the single view: remembers the current layout, main camera and
    /// named layout. If already in the single view the previous memory stays.
    /// </summary>
    private void RememberBeforeSingleView()
    {
        if (IsSingleView) return;
        _config.Layout.ReturnLayout = CurrentCode;
        _config.Layout.ReturnFocusCamera = _config.Layout.FocusCamera;
        _returnPresetName = ActivePresetName;
    }

    private void ForgetReturn()
    {
        _config.Layout.ReturnLayout = null;
        _config.Layout.ReturnFocusCamera = null;
        _returnPresetName = null;
    }

    /// <summary>The layout on screen was modified and no longer matches the selected named one.</summary>
    private void ClearPreset()
    {
        if (ActivePresetName == null) return;
        Log.Info("Preset", $"Layout modified: deselecting \"{ActivePresetName}\"");
        ActivePresetName = null;
    }

    /// <summary>True if the state on screen is exactly that of the named layout.</summary>
    private bool MatchesCurrentState(LayoutPreset preset) =>
        (LayoutCatalog.FindCustom(_config, preset.LayoutType) is { } custom
            ? custom.Id == ActiveCustomId
            : ActiveCustomId == null && ParseLayout(preset.LayoutType) == Layout)
        && LayoutPresets.Matches(_config, preset);
}
