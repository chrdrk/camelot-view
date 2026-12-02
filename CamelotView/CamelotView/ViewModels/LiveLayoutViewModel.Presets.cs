using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.ViewModels;

/// <summary>The named layouts of the live view: saving the state on screen, and whether it still matches.</summary>
public sealed partial class LiveLayoutViewModel
{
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

    // ------------------------------------------------------------------ named layouts: selection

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
