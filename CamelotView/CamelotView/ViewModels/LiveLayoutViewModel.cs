using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>Che cosa deve rifare la finestra con i riquadri dopo un'operazione sulla disposizione.</summary>
public enum LayoutRedraw
{
    /// <summary>Niente: i riquadri restano come sono.</summary>
    None,

    /// <summary>Riportare a video <see cref="LiveLayoutViewModel.Layout"/> (i riquadri che restano tengono il flusso).</summary>
    Layout,

    /// <summary>Scambiare di posto soltanto i due riquadri indicati, senza toccare i flussi.</summary>
    SwapTiles,
}

/// <summary>
/// L'esito di un'operazione sulla disposizione.
/// </summary>
/// <param name="Changed">Falso se la richiesta non ha cambiato niente (per esempio un controllo allineato dal codice).</param>
/// <param name="Redraw">Che cosa rifare con i riquadri.</param>
/// <param name="Message">La scritta per la barra di stato, se c'è.</param>
/// <param name="First">Con <see cref="LayoutRedraw.SwapTiles"/>: il primo canale da scambiare.</param>
/// <param name="Second">Con <see cref="LayoutRedraw.SwapTiles"/>: il secondo.</param>
public sealed record LayoutOutcome(bool Changed, LayoutRedraw Redraw = LayoutRedraw.None, string? Message = null, int First = 0, int Second = 0)
{
    /// <summary>Niente da fare.</summary>
    public static LayoutOutcome Unchanged { get; } = new(false);

    /// <summary>È cambiato lo stato (da allineare nei controlli), i riquadri restano.</summary>
    public static LayoutOutcome StateOnly(string? message = null) => new(true, LayoutRedraw.None, message);

    /// <summary>La disposizione va riportata a video.</summary>
    public static LayoutOutcome Redrawn(string? message = null) => new(true, LayoutRedraw.Layout, message);
}

/// <summary>Una voce dell'elenco «Telecamera» (la telecamera principale).</summary>
public sealed record FocusCameraChoice(int Channel, string Label);

/// <summary>Prima di salvare una disposizione con nome: il nome e, se ne sostituisce un'altra, quale (va chiesto).</summary>
public sealed record PresetSavePlan(string Name, string? Overwrites);

/// <summary>
/// Lo stato della disposizione del dal vivo e le decisioni su come cambia: disposizione
/// automatica o personalizzata, telecamera principale, vista singola e ritorno, blocco,
/// disposizioni con nome. La finestra porta qui ogni richiesta con il metodo di chi la fa
/// (pulsante, doppio clic sul riquadro, disposizione con nome, trascinamento), allinea i controlli
/// a questo stato e ridisegna i riquadri secondo il <see cref="LayoutOutcome"/>.
///
/// Le richieste hanno effetti diversi secondo chi le fa, e qui sono scritti per esteso:
/// <list type="bullet">
/// <item>pulsante (<see cref="ChooseEntry"/>, che porta a <see cref="ChooseLayout"/>,
/// <see cref="ChooseCustom"/> o <see cref="SelectPreset"/>): verso la vista singola ricorda da dove
/// si viene, verso le altre dimentica; salva la disposizione come quella da riaprire al prossimo
/// avvio; deseleziona la disposizione con nome;</item>
/// <item>doppio clic (<see cref="ToggleSingleView"/>): ricorda, cambia la telecamera principale,
/// e non tocca la disposizione da riaprire: chiuso il programma in vista singola, al riavvio
/// c'è la disposizione di prima (<see cref="RecoverAfterRestart"/>);</item>
/// <item>disposizione con nome (<see cref="SelectPreset"/>): dimentica il ritorno e resta selezionata;</item>
/// <item>ritorno dalla vista singola: riseleziona la disposizione con nome che c'era, se a video
/// c'è ancora quella.</item>
/// </list>
/// Una richiesta che non cambia niente (il controllo che la finestra ha appena allineato fa
/// scattare il suo evento) ritorna <see cref="LayoutOutcome.Unchanged"/>: così non servono
/// interruttori contro il rientro.
///
/// Lavora sulla configurazione come <see cref="LayoutPresets"/> e <see cref="CameraArrangement"/>;
/// la salva con la funzione ricevuta. Si crea e si usa dal thread dell'interfaccia.
/// </summary>
public sealed partial class LiveLayoutViewModel : ObservableObject
{
    private readonly AppConfig _config;
    private readonly Action _save;

