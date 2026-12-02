using System.Globalization;
using CamelotView.Localization;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>Le tre specie di disposizione.</summary>
public enum LayoutSpecies
{
    /// <summary>Calcolata dalle telecamere visibili: Griglia, Due file, Principale + altre, Singola.</summary>
    Automatic,

    /// <summary>Fotografia di posizioni, visibilità e telecamera principale (disposizione con nome).</summary>
    Photo,

    /// <summary>Una forma del catalogo con le telecamere scelte posto per posto.</summary>
    Custom,
}

/// <summary>Una disposizione come la vede l'utente: nella barra, nella galleria «Altre», nella pagina «Disposizioni».</summary>
/// <param name="Key">La chiave in configurazione (barra, disposizione a video): vedi <see cref="LayoutCatalog"/>.</param>
public sealed record LayoutEntry(string Key, string Name, LayoutSpecies Kind, LayoutPreview Preview)
{
    public string KindText => Kind switch
    {
        LayoutSpecies.Automatic => LayoutsText.KindAutomatic,
        LayoutSpecies.Photo => LayoutsText.KindPhoto,
        _ => LayoutsText.KindCustom,
    };

    /// <summary>
    /// L'identificativo del suo pulsante nella barra del dal vivo: le automatiche tengono i nomi dei
    /// pulsanti di sempre, le altre lo ricavano dalla chiave.
    /// </summary>
    public string ButtonId => LayoutCatalog.ButtonIdOf(Key);
}

/// <summary>
/// Tutte le disposizioni (automatiche, fotografie, personalizzate) sotto un solo nome, la barra del
/// dal vivo e le loro regole. Lavora sulla configurazione e basta: chi la usa salva e ridisegna.
///
/// Ogni disposizione ha una chiave, la stessa nella barra (<see cref="AppConfig.LayoutBar"/>) e
/// nella disposizione a video (<see cref="LayoutConfig.Current"/>): le automatiche il loro nome in
/// configurazione («grid», «wide», «focus», «fullscreen»), le personalizzate
/// <c>custom:</c> più l'identificativo, le fotografie <c>preset:</c> più il nome (le fotografie si
/// riconoscono dal nome, senza distinguere maiuscole e minuscole, come in <see cref="LayoutPresets"/>).
/// </summary>
public static class LayoutCatalog
{
    /// <summary>Quante disposizioni stanno al massimo nella barra del dal vivo.</summary>
    public const int MaxInBar = 6;

    public const string CustomPrefix = "custom:";
    public const string PhotoPrefix = "preset:";

    // Il nome si legge quando si mostra, nella lingua dell'interfaccia
    private static readonly (LayoutType Type, Func<string> Name, string ButtonId)[] Automatics =
    [
        (LayoutType.Grid, () => LayoutsText.AutomaticGrid, "LayoutGridButton"),
        (LayoutType.Wide, () => LayoutsText.AutomaticWide, "LayoutWideButton"),
        (LayoutType.Focus, () => LayoutsText.AutomaticFocus, "LayoutFocusButton"),
        (LayoutType.Fullscreen, () => LayoutsText.AutomaticFullscreen, "LayoutFullscreenButton"),
    ];

    // ------------------------------------------------------------------ chiavi

    public static string AutomaticKey(LayoutType type) => type.ToString().ToLowerInvariant();

    public static string CustomKey(string id) => CustomPrefix + id;

    public static string PhotoKey(string name) => PhotoPrefix + name;

    /// <summary>Il tipo di disposizione automatica salvato in configurazione ("5x2" e "3x3" sono i nomi storici); la griglia per tutto il resto.</summary>
    public static LayoutType ParseAutomatic(string? value) => value?.ToLowerInvariant() switch
    {
        "5x2" or "wide" => LayoutType.Wide,
        "focus" => LayoutType.Focus,
        "fullscreen" => LayoutType.Fullscreen,
        _ => LayoutType.Grid
    };

    /// <summary>La disposizione automatica di quella chiave, o null se la chiave è di un'altra specie.</summary>
    public static LayoutType? AutomaticOf(string? key) =>
        Automatics.Select(a => (LayoutType?)a.Type).FirstOrDefault(t => string.Equals(AutomaticKey(t!.Value), key, StringComparison.Ordinal));

