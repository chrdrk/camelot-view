using System.Globalization;
using CamelotView.Localization;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>The three kinds of layout.</summary>
public enum LayoutSpecies
{
    /// <summary>Computed from the visible cameras: Grid, Two rows, Main + others, Single.</summary>
    Automatic,

    /// <summary>Photo of positions, visibility and main camera (named layout).</summary>
    Photo,

    /// <summary>A shape of the catalog with the cameras chosen slot by slot.</summary>
    Custom,
}

/// <summary>A layout as the user sees it: in the bar, in the "More" gallery, in the "Layouts" page.</summary>
/// <param name="Key">The key in the configuration (bar, layout on screen): see <see cref="LayoutCatalog"/>.</param>
public sealed record LayoutEntry(string Key, string Name, LayoutSpecies Kind, LayoutPreview Preview)
{
    public string KindText => Kind switch
    {
        LayoutSpecies.Automatic => LayoutsText.KindAutomatic,
        LayoutSpecies.Photo => LayoutsText.KindPhoto,
        _ => LayoutsText.KindCustom,
    };

    /// <summary>
    /// The identifier of its button in the live view bar: the built-in layouts keep the names of
    /// the long-standing buttons, the others derive it from the key.
    /// </summary>
    public string ButtonId => LayoutCatalog.ButtonIdOf(Key);
}

/// <summary>
/// All the layouts (built-in, named, custom) under a single name, the live view
/// bar and their rules. It works on the configuration and nothing else: the caller saves and redraws.
///
/// Every layout has a key, the same in the bar (<see cref="AppConfig.LayoutBar"/>) and
/// in the layout on screen (<see cref="LayoutConfig.Current"/>): the built-in ones their name in the
/// configuration ("grid", "wide", "focus", "fullscreen"), the custom ones
/// <c>custom:</c> plus the identifier, the named ones <c>preset:</c> plus the name (named layouts are
/// recognized by name, case-insensitively, as in <see cref="LayoutPresets"/>).
///
/// Every layout can be deleted except the last one: the live view always has a layout. A deleted
/// built-in one is remembered in <see cref="AppConfig.RemovedLayouts"/> and comes back with
/// <see cref="RestoreAutomatics"/>; a list that would leave no layout at all (file edited by hand)
/// is not believed. When the layout on screen is not there any more, the live view shows
/// <see cref="FallbackKey"/>.
/// </summary>
public static class LayoutCatalog
{
    /// <summary>How many layouts fit at most in the live view bar.</summary>
    public const int MaxInBar = 6;

    public const string CustomPrefix = "custom:";
    public const string PhotoPrefix = "preset:";

    // The name is read when it is shown, in the interface language
    private static readonly (LayoutType Type, Func<string> Name, string ButtonId)[] Automatics =
    [
        (LayoutType.Grid, () => LayoutsText.AutomaticGrid, "LayoutGridButton"),
        (LayoutType.Wide, () => LayoutsText.AutomaticWide, "LayoutWideButton"),
        (LayoutType.Focus, () => LayoutsText.AutomaticFocus, "LayoutFocusButton"),
        (LayoutType.Fullscreen, () => LayoutsText.AutomaticFullscreen, "LayoutFullscreenButton"),
    ];

    // ------------------------------------------------------------------ keys

    public static string AutomaticKey(LayoutType type) => type.ToString().ToLowerInvariant();

    public static string CustomKey(string id) => CustomPrefix + id;

    public static string PhotoKey(string name) => PhotoPrefix + name;

    /// <summary>The built-in layout type saved in the configuration ("5x2" and "3x3" are the historical names); the grid for everything else.</summary>
    public static LayoutType ParseAutomatic(string? value) => value?.ToLowerInvariant() switch
    {
        "5x2" or "wide" => LayoutType.Wide,
        "focus" => LayoutType.Focus,
        "fullscreen" => LayoutType.Fullscreen,
        _ => LayoutType.Grid
    };

    /// <summary>
    /// The key as the catalog writes it: the historical names of the built-in layouts ("3x3", "5x2") and
    /// their names in any case become the current key; the other keys stay as they are.
    /// </summary>
    public static string? CanonicalKey(string? key) => key?.ToLowerInvariant() switch
    {
        "3x3" => AutomaticKey(LayoutType.Grid),
        "5x2" => AutomaticKey(LayoutType.Wide),
        var lower when AutomaticOf(lower) != null => lower,
        _ => key,
    };