    /// <summary>Disposizione con nome selezionata prima della vista singola (solo in memoria).</summary>
    private string? _returnPresetName;

    /// <param name="config">La configurazione: stato iniziale e luogo delle modifiche.</param>
    /// <param name="save">Scrive la configurazione su disco.</param>
    public LiveLayoutViewModel(AppConfig config, Action save)
    {
        _config = config;
        _save = save;
        RecoverAfterRestart();
        Layout = ParseLayout(config.Layout.Current);
        ActiveCustomId = LayoutCatalog.FindCustom(config, config.Layout.Current)?.Id;
        IsLocked = config.Layout.Locked;
    }

    // ------------------------------------------------------------------ stato

    /// <summary>
    /// La disposizione automatica a video. Con una personalizzata a video (<see cref="ActiveCustomId"/>)
    /// non conta e vale la griglia.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMainCamera))]
    public partial LayoutType Layout { get; private set; }

    /// <summary>La personalizzata a video, null se a video c'è un'automatica.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMainCamera))]
    public partial string? ActiveCustomId { get; private set; }

    private CustomLayout? ActiveCustom => LayoutCatalog.FindCustom(_config, CustomKeyOrNull);

    private string? CustomKeyOrNull => ActiveCustomId == null ? null : LayoutCatalog.CustomKey(ActiveCustomId);

    /// <summary>
    /// La disposizione a video nella forma salvata in configurazione: la chiave della personalizzata
    /// o il nome dell'automatica.
    /// </summary>
    public string CurrentCode => CustomKeyOrNull ?? ToConfigName(Layout);

    /// <summary>
    /// La chiave della disposizione da mostrare scelta nella barra: la disposizione con nome
    /// selezionata, altrimenti quella a video.
    /// </summary>
    public string ActiveKey => ActivePresetName is string preset ? LayoutCatalog.PhotoKey(preset) : CurrentCode;

    /// <summary>Le disposizioni nei pulsanti della barra, nell'ordine.</summary>
    public IReadOnlyList<LayoutEntry> BarEntries => LayoutCatalog.BarEntries(_config);

    /// <summary>Le disposizioni della galleria «Altre»: quelle che non stanno nella barra.</summary>
    public IReadOnlyList<LayoutEntry> OtherEntries => LayoutCatalog.OtherEntries(_config);

    /// <summary>Vero nella vista singola automatica (pulsante «Singola» o doppio clic).</summary>
    public bool IsSingleView => ActiveCustomId == null && Layout == LayoutType.Fullscreen;

    /// <summary>Come si chiama la disposizione nel registro: il tipo automatico, o «Personalizzata».</summary>
    public string LogName => ActiveCustomId == null ? Layout.ToString() : "Personalizzata";

    /// <summary>Disposizione bloccata: niente trascinamento né scambi.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LockButtonText))]
    public partial bool IsLocked { get; private set; }

    /// <summary>La disposizione con nome selezionata, null se nessuna.</summary>
    [ObservableProperty]
    public partial string? ActivePresetName { get; private set; }

    /// <summary>
    /// Disposizioni automatiche con una telecamera principale: si vede l'elenco «Telecamera». Le
    /// personalizzate hanno le telecamere scelte posto per posto e non ne hanno una principale.
    /// </summary>
    public bool HasMainCamera => ActiveCustomId == null && Layout is LayoutType.Focus or LayoutType.Fullscreen;