    /// <summary>La personalizzata di quella chiave (<c>custom:…</c>), o null.</summary>
    public static CustomLayout? FindCustom(AppConfig config, string? key) =>
        key != null && key.StartsWith(CustomPrefix, StringComparison.Ordinal)
            ? config.CustomLayouts.FirstOrDefault(l => string.Equals(l.Id, key[CustomPrefix.Length..], StringComparison.Ordinal))
            : null;

    /// <summary>La fotografia di quella chiave (<c>preset:…</c>), o null.</summary>
    public static LayoutPreset? FindPhoto(AppConfig config, string? key) =>
        key != null && key.StartsWith(PhotoPrefix, StringComparison.Ordinal) ? LayoutPresets.Find(config, key[PhotoPrefix.Length..]) : null;

    /// <summary>L'identificativo del pulsante nella barra (vedi <see cref="LayoutEntry.ButtonId"/>).</summary>
    public static string ButtonIdOf(string key) =>
        Automatics.Where(a => AutomaticKey(a.Type) == key).Select(a => a.ButtonId).FirstOrDefault() ?? "LayoutButton:" + key;

    // ------------------------------------------------------------------ elenco

    /// <summary>
    /// Tutte le disposizioni nell'ordine di catalogo: le automatiche, le personalizzate nell'ordine
    /// in cui sono state create, le fotografie per nome.
    /// </summary>
    public static List<LayoutEntry> All(AppConfig config)
    {
        var entries = Automatics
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

    /// <summary>La disposizione di quella chiave, o null se non c'è (più).</summary>
    public static LayoutEntry? Find(AppConfig config, string? key) =>
        All(config).FirstOrDefault(e => SameKey(e.Key, key));

    /// <summary>Due chiavi della stessa disposizione: le fotografie si riconoscono dal nome senza distinguere maiuscole e minuscole.</summary>
    public static bool SameKey(string? a, string? b) =>
        a != null && b != null && (a.StartsWith(PhotoPrefix, StringComparison.Ordinal)
            ? string.Equals(a, b, StringComparison.OrdinalIgnoreCase)
            : string.Equals(a, b, StringComparison.Ordinal));

    /// <summary>
    /// Vero se il nome è già di una disposizione diversa da quella con la chiave
    /// <paramref name="exceptKey"/> (maiuscole e minuscole non contano).
    /// </summary>
    public static bool IsNameTaken(AppConfig config, string name, string? exceptKey) =>
        All(config).Any(e => !SameKey(e.Key, exceptKey) && string.Equals(e.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Il nome dato se è libero, altrimenti lo stesso con un numero: «Nome 2», «Nome 3»…</summary>
    public static string UniqueName(AppConfig config, string name)
    {
        if (!IsNameTaken(config, name, null)) return name;
        for (int i = 2; ; i++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{name} {i}");
            if (!IsNameTaken(config, candidate, null)) return candidate;
        }
    }

    /// <summary>Un identificativo nuovo per una personalizzata: corto e mai usato in questa configurazione.</summary>
    public static string NewCustomId(AppConfig config)
    {
        while (true)
        {
            var id = Guid.NewGuid().ToString("N")[..8];
            if (config.CustomLayouts.All(l => !string.Equals(l.Id, id, StringComparison.Ordinal))) return id;
        }
    }

    /// <summary>Toglie una personalizzata o una fotografia (anche dalla barra). Le automatiche non si tolgono: ritorna falso.</summary>
    public static bool Remove(AppConfig config, string key)
    {
        if (FindCustom(config, key) is { } custom) config.CustomLayouts.Remove(custom);
        else if (FindPhoto(config, key) is { } photo) config.LayoutPresets.Remove(photo);
        else return false;

        if (config.LayoutBar != null) config.LayoutBar = config.LayoutBar.Where(k => !SameKey(k, key)).ToList();
        return true;
    }

    // ------------------------------------------------------------------ barra del dal vivo

    /// <summary>
    /// Le chiavi della barra, nell'ordine: quelle scelte dall'utente che esistono ancora (al più
    /// <see cref="MaxInBar"/>), oppure le quattro automatiche se non ha mai scelto.
    /// </summary>
    public static List<string> BarKeys(AppConfig config)
    {
        if (config.LayoutBar == null) return Automatics.Select(a => AutomaticKey(a.Type)).ToList();
        var all = All(config);
        var keys = new List<string>();
        foreach (var key in config.LayoutBar)
        {
            var entry = all.FirstOrDefault(e => SameKey(e.Key, key));
            if (entry != null && !keys.Any(k => SameKey(k, entry.Key))) keys.Add(entry.Key);
        }
        return keys.Take(MaxInBar).ToList();
    }

    /// <summary>Le disposizioni della barra, nell'ordine.</summary>
    public static List<LayoutEntry> BarEntries(AppConfig config)
    {
        var all = All(config);
        return BarKeys(config).Select(k => all.First(e => e.Key == k)).ToList();
    }

    /// <summary>Le disposizioni che non stanno nella barra, in ordine di catalogo.</summary>
    public static List<LayoutEntry> OtherEntries(AppConfig config)
    {
        var bar = BarKeys(config);
        return All(config).Where(e => !bar.Contains(e.Key)).ToList();
    }

    /// <summary>
    /// Mette una disposizione nella barra (in fondo) o la toglie. Ritorna falso se non cambia niente:
    /// la disposizione non c'è, o la barra è già piena.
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

    /// <summary>Sposta una disposizione della barra di un posto avanti (-1) o indietro (+1). Falso se non si può.</summary>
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

    // ------------------------------------------------------------------ geometria

    /// <summary>La forma di una personalizzata; una forma sconosciuta (file ritoccato a mano) vale 2×2.</summary>
    public static LayoutShape ShapeOf(CustomLayout layout) => LayoutShapes.Find(layout.Shape) ?? LayoutShapes.Find("2x2")!;

    /// <summary>
    /// La disposizione a video di una personalizzata: la sua forma con le sue telecamere. Una
    /// telecamera ripetuta resta solo nel primo posto: un canale ha un solo riquadro.
    /// </summary>
    public static LayoutDefinition CustomDefinition(CustomLayout layout)
    {
        var seen = new HashSet<int>();
        var channels = layout.Channels.Select(c => c is int channel && seen.Add(channel) ? c : null).ToList();
        var definition = LayoutDefinition.FromShape(ShapeOf(layout), channels);
        definition.Name = layout.Name;
        return definition;
    }

    /// <summary>Una disposizione automatica calcolata sulle telecamere date (contano le visibili).</summary>
    public static LayoutDefinition AutomaticDefinition(List<CameraConfig> cameras, LayoutType type, int focusCamera) => type switch
    {
        LayoutType.Wide => LayoutDefinition.CreateWide(cameras),
        LayoutType.Focus => LayoutDefinition.CreateFocus(focusCamera, cameras),
        LayoutType.Fullscreen => LayoutDefinition.CreateFullscreen(focusCamera, cameras),
        _ => LayoutDefinition.CreateGrid(cameras)
    };

    /// <summary>La disposizione calcolata di quella chiave, con le telecamere di adesso; null se non c'è.</summary>
    public static LayoutDefinition? DefinitionOf(AppConfig config, string key)
    {
        if (AutomaticOf(key) is LayoutType type) return AutomaticDefinition(config.Cameras, type, config.Layout.FocusCamera);
        if (FindCustom(config, key) is { } custom) return CustomDefinition(custom);
        return FindPhoto(config, key) is { } photo ? PhotoDefinition(config, photo) : null;
    }

    /// <summary>
    /// La forma del catalogo più vicina a una disposizione calcolata: una sola cella, una grande con
    /// le piccole attorno, oppure la griglia uniforme più piccola che contiene tutte le telecamere
    /// (fra quelle larghe se la disposizione ha più colonne che righe).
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

    /// <summary>La miniatura di una fotografia: la sua disposizione con le posizioni e la visibilità che fotografa.</summary>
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