    /// <summary>The built-in layout of that key, or null if the key is of another kind.</summary>
    public static LayoutType? AutomaticOf(string? key) =>
        Automatics.Select(a => (LayoutType?)a.Type).FirstOrDefault(t => string.Equals(AutomaticKey(t!.Value), key, StringComparison.Ordinal));

    /// <summary>The custom layout of that key (<c>custom:…</c>), or null.</summary>
    public static CustomLayout? FindCustom(AppConfig config, string? key) =>
        key != null && key.StartsWith(CustomPrefix, StringComparison.Ordinal)
            ? config.CustomLayouts.FirstOrDefault(l => string.Equals(l.Id, key[CustomPrefix.Length..], StringComparison.Ordinal))
            : null;

    /// <summary>The named layout of that key (<c>preset:…</c>), or null.</summary>
    public static LayoutPreset? FindPhoto(AppConfig config, string? key) =>
        key != null && key.StartsWith(PhotoPrefix, StringComparison.Ordinal) ? LayoutPresets.Find(config, key[PhotoPrefix.Length..]) : null;

    /// <summary>The identifier of the button in the bar (see <see cref="LayoutEntry.ButtonId"/>).</summary>
    public static string ButtonIdOf(string key) =>
        Automatics.Where(a => AutomaticKey(a.Type) == key).Select(a => a.ButtonId).FirstOrDefault() ?? "LayoutButton:" + key;

    // ------------------------------------------------------------------ list

    /// <summary>
    /// All the layouts in catalog order: the built-in ones, the custom ones in the order
    /// in which they were created, the named ones by name.
    /// </summary>
    public static List<LayoutEntry> All(AppConfig config)
    {
        var removed = RemovedAutomatics(config);
        var entries = Automatics
            .Where(a => !removed.Contains(AutomaticKey(a.Type)))
            .Select(a => new LayoutEntry(AutomaticKey(a.Type), a.Name(), LayoutSpecies.Automatic,
                LayoutPreview.FromDefinition(AutomaticDefinition(config.Cameras, a.Type, config.Layout.FocusCamera))))
            .ToList();
        entries.AddRange(config.CustomLayouts.Select(l =>
            new LayoutEntry(CustomKey(l.Id), l.Name, LayoutSpecies.Custom, LayoutPreview.FromDefinition(CustomDefinition(l)))));
        entries.AddRange(config.LayoutPresets
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(p => new LayoutEntry(PhotoKey(p.Name), p.Name, LayoutSpecies.Photo, PhotoPreview(config, p))));
        return entries;
    }

    /// <summary>The layout of that key, or null if it is not there (any more).</summary>
    public static LayoutEntry? Find(AppConfig config, string? key) =>
        All(config).FirstOrDefault(e => SameKey(e.Key, key));

    /// <summary>Two keys of the same layout: named layouts are recognized by name, case-insensitively.</summary>
    public static bool SameKey(string? a, string? b) =>
        a != null && b != null && (a.StartsWith(PhotoPrefix, StringComparison.Ordinal)
            ? string.Equals(a, b, StringComparison.OrdinalIgnoreCase)
            : string.Equals(a, b, StringComparison.Ordinal));