    /// <summary>Il pulsante del blocco mostra l'azione disponibile.</summary>
    public string LockButtonText => IsLocked ? LiveText.UnlockButton : LiveText.LockButton;

    public int FocusCamera => _config.Layout.FocusCamera;

    /// <summary>Vero se uscendo dalla vista singola c'è una disposizione ricordata a cui tornare.</summary>
    public bool HasReturnLayout => _config.Layout.ReturnLayout != null;

    /// <summary>Le telecamere visibili, nell'ordine della disposizione: le voci dell'elenco «Telecamera».</summary>
    public IReadOnlyList<FocusCameraChoice> FocusChoices => EnabledCameras()
        .Select(c => new FocusCameraChoice(c.Channel, $"CH{c.Channel}: {c.Name}"))
        .ToList();

    /// <summary>
    /// Le telecamere con cui un riquadro si può scambiare («Scambia con…»): le visibili; in una
    /// personalizzata tutte, perché lì conta la scelta fatta posto per posto.
    /// </summary>
    public List<CameraConfig> SwapCandidates => ActiveCustomId == null ? EnabledCameras() : _config.Cameras.ToList();

    // ------------------------------------------------------------------ codifica in configurazione

    /// <summary>Il tipo di disposizione salvato in configurazione ("5x2" e "3x3" sono i nomi storici).</summary>
    public static LayoutType ParseLayout(string? value) => LayoutCatalog.ParseAutomatic(value);

    /// <summary>Il tipo di disposizione nella forma salvata in configurazione.</summary>
    public static string ToConfigName(LayoutType layout) => LayoutCatalog.AutomaticKey(layout);

    /// <summary>
    /// La disposizione a video calcolata: righe, colonne e la telecamera di ogni cella. Le automatiche
    /// sulle telecamere visibili, le personalizzate sui loro posti.
    /// </summary>
    public LayoutDefinition BuildDefinition() => ActiveCustom is { } custom
        ? LayoutCatalog.CustomDefinition(custom)
        : LayoutCatalog.AutomaticDefinition(_config.Cameras, Layout, _config.Layout.FocusCamera);

    // ------------------------------------------------------------------ avvio e impostazioni

    /// <summary>
    /// Programma chiuso mentre una telecamera era ingrandita con il doppio clic: quella vista non è
    /// la disposizione salvata, quindi si riparte dalla disposizione di prima e le si restituisce
    /// la sua telecamera principale. Con la vista singola scelta dal pulsante il ricordo resta.
    /// </summary>
    private void RecoverAfterRestart()
    {
        if (ParseLayout(_config.Layout.Current) == LayoutType.Fullscreen || _config.Layout.ReturnLayout == null) return;
        if (_config.Layout.ReturnFocusCamera is int focus && _config.Cameras.Any(c => c.Channel == focus))
            _config.Layout.FocusCamera = focus;
        ForgetReturn();
    }

    /// <summary>
    /// La telecamera principale deve essere fra quelle visibili: se è stata nascosta o tolta si
    /// ripiega sulla prima. Da chiamare quando l'elenco delle telecamere può essere cambiato.
    /// </summary>
    public void ReviewFocusCamera()
    {
        var enabled = EnabledCameras();
        if (enabled.Count > 0 && enabled.All(c => c.Channel != _config.Layout.FocusCamera))
            _config.Layout.FocusCamera = enabled[0].Channel;
    }


    /// <summary>
    /// Impostazioni salvate: telecamere, nomi e visibilità possono essere cambiati, quindi la
    /// disposizione a video non corrisponde più alla disposizione con nome selezionata. I riquadri
    /// li rifà il ritorno al dal vivo.
    /// </summary>
    public LayoutOutcome AfterSettingsSaved()
    {
        ReviewFocusCamera();
        ClearPreset();
        return LayoutOutcome.StateOnly();
    }

    /// <summary>
    /// Ritorno al dal vivo da un'altra vista: nella pagina «Disposizioni» la disposizione a video, o
    /// quella con nome selezionata, possono essere state cambiate o eliminate. Quella che non c'è più
    /// lascia il posto alla griglia; i riquadri si rifanno comunque (uscendo dal vivo sono stati chiusi).
    /// </summary>
    public LayoutOutcome EnterLive()
    {
        if (ActivePresetName != null && LayoutPresets.Find(_config, ActivePresetName) == null)
            ActivePresetName = null;
        if (ActiveCustomId != null && ActiveCustom == null)
        {
            Log.Info("MainWindow", "La disposizione personalizzata a video non c'è più: torno alla griglia");
            ActiveCustomId = null;
            Layout = LayoutType.Grid;
            _config.Layout.Current = ToConfigName(Layout);
            _save();
        }
        ReviewFocusCamera();
        return LayoutOutcome.Redrawn();
    }

    // ------------------------------------------------------------------ chi chiede un cambio

    /// <summary>
    /// Un pulsante della barra, una voce della galleria «Altre» o una scorciatoia: la disposizione con
    /// quella chiave (<see cref="LayoutCatalog"/>), di qualunque specie.
    /// </summary>
    public LayoutOutcome ChooseEntry(string key)
    {
        if (LayoutCatalog.SameKey(key, ActiveKey)) return LayoutOutcome.Unchanged;
        if (LayoutCatalog.AutomaticOf(key) is LayoutType layout) return ChooseLayout(layout);
        if (LayoutCatalog.FindCustom(_config, key) is { } custom) return ChooseCustom(custom.Id);
        if (LayoutCatalog.FindPhoto(_config, key) is { } photo) return SelectPreset(photo.Name);

        Log.Warning("MainWindow", $"Disposizione «{key}» non trovata");
        return LayoutOutcome.Unchanged;
    }

    /// <summary>Ctrl+1 … Ctrl+9: la disposizione in quella posizione della barra; niente se non c'è.</summary>
    public LayoutOutcome ChooseShortcut(int number)
    {
        var bar = LayoutCatalog.BarKeys(_config);
        return number >= 1 && number <= bar.Count ? ChooseEntry(bar[number - 1]) : LayoutOutcome.Unchanged;
    }

    /// <summary>Una disposizione automatica scelta con il suo pulsante.</summary>
    public LayoutOutcome ChooseLayout(LayoutType layout)
    {
        if (layout == Layout && ActiveCustomId == null)
        {
            // La disposizione è già a video: al più smette di valere quella con nome
            if (ActivePresetName == null) return LayoutOutcome.Unchanged;
            ClearPreset();
            return LayoutOutcome.StateOnly();
        }

        // Verso la vista singola si ricorda da dove si viene; una disposizione scelta a mano
        // invece chiude il discorso: non c'è più niente a cui tornare
        if (layout == LayoutType.Fullscreen) RememberBeforeSingleView();
        else ForgetReturn();

        ActiveCustomId = null;
        Layout = layout;
        _config.Layout.Current = ToConfigName(layout);
        _save();
        ClearPreset();
        return LayoutOutcome.Redrawn();
    }

    /// <summary>Una disposizione personalizzata scelta con il suo pulsante: come per le automatiche, niente a cui tornare.</summary>
    public LayoutOutcome ChooseCustom(string id)
    {
        var custom = LayoutCatalog.FindCustom(_config, LayoutCatalog.CustomKey(id));
        if (custom == null)
        {
            Log.Warning("MainWindow", $"Disposizione personalizzata {id} non trovata");
            return LayoutOutcome.Unchanged;
        }
        if (id == ActiveCustomId && ActivePresetName == null) return LayoutOutcome.Unchanged;

        ForgetReturn();
        ShowCustom(custom);
        _save();
        ClearPreset();
        return LayoutOutcome.Redrawn();
    }

    /// <summary>L'elenco «Telecamera»: cambia la telecamera principale.</summary>
    public LayoutOutcome ChooseFocusCamera(int channel)
    {
        if (channel == _config.Layout.FocusCamera) return LayoutOutcome.Unchanged;

        _config.Layout.FocusCamera = channel;
        _save();
        ClearPreset();
        return HasMainCamera ? LayoutOutcome.Redrawn() : LayoutOutcome.StateOnly();
    }