    /// <summary>
    /// True if the name already belongs to a layout other than the one with the key
    /// <paramref name="exceptKey"/> (case does not matter). The names of the deleted built-in layouts
    /// stay taken: restoring them never makes two layouts with the same name.
    /// </summary>
    public static bool IsNameTaken(AppConfig config, string name, string? exceptKey) =>
        All(config).Any(e => !SameKey(e.Key, exceptKey) && string.Equals(e.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
        || Automatics.Any(a => string.Equals(a.Name(), name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The given name if it is free, otherwise the same with a number: "Name 2", "Name 3"…</summary>
    public static string UniqueName(AppConfig config, string name)
    {
        if (!IsNameTaken(config, name, null)) return name;
        for (int i = 2; ; i++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{name} {i}");
            if (!IsNameTaken(config, candidate, null)) return candidate;
        }
    }

    /// <summary>A new identifier for a custom layout: short and never used in this configuration.</summary>
    public static string NewCustomId(AppConfig config)
    {
        while (true)
        {
            var id = Guid.NewGuid().ToString("N")[..8];
            if (config.CustomLayouts.All(l => !string.Equals(l.Id, id, StringComparison.Ordinal))) return id;
        }
    }

    /// <summary>
    /// Deletes a layout of any kind, also from the bar: a built-in one goes into the list of the
    /// deleted ones. False if the layout is not there or it is the last one.
    /// </summary>
    public static bool Remove(AppConfig config, string key)
    {
        var all = All(config);
        if (all.Count <= 1 || !all.Any(e => SameKey(e.Key, key))) return false;

        if (AutomaticOf(key) is LayoutType type) config.RemovedLayouts = [.. RemovedAutomatics(config), AutomaticKey(type)];
        else if (FindCustom(config, key) is { } custom) config.CustomLayouts.Remove(custom);
        else if (FindPhoto(config, key) is { } photo) config.LayoutPresets.Remove(photo);

        if (config.LayoutBar != null) config.LayoutBar = config.LayoutBar.Where(k => !SameKey(k, key)).ToList();
        return true;
    }

    /// <summary>True if at least one built-in layout is deleted.</summary>
    public static bool HasRemovedAutomatics(AppConfig config) => RemovedAutomatics(config).Count > 0;

    /// <summary>
    /// Brings back all the deleted built-in layouts. They go back in the bar as any layout that is
    /// not in <see cref="AppConfig.LayoutBar"/>: with the bar never chosen they are in it, otherwise
    /// they are under "More". Returns how many came back.
    /// </summary>
    public static int RestoreAutomatics(AppConfig config)
    {
        int count = RemovedAutomatics(config).Count;
        config.RemovedLayouts = null;
        return count;
    }

    /// <summary>
    /// The deleted built-in layouts, in catalog order: the keys of <see cref="AppConfig.RemovedLayouts"/>
    /// that name one, none if they would leave no layout at all (a file edited by hand).
    /// </summary>
    private static List<string> RemovedAutomatics(AppConfig config)
    {
        var listed = config.RemovedLayouts ?? [];
        var removed = Automatics.Select(a => AutomaticKey(a.Type)).Where(k => listed.Contains(k, StringComparer.Ordinal)).ToList();
        bool nothingElse = config.CustomLayouts.Count == 0 && config.LayoutPresets.Count == 0;
        return nothingElse && removed.Count == Automatics.Length ? [] : removed;
    }

    /// <summary>
    /// The layout the live view shows when the one on screen is not there any more: the first of
    /// the bar, or failing that the first of the catalog. <paramref name="except"/> is skipped if there
    /// is another one (the single view, on leaving it).
    /// </summary>
    public static string FallbackKey(AppConfig config, string? except = null)
    {
        var all = All(config).Select(e => e.Key).ToList();
        return BarKeys(config).Concat(all).FirstOrDefault(k => !SameKey(k, except)) ?? all[0];
    }

    // ------------------------------------------------------------------ live view bar

    /// <summary>
    /// The keys of the bar, in order: those chosen by the user that still exist (at most
    /// <see cref="MaxInBar"/>), or the built-in ones not deleted if the user never chose.
    /// </summary>
    public static List<string> BarKeys(AppConfig config)
    {
        var all = All(config);
        if (config.LayoutBar == null) return all.Where(e => e.Kind == LayoutSpecies.Automatic).Select(e => e.Key).ToList();
        var keys = new List<string>();
        foreach (var key in config.LayoutBar)
        {
            var entry = all.FirstOrDefault(e => SameKey(e.Key, key));
            if (entry != null && !keys.Any(k => SameKey(k, entry.Key))) keys.Add(entry.Key);
        }
        return keys.Take(MaxInBar).ToList();
    }

    /// <summary>The layouts of the bar, in order.</summary>
    public static List<LayoutEntry> BarEntries(AppConfig config)
    {
        var all = All(config);
        return BarKeys(config).Select(k => all.First(e => e.Key == k)).ToList();
    }

    /// <summary>The layouts that are not in the bar, in catalog order.</summary>
    public static List<LayoutEntry> OtherEntries(AppConfig config)
    {
        var bar = BarKeys(config);
        return All(config).Where(e => !bar.Contains(e.Key)).ToList();
    }

    /// <summary>
    /// Puts a layout in the bar (at the end) or removes it. Returns false if nothing changes:
    /// the layout is not there, or the bar is already full.
    /// </summary>
    public static bool SetInBar(AppConfig config, string key, bool inBar)
    {
        var entry = Find(config, key);
        if (entry == null) return false;
        var keys = BarKeys(config);
        bool present = keys.Contains(entry.Key);
        if (present == inBar || (inBar && keys.Count >= MaxInBar)) return false;

        if (inBar) keys.Add(entry.Key);
        else keys.Remove(entry.Key);
        config.LayoutBar = keys;
        return true;
    }

    /// <summary>Moves a layout of the bar one place forward (-1) or back (+1). False if it cannot.</summary>
    public static bool Move(AppConfig config, string key, int delta)
    {
        var keys = BarKeys(config);
        int from = keys.FindIndex(k => SameKey(k, key));
        int to = from + delta;
        if (from < 0 || to < 0 || to >= keys.Count) return false;

        (keys[from], keys[to]) = (keys[to], keys[from]);
        config.LayoutBar = keys;
        return true;
    }

    // ------------------------------------------------------------------ geometry

    /// <summary>The shape of a custom layout; an unknown shape (file edited by hand) counts as 2×2.</summary>
    public static LayoutShape ShapeOf(CustomLayout layout) => LayoutShapes.Find(layout.Shape) ?? LayoutShapes.Find("2x2")!;

    /// <summary>
    /// The on-screen layout of a custom layout: its shape with its cameras. A
    /// repeated camera stays only in the first slot: a channel has a single tile.
    /// </summary>
    public static LayoutDefinition CustomDefinition(CustomLayout layout)
    {
        var seen = new HashSet<int>();
        var channels = layout.Channels.Select(c => c is int channel && seen.Add(channel) ? c : null).ToList();
        var definition = LayoutDefinition.FromShape(ShapeOf(layout), channels);
        definition.Name = layout.Name;
        return definition;
    }

    /// <summary>A built-in layout computed on the given cameras (the visible ones count).</summary>
    public static LayoutDefinition AutomaticDefinition(List<CameraConfig> cameras, LayoutType type, int focusCamera) => type switch
    {
        LayoutType.Wide => LayoutDefinition.CreateWide(cameras),
        LayoutType.Focus => LayoutDefinition.CreateFocus(focusCamera, cameras),
        LayoutType.Fullscreen => LayoutDefinition.CreateFullscreen(focusCamera, cameras),
        _ => LayoutDefinition.CreateGrid(cameras)
    };

    /// <summary>The computed layout of that key, with the current cameras; null if it is not there.</summary>
    public static LayoutDefinition? DefinitionOf(AppConfig config, string key)
    {
        if (AutomaticOf(key) is LayoutType type) return AutomaticDefinition(config.Cameras, type, config.Layout.FocusCamera);
        if (FindCustom(config, key) is { } custom) return CustomDefinition(custom);
        return FindPhoto(config, key) is { } photo ? PhotoDefinition(config, photo) : null;
    }

    /// <summary>
    /// The catalog shape closest to a computed layout: a single cell, a large one with
    /// the small ones around it, or the smallest uniform grid that holds all the cameras
    /// (among the wide ones if the layout has more columns than rows).
    /// </summary>
    public static LayoutShape ShapeLike(LayoutDefinition layout)
    {
        if (layout.Cells.Count <= 1) return LayoutShapes.Find("1x1")!;
        if (layout.Cells.Any(c => c.RowSpan * c.ColumnSpan > 1)) return LayoutShapes.Find("1+5")!;

        int cameras = Math.Max(1, layout.Cells.Count(c => c.CameraChannel != null));
        bool wide = layout.Type == LayoutType.Wide || (layout.Columns > layout.Rows && layout.Rows > 1);
        string[] candidates = wide ? ["3x4", "4x4"] : ["2x2", "3x3", "4x4"];
        var shapes = candidates.Select(id => LayoutShapes.Find(id)!).ToList();
        return shapes.FirstOrDefault(s => s.Slots.Count >= cameras) ?? shapes[^1];
    }

    /// <summary>The thumbnail of a named layout: its layout with the positions and visibility it captures.</summary>
    private static LayoutPreview PhotoPreview(AppConfig config, LayoutPreset photo) => LayoutPreview.FromDefinition(PhotoDefinition(config, photo));

    private static LayoutDefinition PhotoDefinition(AppConfig config, LayoutPreset photo)
    {
        if (FindCustom(config, photo.LayoutType) is { } custom) return CustomDefinition(custom);

        var cameras = config.Cameras.Select(c => new CameraConfig
        {
            Channel = c.Channel,
            Position = photo.Positions.TryGetValue(c.Channel, out var position) ? position : c.Position,
            Enabled = photo.Positions.ContainsKey(c.Channel) ? !photo.HiddenChannels.Contains(c.Channel) : c.Enabled,
        }).ToList();
        return AutomaticDefinition(cameras, ParseAutomatic(photo.LayoutType), photo.FocusCamera);
    }
}