    /// <summary>
    /// Doppio clic su un riquadro: ingrandisce quella telecamera; nella vista singola torna alla
    /// disposizione di prima, automatica o personalizzata.
    /// </summary>
    public LayoutOutcome ToggleSingleView(int channel)
    {
        if (IsSingleView) return ReturnFromSingleView();

        RememberBeforeSingleView();
        _config.Layout.FocusCamera = channel;
        // La disposizione da riaprire all'avvio resta quella di prima (vedi RecoverAfterRestart)
        ActiveCustomId = null;
        Layout = LayoutType.Fullscreen;
        _save();
        ClearPreset();
        return LayoutOutcome.Redrawn();
    }

    /// <summary>Esce dalla vista singola: la disposizione ricordata, o la griglia se non ce n'è una.</summary>
    private LayoutOutcome ReturnFromSingleView()
    {
        var custom = LayoutCatalog.FindCustom(_config, _config.Layout.ReturnLayout);
        var layout = ParseLayout(_config.Layout.ReturnLayout);
        if (layout == LayoutType.Fullscreen) layout = LayoutType.Grid;
        var focus = _config.Layout.ReturnFocusCamera;
        var presetName = _returnPresetName;
        ForgetReturn();

        // La telecamera di prima può essere stata tolta o nascosta dalle impostazioni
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
        Log.Info("MainWindow", $"Esco dalla vista singola: torno a {LogName}");
        ReviewFocusCamera();
        _save();

        // La disposizione con nome torna selezionata solo se a video c'è davvero quella
        var preset = LayoutPresets.Find(_config, presetName);
        ActivePresetName = preset != null && MatchesCurrentState(preset) ? preset.Name : null;
        return LayoutOutcome.Redrawn();
    }

    /// <summary>
    /// Una disposizione con nome: <paramref name="name"/> null toglie la selezione. Applica
    /// posizioni e visibilità dei canali salvati, disposizione e telecamera principale; i canali
    /// aggiunti dopo il salvataggio restano come sono.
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
            Log.Warning("Preset", $"Disposizione «{name}» non trovata in configurazione");
            return LayoutOutcome.StateOnly();
        }

        Log.Info("Preset", $"Applico «{preset.Name}»: layout={preset.LayoutType}, " +
                          $"principale=CH{preset.FocusCamera}, {preset.Positions.Count} posizioni, " +
                          $"{preset.HiddenChannels.Count} canali nascosti");

        ActivePresetName = preset.Name;
        // Una disposizione scelta a mano sostituisce tutto: niente a cui tornare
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
    /// Trascinamento di un riquadro su un altro, o «Scambia con…» dal menu del riquadro. Cosa
    /// cambia lo decide <see cref="CameraArrangement"/>; in una griglia basta spostare i due
    /// riquadri, nelle disposizioni con una principale (riquadri di misure diverse) si ridisegna.
    /// In una personalizzata si scambiano i posti, salvati nella personalizzata.
    /// </summary>
    public LayoutOutcome Exchange(int source, int target)
    {
        if (IsLocked)
        {
            Log.Debug("MainWindow", "Scambio ignorato: disposizione bloccata");
            return LayoutOutcome.Unchanged;
        }
        if (ActiveCustom is { } custom) return ExchangeInCustom(custom, source, target);

        var result = CameraArrangement.Exchange(_config, HasMainCamera, source, target);
        Log.Debug("MainWindow", $"Scambio CH{source} -> CH{target}: {result.Change}");
        if (result.Change == ArrangementChange.None)
        {
            Log.Warning("MainWindow", $"Scambio CH{source} -> CH{target} ignorato: telecamera non trovata");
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
    /// Scambio in una personalizzata: i due canali si scambiano di posto. Con una telecamera che lì
    /// non c'è («Scambia con…»), quella prende il posto dell'altra. Posti della stessa misura: si
    /// spostano solo i due riquadri; altrimenti si ridisegna.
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
            Log.Warning("MainWindow", $"Scambio CH{source} -> CH{target} ignorato: telecamera non trovata nella disposizione");
            return LayoutOutcome.Unchanged;
        }

        // La forma ha almeno tanti posti quanti l'elenco salvato: lo si allunga fino ai posti usati
        while (custom.Channels.Count < slots.Count) custom.Channels.Add(null);
        custom.Channels[from] = target;
        if (to >= 0) custom.Channels[to] = source;
        _save();
        ClearPreset();

        var message = TextLookup.Format(LiveText.CamerasSwapped, first.Name, second.Name);
        bool sameSize = to >= 0 && slots[from].RowSpan == slots[to].RowSpan && slots[from].ColumnSpan == slots[to].ColumnSpan;
        return sameSize ? new LayoutOutcome(true, LayoutRedraw.SwapTiles, message, source, target) : LayoutOutcome.Redrawn(message);
    }

    /// <summary>Il pulsante del blocco.</summary>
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

    // ------------------------------------------------------------------ disposizioni con nome: salvataggio

    /// <summary>Il nome proposto salvando: quello della disposizione selezionata.</summary>
    public string SuggestedPresetName => ActivePresetName ?? string.Empty;

    /// <summary>
    /// Controlla il nome scritto dall'utente. Null se è vuoto (niente da salvare). Sostituire una
    /// disposizione diversa da quella selezionata va confermato; la selezionata si sovrascrive
    /// senza chiedere (il nome era già proposto: l'intento è esplicito).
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
    /// Salva lo stato a video con quel nome (una disposizione con lo stesso nome viene sostituita) e
    /// la seleziona. Con una personalizzata a video la fotografia ricorda quella.
    /// </summary>
    public LayoutOutcome SavePreset(string name)
    {
        var preset = LayoutPresets.Save(_config, name, CurrentCode);
        _save();
        ActivePresetName = preset.Name;
        Log.Info("Preset", $"Salvata «{preset.Name}»: layout={preset.LayoutType}, " +
                          $"principale=CH{preset.FocusCamera}, {preset.Positions.Count} posizioni, " +
                          $"{preset.HiddenChannels.Count} canali nascosti");
        return LayoutOutcome.StateOnly(TextLookup.Format(LiveText.PresetSaved, preset.Name));
    }

    // ------------------------------------------------------------------ interni

    private List<CameraConfig> EnabledCameras() =>
        _config.Cameras.Where(c => c.Enabled).OrderBy(c => c.Position).ToList();

    /// <summary>Porta a video una personalizzata e la segna come quella da riaprire all'avvio.</summary>
    private void ShowCustom(CustomLayout custom)
    {
        ActiveCustomId = custom.Id;
        Layout = LayoutType.Grid;
        _config.Layout.Current = LayoutCatalog.CustomKey(custom.Id);
    }

    /// <summary>
    /// Prima di passare alla vista singola: ricorda disposizione, telecamera principale e
    /// disposizione con nome correnti. Se si è già nella vista singola resta il ricordo di prima.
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

    /// <summary>La disposizione a video è stata modificata e non corrisponde più a quella con nome selezionata.</summary>
    private void ClearPreset()
    {
        if (ActivePresetName == null) return;
        Log.Info("Preset", $"Disposizione modificata: deseleziono «{ActivePresetName}»");
        ActivePresetName = null;
    }

    /// <summary>True se lo stato a video è esattamente quello della disposizione con nome.</summary>
    private bool MatchesCurrentState(LayoutPreset preset) =>
        (LayoutCatalog.FindCustom(_config, preset.LayoutType) is { } custom
            ? custom.Id == ActiveCustomId
            : ActiveCustomId == null && ParseLayout(preset.LayoutType) == Layout)
        && LayoutPresets.Matches(_config, preset);
}
