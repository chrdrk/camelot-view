using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CamelotView.Controls;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.Themes;
using CamelotView.ViewModels;
using CamelotView.Windows;

namespace CamelotView;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "Finestra WPF: nessuno chiama Dispose. I servizi vengono dismessi in Window_Closing e in StopMotionSourceBackground")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1506:Avoid excessive class coupling", Justification = "Debito contato: dipende da troppi tipi, la logica va portata nei servizi")]
public partial class MainWindow : Window
{
    private readonly ConfigService _configService;
    private readonly AppConfig _config;
    private readonly CameraService? _cameraService;
    private FrameCaptureService? _frameCaptureService; // solo in modalità pixel
    private IMotionSource? _motionSource;
    private readonly MotionSoundService _motionSound = new();
    private readonly List<CameraPanel> _cameraPanels = new();

    /// <summary>
    /// Disposizione, telecamera principale, vista singola, blocco, disposizioni con nome: lo stato
    /// e le decisioni. Qui si allineano i controlli e si ridisegnano i riquadri. È null durante
    /// InitializeComponent, quando gli eventi dei controlli portano solo i valori iniziali dello XAML.
    /// </summary>
    private readonly LiveLayoutViewModel _layout;

    /// <summary>Le celle senza telecamera della disposizione a video (rifatte a ogni cambio).</summary>
    private readonly List<Border> _emptyCells = new();
    private bool _isShuttingDown;
    /// <summary>
    /// La vista attiva e le regole per cambiarla. Esiste già durante InitializeComponent: lo XAML
    /// seleziona «Live» e quell'evento arriva qui senza effetti.
    /// </summary>
    private readonly NavigationViewModel _nav = new();
    /// <summary>La barra di stato: stato dei flussi a video, sorgente, ultimo movimento.</summary>
    private readonly StatusBarViewModel _status;
    private Task _motionTeardownTask = Task.CompletedTask;
    // Coalescing degli eventi DpiChanged: un singolo Win+freccia può generarne più
    private System.Windows.Threading.DispatcherTimer? _dpiDebounceTimer;

    // ---- Modalità tutto schermo (kiosk) ----
    private bool _isFullscreenWindow;
    private WindowStyle _preFullscreenStyle;
    private WindowState _preFullscreenState;
    private ResizeMode _preFullscreenResize;

    // ---- Chiusura programmata ----
    private System.Windows.Threading.DispatcherTimer? _scheduleTimer;
    /// <summary>Decide quando scatta la chiusura programmata, a partire dall'istante di avvio.</summary>
    private readonly ScheduledExitClock _exitClock = new(DateTime.Now);
    /// <summary>Impostato prima di Close() quando la chiusura deve spegnere anche il PC.</summary>
    private bool _shutdownPcOnExit;

    public MainWindow()
    {
        try
        {
            Log.Debug("MainWindow", "Inizio costruttore...");
            InitializeComponent();
            Log.Debug("MainWindow", "InitializeComponent completato");

            // Carica configurazione
            _configService = new ConfigService(App.ConfigPathArg);
            _config = _configService.Load();

            // Disposizione dalla configurazione; chiusa in vista singola dal doppio clic, si
            // riparte dalla disposizione di prima (lo decide il modello)
            _layout = new LiveLayoutViewModel(_config, () => _configService.Save(_config));
            Log.Debug("MainWindow", "Config caricata");

            // Primo avvio, o nessun dispositivo ancora indicato: configurazione iniziale
            // prima di aprire gli stream
            if (_configService.IsFirstRun || !_config.IsConfigured)
            {
                Log.Info("MainWindow", "Primo avvio: mostro wizard configurazione");
                var wizard = new FirstRunDialog(_config);
                if (wizard.ShowDialog() == true)
                {
                    _configService.Save(_config);
                    Log.Info("MainWindow", "Configurazione iniziale salvata");
                }
            }

            // Aggiorna info nella status bar
            _status = new StatusBarViewModel(_config);
            ConnectionInfo.Text = _status.ConnectionText;

            // Avviso sonoro sul movimento
            _motionSound.Configure(_config.MotionSound);

            // La configurazione iniziale può aver cambiato le telecamere: la principale fra le visibili
            _layout.ReviewFocusCamera();

            // Inizializza camera service
            _cameraService = new CameraService(_config);
            _cameraService.StatusChanged += OnGlobalStatusChanged;
            Log.Debug("MainWindow", "CameraService creato");

            // Barra «Layout» allineata al modello: disposizione, telecamera principale, blocco,
            // disposizioni salvate (nessuna selezionata all'avvio: lo stato corrente può non
            // coincidere con nessuna)
            SyncLayoutControls();
            // Un pulsante della barra o una voce di «Altre ▾»: una disposizione di qualunque specie
            LayoutBarPanel.Chosen += (_, key) => ShowLayoutOutcome(_layout.ChooseEntry(key));
            Log.Debug("MainWindow", $"Layout selezionato: {_layout.Layout}");
            Log.Debug("MainWindow", "Costruttore completato; layout al primo render");

            // Il layout (e con esso la scelta qualità Auto) si applica al PRIMO RENDER,
            // quando l'area video ha le dimensioni reali del monitor su cui è la finestra.
            // Farlo qui userebbe il fallback schermo primario, sbagliato in multi-monitor.
            ContentRendered += OnFirstContentRendered;
        }
        catch (Exception ex)
        {
            Log.Error("MainWindow", "Errore nel costruttore", ex);
            throw;
        }
    }

    /// <summary>
    /// La finestra esiste ma non è ancora a video: è il momento di rimetterla dove stava
    /// all'ultima chiusura (stesso schermo), così compare già al posto giusto.
    /// </summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var saved = _config?.Window;
        if (saved == null) return;

        if (WindowPlacement.Apply(this, saved))
        {
            WindowState = saved.Maximized ? WindowState.Maximized : WindowState.Normal;
            Log.Info("MainWindow", $"Finestra rimessa a {saved.Left},{saved.Top} {saved.Width}x{saved.Height} (ingrandita: {saved.Maximized})");
        }
        else
        {
            Log.Warning("MainWindow", "Posizione salvata della finestra non più valida (schermo scollegato?): avvio predefinito");
        }
    }

    private bool _firstRenderDone;

    /// <summary>
    /// Primo render completato: l'area video ha ora le dimensioni reali del monitor
    /// corrente. Solo adesso applichiamo il layout (qualità Auto corretta) e avviamo
    /// motion ed enumerazione.
    /// </summary>
    private void OnFirstContentRendered(object? sender, EventArgs e)
    {
        if (_firstRenderDone) return;
        _firstRenderDone = true;

        // Tutto schermo all'avvio: da impostazione o da riga di comando (--fullscreen/--kiosk).
        // È indipendente dall'avvio automatico.
        if (App.StartFullscreenArg || _config.StartFullscreen)
        {
            Log.Info("Kiosk", $"Avvio a tutto schermo (argomento={App.StartFullscreenArg}, impostazione={_config.StartFullscreen})");
            SetFullscreenMode(true);
        }

        SetupScheduledExit();

        // Avvio automatico di Windows: attende che la rete sia pronta prima di connettersi
        var delay = App.AutostartArg ? Math.Clamp(_config.AutostartDelaySeconds, 0, 600) : 0;
        if (delay > 0)
        {
            Log.Info("Autostart", $"Avvio automatico: connessione all'NVR tra {delay} s");
            var remaining = delay;
            StatusText.Text = TextLookup.Format(LiveText.StatusAutostartCountdown, remaining);
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (s, args) =>
            {
                remaining--;
                if (remaining > 0)
                {
                    StatusText.Text = TextLookup.Format(LiveText.StatusAutostartCountdown, remaining);
                    return;
                }
                timer.Stop();
                if (_isShuttingDown) return;
                Log.Info("Autostart", "Attesa terminata: avvio stream");
                StartStreamsAfterFirstRender();
            };
            timer.Start();
            return;
        }

        StartStreamsAfterFirstRender();
    }

    /// <summary>Avvio degli stream, del motion e dell'enumerazione qualità dopo il primo render.</summary>
    private void StartStreamsAfterFirstRender()
    {
        ApplyLayout();
        InitializeLocalMotionDetection();
        StartStreamEnumerationIfNeeded();
    }

    // ------------------------------------------------------------ barra «Layout» e modello

    /// <summary>
    /// Porta a video l'esito di un'operazione del modello: controlli allineati, riquadri ridisegnati
    /// o spostati, scritta nella barra di stato. Un esito senza cambi non fa niente: è il caso degli
    /// eventi che i controlli allineati qui fanno scattare.
    /// </summary>
    private void ShowLayoutOutcome(LayoutOutcome outcome)
    {
        if (!outcome.Changed) return;
        SyncLayoutControls();

        if (outcome.Redraw == LayoutRedraw.Layout
            || (outcome.Redraw == LayoutRedraw.SwapTiles && !SwapPanelGridPositions(outcome.First, outcome.Second)))
            ApplyLayout();

        if (outcome.Message != null) StatusText.Text = outcome.Message;
    }

    /// <summary>
    /// Allinea la barra «Layout» allo stato del modello. I controlli che cambiano fanno scattare
    /// i loro eventi, che arrivano al modello come richieste per lo stato in cui è già: nessun effetto.
    /// </summary>
    private void SyncLayoutControls()
    {
        LayoutBarPanel.Show(_layout.BarEntries, _layout.OtherEntries, _layout.ActiveKey);
        FocusCameraSelector.Visibility = _layout.HasMainCamera ? Visibility.Visible : Visibility.Collapsed;

        ComboItems.Fill(FocusCameraCombo, _layout.FocusChoices.Select(c => (c.Label, (object?)c.Channel)).ToList());
        ComboItems.Select(FocusCameraCombo, _layout.FocusCamera);

        LockLayoutButton.IsChecked = !_layout.IsLocked;
        LockLayoutButton.Content = _layout.LockButtonText;
    }

    /// <summary>
    /// La finestra è passata a un monitor con scaling DPI diverso (es. da 4K@150% a
    /// 1440p@125%): i riquadri cambiano dimensione fisica, quindi ricalcoliamo la
    /// qualità Auto riapplicando il layout. (Tra monitor con lo STESSO scaling il
    /// ricalcolo non scatta: in quel caso basta cambiare layout una volta.)
    /// </summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (!_firstRenderDone || _isShuttingDown || _cameraService == null
            || CameraGrid.Visibility != Visibility.Visible)
            return;

        Log.Info("MainWindow", $"Cambio monitor (scaling {oldDpi.DpiScaleX:P0} -> {newDpi.DpiScaleX:P0}): debounce ricalcolo qualità Auto");

        // NIENTE teardown/rebuild qui: era la causa del freeze (i player.Stop()
        // bloccanti giravano in sequenza sul thread UI). Si fa solo un debounce e
        // poi un ricalcolo che riavvia in background i soli canali la cui qualità
        // Auto cambia davvero. Un Win+freccia può emettere più DpiChanged ravvicinati.
        if (_dpiDebounceTimer == null)
        {
            _dpiDebounceTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(400)
            };
            _dpiDebounceTimer.Tick += OnDpiDebounceTick;
        }
        _dpiDebounceTimer.Stop();
        _dpiDebounceTimer.Start();
    }

    private void OnDpiDebounceTick(object? sender, EventArgs e)
    {
        _dpiDebounceTimer?.Stop();
        RecomputeAutoQualityForDpiChange();
    }

    /// <summary>
    /// Dopo un cambio di monitor (scaling DPI diverso) la griglia e i canali mostrati
    /// sono identici: cambia solo la dimensione fisica delle celle. Quindi NON si
    /// ricostruiscono pannelli né VideoView; si ricalcola la qualità "Auto" per ogni
    /// canale visibile e si riavvia (in background) solo quello la cui scelta cambia.
    /// I canali con qualità invariata restano intoccati: niente nero, niente freeze.
    /// </summary>
    private void RecomputeAutoQualityForDpiChange()
    {
        if (_isShuttingDown || _cameraService == null
            || CameraGrid.Visibility != Visibility.Visible)
            return;

        var layout = _layout.BuildDefinition();
        int restarted = 0;

        foreach (var cell in layout.Cells)
        {
            if (!cell.CameraChannel.HasValue) continue;

            var cam = _config.Cameras.FirstOrDefault(c => c.Channel == cell.CameraChannel.Value);
            if (cam == null) continue;

            var newQuality = ResolveAutoQuality(cam, layout, cell);
            if (newQuality == null) continue; // qualità manuale (Main/Sub): non si tocca

            // Default coerente con StartStreamInternal quando "Auto" non è mai stata risolta
            var current = _cameraService.GetResolvedQuality(cam.Channel) ?? StreamQuality.MainStream;
            if (newQuality.Value == current) continue; // nessun cambio: stream intoccato

            Log.Info("MainWindow", $"CH{cam.Channel}: qualità Auto {current} -> {newQuality.Value} dopo cambio monitor, riavvio stream");
            _cameraService.RestartStreamWithQuality(cam.Channel, newQuality.Value);
            restarted++;
        }

        Log.Info("MainWindow", $"Cambio monitor: {restarted} stream riavviati per nuova qualità Auto (gli altri invariati)");
    }

    /// <summary>
    /// Inizializza il servizio di motion detection locale (analisi frame)
    /// Usa cattura frame in memoria - zero scritture su disco
    /// </summary>
    private void InitializeLocalMotionDetection()
    {
        if (!_config.IsConfigured) return;

        try
        {
            // Crea la sorgente in base alla modalità configurata
            _motionSource = CreateMotionSource();
            _motionSource.MotionStateChanged += OnLocalMotionDetected;

            // Avvia monitoraggio solo per telecamere abilitate con motion attivo
            var channelsToMonitor = _config.Cameras
                .Where(c => c.Enabled && c.MotionDetectionEnabled && _config.HasSource(c.Channel))
                .Select(c => c.Channel);

            _motionSource.Start(channelsToMonitor);

            // Sensibilità per-canale (rilevante solo per la sorgente pixel)
            foreach (var cam in _config.Cameras.Where(c => c.MotionDetectionEnabled))
            {
                _motionSource.SetChannelSensitivity(cam.Channel, cam.MotionSensitivity);
            }
        }
        catch (Exception ex)
        {
            Log.Error("MainWindow", "Avvio del rilevamento del movimento non riuscito", ex);
        }
    }

    /// <summary>
    /// Crea la sorgente movimento secondo la configurazione:
    /// "pixel" usa l'analisi frame locale, qualunque altro valore (default) usa
    /// gli eventi nativi dell'NVR via metadata ONVIF.
    /// </summary>
    private IMotionSource CreateMotionSource()
    {
        if (string.Equals(_config.MotionDetectionMode, "pixel", StringComparison.OrdinalIgnoreCase))
        {
            Log.Info("MainWindow", "Motion detection: modalità PIXEL (analisi frame locale)");
            _frameCaptureService = new FrameCaptureService(_config);
            return new MotionDetectionService(_frameCaptureService)
            {
                AnalysisIntervalMs = 500,
                MotionThreshold = 0.02,
                PixelDiffThreshold = 25,
                MotionCooldownMs = 3000
            };
        }

        Log.Info("MainWindow", "Motion detection: modalità METADATA (eventi nativi NVR)");
        return new MetadataMotionSource(_config);
    }

    /// <summary>
    /// Gestisce il rilevamento di motion locale
    /// </summary>
    private void OnLocalMotionDetected(object? sender, MotionEventArgs e)
    {
        // Avviso sonoro: subito, dal thread dell'evento (non aspetta il thread UI).
        // Solo all'inizio del movimento; attivazione e intervallo li gestisce il servizio.
        if (e.IsMotionDetected)
            _motionSound.NotifyMotion();

        // BeginInvoke: l'evento arriva da un thread di rete/timer; una
        // chiamata sincrona può incrociarsi con Stop() sul thread UI (deadlock)
        Dispatcher.BeginInvoke(() =>
        {
            // Bordo rosso sul pannello, se il canale è attualmente visualizzato
            var panel = _cameraPanels.FirstOrDefault(p => p.Channel == e.Channel);
            panel?.SetMotionDetected(e.IsMotionDetected);

            // Status bar: sempre, anche se il canale non è nel layout corrente
            _status.ShowMotion(e.Channel, e.IsMotionDetected, e.Timestamp);
            MotionStatusText.Text = _status.MotionText;
            MotionStatusText.Foreground = (System.Windows.Media.Brush)FindResource(_status.IsMotionActive ? "Brush.Motion" : "Brush.Fg.Muted");
        });
    }

    private void OpenSettingsFromEmptyState_Click(object sender, RoutedEventArgs e) => ShowView(AppView.Settings);

    /// <summary>
    /// Porta a video una disposizione. I riquadri delle telecamere che restano a video vengono
    /// tenuti, con il loro flusso aperto, e solo spostati; si chiudono quelli che escono e si
    /// aprono quelli che entrano. Un flusso tenuto riparte solo se, cambiando dimensione del
    /// riquadro, la qualità «Auto» sceglie l'altro flusso.
    /// </summary>
    /// <param name="rebuild">Vero per chiudere e riaprire tutto (riconnessione chiesta dall'utente).</param>
    private void ApplyLayout(bool rebuild = false)
    {
        // Nessun dispositivo configurato: niente riquadri e niente connessioni, solo l'invito
        NotConfiguredPanel.Visibility = _config.IsConfigured ? Visibility.Collapsed : Visibility.Visible;
        if (rebuild || !_config.IsConfigured) DestroyAllPanels();
        if (!_config.IsConfigured) return;

        // Resetta il contatore per evitare ritardi accumulati
        _cameraService?.ResetStreamStartCounter();

        // La disposizione a video, automatica o personalizzata (la calcola il modello)
        LayoutDefinition layout = _layout.BuildDefinition();

        // Via i riquadri delle telecamere che in questa disposizione non ci sono
        var shown = layout.Cells.Where(c => c.CameraChannel.HasValue).Select(c => c.CameraChannel!.Value).ToHashSet();
        // (entrando nella vista singola restano da parte con il flusso aperto, per il ritorno)
        foreach (var panel in _cameraPanels.Where(panel => !shown.Contains(panel.Channel)).ToList())
            RemovePanel(panel, park: _layout.IsSingleView);

        // Righe, colonne e celle vuote si rifanno da capo: non hanno niente da conservare
        foreach (var empty in _emptyCells) CameraGrid.Children.Remove(empty);
        _emptyCells.Clear();
        TileGrid.SetSize(CameraGrid, layout.Rows, layout.Columns);

        int kept = 0;
        foreach (var cell in layout.Cells)
        {
            if (cell.CameraChannel.HasValue) kept += PlaceCamera(layout, cell) ? 1 : 0;
            else _emptyCells.Add(TileGrid.AddEmpty(CameraGrid, cell));
        }

        StatusText.Text = TextLookup.Format(LiveText.StatusLayoutShown, layout.Name, _cameraPanels.Count);
        Log.Debug("MainWindow", $"Disposizione {_layout.LogName}: {_cameraPanels.Count} riquadri, {kept} tenuti con il flusso aperto");
        UpdateStreamStatusBar();
    }

    /// <summary>
    /// Mette la telecamera di una cella nel suo posto: riusa il riquadro se c'è già, altrimenti lo
    /// crea (e apre il flusso). Ritorna vero se il riquadro c'era già.
    /// </summary>
    private bool PlaceCamera(LayoutDefinition layout, CellDefinition cell)
    {
        var cameraConfig = _config.Cameras.FirstOrDefault(c => c.Channel == cell.CameraChannel);
        if (cameraConfig == null || _cameraService == null || !_config.HasSource(cameraConfig.Channel))
            return false;

        var resolvedQuality = ResolveAutoQuality(cameraConfig, layout, cell);
        var panel = _cameraPanels.FirstOrDefault(existing => existing.Channel == cameraConfig.Channel)
                    ?? Unpark(cameraConfig.Channel);
        bool reused = panel != null;
        if (panel == null)
        {
            panel = CreatePanel(cameraConfig, resolvedQuality);
        }
        else if (resolvedQuality is StreamQuality wanted
                 && TileGeometry.NeedsBetterStream(_cameraService.GetResolvedQuality(cameraConfig.Channel) ?? StreamQuality.MainStream, wanted))
        {
            // Il riquadro è diventato più grande di quanto regge il flusso aperto: si passa al principale.
            // Il contrario non si fa: per un riquadro diventato piccolo non vale un'interruzione
            Log.Info("MainWindow", $"CH{cameraConfig.Channel}: qualità Auto -> {wanted} nella nuova disposizione, riavvio del flusso");
            _cameraService.RestartStreamWithQuality(cameraConfig.Channel, wanted);
        }

        panel.IsSingleView = _layout.IsSingleView;
        panel.SetDragEnabled(!_layout.IsLocked);
        panel.SetSwapCandidates(_layout.SwapCandidates);

        TileGrid.Place(panel, cell);
        return reused;
    }

    private CameraPanel CreatePanel(CameraConfig cameraConfig, StreamQuality? resolvedQuality)
    {
        var panel = new CameraPanel { Margin = new Thickness(2) };
        // Se un riquadro dello stesso canale sta ancora lasciando il player, questo lo prende dopo
        panel.Initialize(_cameraService!, cameraConfig, resolvedQuality, Tiles.PreviousOwner(cameraConfig.Channel));
        panel.SetTitleBarAtBottom(_config.TitleBarAtBottom);
        panel.FullscreenRequested += OnFullscreenRequested;
        panel.WindowFullscreenRequested += OnPanelWindowFullscreenRequested;
        panel.DragStarted += OnPanelDragStarted;
        panel.DropReceived += OnPanelDropReceived;
        panel.SwapRequested += OnPanelSwapRequested;

        CameraGrid.Children.Add(panel);
        _cameraPanels.Add(panel);
        return panel;
    }

    /// <summary>
    /// Toglie un riquadro dalla disposizione. Di solito il flusso si chiude; con
    /// <paramref name="park"/> resta aperto e nascosto per un po' (<see cref="TileLifetime"/>), salvo
    /// che sia quello in ascolto: un audio che continua senza video non lo vuole nessuno.
    /// </summary>
    private void RemovePanel(CameraPanel panel, bool park = false)
    {
        _cameraPanels.Remove(panel);
        if (park && _cameraService?.AudioChannel != panel.Channel) Tiles.Park(panel, ReleasePanel);
        else ReleasePanel(panel);
    }

    /// <summary>Chiude il flusso di un riquadro già fuori dalla disposizione e lo toglie dalla finestra.</summary>
    private void ReleasePanel(CameraPanel panel)
    {
        panel.FullscreenRequested -= OnFullscreenRequested;
        panel.WindowFullscreenRequested -= OnPanelWindowFullscreenRequested;
        panel.DragStarted -= OnPanelDragStarted;
        panel.DropReceived -= OnPanelDropReceived;
        panel.SwapRequested -= OnPanelSwapRequested;
        _status.ForgetStream(panel.Channel);
        Tiles.Retire(panel);
    }

    /// <summary>Riprende, se c'è, il riquadro messo da parte per quel canale: il suo flusso è ancora aperto.</summary>
    private CameraPanel? Unpark(int channel)
    {
        var panel = Tiles.Unpark(channel);
        if (panel != null) _cameraPanels.Add(panel);
        return panel;
    }

    private TileLifetime? _tiles;
    private TileLifetime Tiles => _tiles ??= new TileLifetime(CameraGrid);

    /// <summary>
    /// Per le camere in modalità "Auto", sceglie la qualità in base alla larghezza
    /// fisica stimata del riquadro nel layout corrente. Restituisce null per le camere
    /// con qualità manuale (Main/Sub), che non vanno sovrascritte.
    /// </summary>
    private StreamQuality? ResolveAutoQuality(CameraConfig cam, LayoutDefinition layout, CellDefinition cell)
    {
        if (cam.StreamQuality != StreamQuality.Auto)
            return null;

        // Dimensioni dell'area video in pixel fisici (tiene conto del DPI scaling)
        double areaWdip = CameraGrid.ActualWidth > 0 ? CameraGrid.ActualWidth : SystemParameters.PrimaryScreenWidth;
        double areaHdip = CameraGrid.ActualHeight > 0 ? CameraGrid.ActualHeight : SystemParameters.PrimaryScreenHeight;
        double dpiScale = 1.0;
        try { dpiScale = System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX; } catch (InvalidOperationException) { }

        int effectiveWidthPx = TileGeometry.EffectiveVideoWidthPx(areaWdip, areaHdip, dpiScale,
            layout.Columns, layout.Rows, cell.ColumnSpan, cell.RowSpan, TileGeometry.VideoAspect(cam));

        var chosen = cam.ChooseQuality(effectiveWidthPx, _config.AutoQualityTolerance);
        Log.Debug("Auto", $"CH{cam.Channel}: area {(int)areaWdip}x{(int)areaHdip} a scala {dpiScale:F2}, " +
            $"riquadro {cell.ColumnSpan}x{cell.RowSpan} su {layout.Columns}x{layout.Rows}, video largo {effectiveWidthPx} px -> {chosen}");
        return chosen;
    }

    /// <summary>
    /// Fa rilevare in background, una volta, le risoluzioni dei flussi che mancano in
    /// configurazione (<see cref="StreamEnumeration"/>): dalla volta dopo la qualità «Auto» usa i dati veri.
    /// </summary>
    private void StartStreamEnumerationIfNeeded()
    {
        var missing = StreamEnumeration.Missing(_config);
        var service = _cameraService;
        if (missing.Count == 0 || service == null) return;

        Task.Run(async () =>
        {
            // Lascia stabilizzare i flussi dal vivo prima di fare altre richieste al dispositivo
            await Task.Delay(TimeSpan.FromSeconds(20));
            bool changed = await StreamEnumeration.DetectAsync(_config, missing, service, () => _isShuttingDown || _cameraService == null);
            if (changed && !_isShuttingDown) _configService.Save(_config);
        });
    }

    // ------------------------------------------------------------ richieste di cambio della disposizione
    //
    // Ogni gestore porta la richiesta al modello con il metodo di chi la fa (gli effetti cambiano:
    // vedi LiveLayoutViewModel) e mostra l'esito. Gli eventi che arrivano mentre la finestra allinea
    // i controlli diventano richieste per lo stato già in vigore, e il modello risponde «niente».

    private void FocusCamera_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_layout is null) return;
        if (FocusCameraCombo.SelectedItem is ComboBoxItem { Tag: int channel })
            ShowLayoutOutcome(_layout.ChooseFocusCamera(channel));
    }

    /// <summary>Doppio clic su un riquadro: vista singola di quella telecamera, o ritorno alla disposizione di prima.</summary>
    private void OnFullscreenRequested(object? sender, int channel)
    {
        Log.Debug("MainWindow", $"OnFullscreenRequested CH{channel}");
        ShowLayoutOutcome(_layout.ToggleSingleView(channel));
    }

    // ------------------------------------------------------------ tutto schermo (kiosk)

    /// <summary>
    /// Entra/esce dalla modalità tutto schermo: niente cornice della finestra, niente
    /// barra laterale, toolbar e barra di stato; restano solo i riquadri video. Lo
    /// stato precedente della finestra viene memorizzato e ripristinato all'uscita.
    /// </summary>
    private void SetFullscreenMode(bool enable)
    {
        if (enable == _isFullscreenWindow) return;

        if (enable)
        {
            // Il tutto schermo ha senso solo sul live
            if (_nav.ViewForFullscreen() is AppView view) ShowView(view);

            // Suggerimento prima di nascondere la barra di stato (resta visibile all'uscita)
            StatusText.Text = LiveText.StatusFullscreenHint;

            _preFullscreenStyle = WindowStyle;
            _preFullscreenState = WindowState;
            _preFullscreenResize = ResizeMode;

            NavRail.Visibility = Visibility.Collapsed;
            NavColumn.Width = new GridLength(0);
            LiveToolbar.Visibility = Visibility.Collapsed;
            StatusBarBorder.Visibility = Visibility.Collapsed;

            // Da Maximized non si copre la barra delle applicazioni: passare da Normal
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;

            _isFullscreenWindow = true;
            FullscreenWindowButton.Content = LiveText.FullscreenExitButton;
            Log.Info("Kiosk", "Modalità tutto schermo attivata");
        }
        else
        {
            // Come all'ingresso: si passa da Normal, altrimenti una finestra
            // massimizzata senza cornice può restare sopra la barra delle applicazioni
            WindowState = WindowState.Normal;
            WindowStyle = _preFullscreenStyle;
            ResizeMode = _preFullscreenResize;
            if (_preFullscreenState != WindowState.Normal)
                WindowState = _preFullscreenState;

            NavRail.Visibility = Visibility.Visible;
            NavColumn.Width = new GridLength(72);
            LiveToolbar.Visibility = Visibility.Visible;
            StatusBarBorder.Visibility = Visibility.Visible;

            _isFullscreenWindow = false;
            FullscreenWindowButton.Content = LiveText.FullscreenButton;
            StatusText.Text = LiveText.StatusFullscreenOff;
            Log.Info("Kiosk", "Modalità tutto schermo disattivata");
        }

        // I riquadri hanno cambiato dimensione: la scelta «Auto» fra flusso principale e
        // secondario va rifatta (a disposizione ridisegnata), riavviando solo chi cambia
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(RecomputeAutoQualityForDpiChange));
    }

    private void FullscreenWindow_Click(object sender, RoutedEventArgs e)
    {
        SetFullscreenMode(!_isFullscreenWindow);
    }

    // ------------------------------------------------------------ prova prestazioni

    private Windows.PerformanceTestWindow? _performanceWindow;

    /// <summary>
    /// Avvia la prova prestazioni sulla disposizione a video. Si misura a tutto schermo,
    /// perché è così che l'app viene usata: se non lo era, ci entra e ne esce a prova chiusa.
    /// </summary>
    private void PerformanceTest_Click(object sender, RoutedEventArgs e)
    {
        if (_performanceWindow != null)
        {
            _performanceWindow.Activate();
            return;
        }
        if (_cameraService == null || _cameraPanels.Count == 0)
        {
            StatusText.Text = LiveText.StatusPerformanceTestNoCameras;
            return;
        }

        bool enteredFullscreen = !_isFullscreenWindow;
        if (enteredFullscreen) SetFullscreenMode(true);

        // La finestra si apre dopo che la disposizione a tutto schermo è stata ridisegnata e
        // la qualità «Auto» rivista: la prova misura quello che si vede davvero a regime
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() => OpenPerformanceWindow(enteredFullscreen)));
    }

    private void OpenPerformanceWindow(bool enteredFullscreen)
    {
        if (_performanceWindow != null || _cameraService == null || _isShuttingDown) return;

        var cameras = _cameraPanels
            .Select(p => (p.Channel, Name: _config.Cameras.FirstOrDefault(c => c.Channel == p.Channel)?.Name ?? $"CH{p.Channel}"))
            .ToList();
        Log.Info("Prestazioni", $"Avvio prova su {cameras.Count} telecamere (layout {_layout.Layout}, " +
                          $"decodifica con {(_cameraService.UsesHardwareDecoding ? "scheda video" : "processore")})");

        var window = new Windows.PerformanceTestWindow(_cameraService, cameras) { Owner = this };
        window.Closed += (s, a) =>
        {
            _performanceWindow = null;
            if (enteredFullscreen && !_isShuttingDown) SetFullscreenMode(false);
        };
        _performanceWindow = window;
        window.Show();
    }

    /// <summary>Voce «Tutto schermo» del menu di un riquadro: come F11.</summary>
    private void OnPanelWindowFullscreenRequested(object? sender, EventArgs e)
    {
        SetFullscreenMode(!_isFullscreenWindow);
    }

    // ------------------------------------------------------------ chiusura programmata

    /// <summary>
    /// (Ri)configura il timer della chiusura programmata secondo la configurazione
    /// corrente. Va richiamata dopo ogni salvataggio delle impostazioni.
    /// </summary>
    private void SetupScheduledExit()
    {
        if (_scheduleTimer == null)
        {
            _scheduleTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(30)
            };
            _scheduleTimer.Tick += OnScheduleTick;
        }

        _exitClock.Reset();
        var cfg = _config.ScheduledExit;

        if (cfg.Enabled && ScheduledExitConfig.TryParseTime(cfg.Time, out var time))
        {
            _scheduleTimer.Start();
            Log.Info("Chiusura", $"Chiusura programmata attiva: ogni giorno alle " +
                              $"{time.Hours:D2}:{time.Minutes:D2} (spegni PC: {cfg.ShutdownPc})");
        }
        else
        {
            _scheduleTimer.Stop();
            Log.Info("Chiusura", "Chiusura programmata disattivata");
        }
    }

    /// <summary>Ogni 30 secondi chiede a <see cref="ScheduledExitClock"/> se è ora di avvisare o di chiudere.</summary>
    private void OnScheduleTick(object? sender, EventArgs e)
    {
        if (_isShuttingDown) return;

        var cfg = _config.ScheduledExit;
        switch (_exitClock.Check(cfg, DateTime.Now))
        {
            case ScheduledExitAction.Warn:
                StatusText.Text = TextLookup.Format(LiveText.StatusScheduledExitWarning, cfg.Time);
                Log.Info("Chiusura", $"Avviso: chiusura programmata alle {cfg.Time}");
                break;

            case ScheduledExitAction.Exit:
                _shutdownPcOnExit = cfg.ShutdownPc;
                Log.Info("Chiusura", $"Ora programmata {cfg.Time} raggiunta: chiusura pulita dell'applicazione (spegni PC: {cfg.ShutdownPc})");
                // Stesso percorso della chiusura manuale: Window_Closing chiude le sessioni RTSP
                Close();
                break;
        }
    }

    private void OnGlobalStatusChanged(object? sender, CameraStatusEventArgs e)
    {
        // BeginInvoke: l'evento arriva da un thread LibVLC (vedi CameraPanel)
        Dispatcher.BeginInvoke(() =>
        {
            _status.SetStreamStatus(e.Channel, e.Status);
            UpdateStreamStatusBar();
        });
    }

    /// <summary>
    /// Aggiorna pallino e contatore stream nella barra di stato in base all'ultimo
    /// stato noto dei canali attualmente visualizzati (il calcolo è di <see cref="StatusBarViewModel"/>).
    /// </summary>
    private void UpdateStreamStatusBar()
    {
        var alert = _status.Refresh(_cameraPanels.Select(p => p.Channel).ToHashSet(), _nav.CurrentView == AppView.Live);

        ConnectionDot.Fill = (System.Windows.Media.Brush)FindResource(_status.Health switch
        {
            StreamHealth.Error => "Brush.Danger",
            StreamHealth.AllConnected => "Brush.Success",
            StreamHealth.Partial => "Brush.Warning",
            _ => "Brush.Fg.Muted"
        });
        ConnectionInfo.Text = _status.ConnectionText;
        if (alert != null) StatusText.Text = alert;
    }

    private void ReconnectAll_Click(object sender, RoutedEventArgs e)
    {
        StatusText.Text = LiveText.StatusReconnecting;
        ApplyLayout(rebuild: true);
    }

    // ------------------------------------------------------------ navigazione tra viste

    /// <summary>
    /// Un pulsante della barra laterale è stato selezionato, dall'utente o da <see cref="SelectNav"/>:
    /// nel secondo caso il modello è già sulla vista e la richiesta non ha effetti.
    /// </summary>
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        var target = ReferenceEquals(sender, NavRecordings) ? AppView.Recordings
                   : ReferenceEquals(sender, NavDevice) ? AppView.Device
                   : ReferenceEquals(sender, NavSettings) ? AppView.Settings
                   : ReferenceEquals(sender, NavLayouts) ? AppView.Layouts
                   : AppView.Live;
        ShowView(target);
    }

    /// <summary>
    /// Passa alla vista richiesta, se <see cref="NavigationViewModel"/> dice che si cambia. Uscendo
    /// dal live gli stream vengono chiusi (le altre viste non ne hanno bisogno e le sessioni RTSP
    /// dell'NVR sono contate); rientrando vengono ricreati con la configurazione corrente.
    /// </summary>
    private async void ShowView(AppView view)
    {
        var change = _nav.Navigate(view);
        if (change == null) return;
        Log.Info("MainWindow", $"Vista: {change.From} → {change.To}");
        SelectNav(view);

        switch (change.From)
        {
            case AppView.Live:
                // Ferma motion detection in background: lo Stop può richiedere fino a ~1.5s
                // (chiusura sessioni RTSP + TEARDOWN) e non deve congelare il thread UI
                StopMotionSourceBackground();
                DestroyAllPanels();
                break;
            case AppView.Recordings:
                RecordingsView.OnHidden();
                break;
            case AppView.Device:
                DeviceView.OnHidden();
                break;
        }

        LiveView.Visibility = view == AppView.Live ? Visibility.Visible : Visibility.Collapsed;
        RecordingsView.Visibility = view == AppView.Recordings ? Visibility.Visible : Visibility.Collapsed;
        DeviceView.Visibility = view == AppView.Device ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = view == AppView.Settings ? Visibility.Visible : Visibility.Collapsed;
        LayoutsView.Visibility = view == AppView.Layouts ? Visibility.Visible : Visibility.Collapsed;

        switch (view)
        {
            case AppView.Live:
                // La pagina «Disposizioni» può aver cambiato barra e disposizioni: il modello le rivede
                ShowLayoutOutcome(_layout.EnterLive());
                await RebuildMotionDetectionAsync();
                return;
            case AppView.Layouts:
                LayoutsView.Show(_config, () => _configService.Save(_config), _layout);
                break;
            case AppView.Recordings:
                RecordingsView.Initialize(_config);
                break;
            case AppView.Device:
                DeviceView.Initialize(_config);
                break;
            case AppView.Settings:
                SettingsPanel.LoadSettings(_config);
                break;
        }
        StatusText.Text = NavigationViewModel.Caption(view);
        UpdateStreamStatusBar();
    }

    /// <summary>
    /// Allinea i pulsanti di navigazione alla vista. I loro eventi arrivano a <see cref="ShowView"/>
    /// e non cambiano niente: il modello è già sulla vista.
    /// </summary>
    private void SelectNav(AppView view)
    {
        NavLive.IsChecked = view == AppView.Live;
        NavRecordings.IsChecked = view == AppView.Recordings;
        NavDevice.IsChecked = view == AppView.Device;
        NavSettings.IsChecked = view == AppView.Settings;
        NavLayouts.IsChecked = view == AppView.Layouts;
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // F11 e Esc governano il tutto schermo e hanno la precedenza
        if (e.Key == System.Windows.Input.Key.F11)
        {
            SetFullscreenMode(!_isFullscreenWindow);
            e.Handled = true;
            return;
        }
        if (e.Key == System.Windows.Input.Key.Escape && _isFullscreenWindow)
        {
            SetFullscreenMode(false);
            e.Handled = true;
            return;
        }

        // F1-F5 cambiano vista, salvo a tutto schermo (la regola è del modello)
        int functionKey = e.Key >= Key.F1 && e.Key <= Key.F5 ? e.Key - Key.F1 + 1 : 0;
        if (NavigationViewModel.ViewForFunctionKey(functionKey, _isFullscreenWindow) is AppView view)
        {
            ShowView(view);
            e.Handled = true;
        }

        // Ctrl+1…9 nel dal vivo: le disposizioni della barra, nell'ordine
        int digit = LayoutBar.ShortcutNumber(e.Key, Keyboard.Modifiers);
        if (digit > 0 && _nav.CurrentView == AppView.Live)
        {
            ShowLayoutOutcome(_layout.ChooseShortcut(digit));
            e.Handled = true;
        }
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Log.LogDirectory) { UseShellExecute = true });
        }
        catch (Exception ex) when (ExpectedFailures.IsProcessStart(ex))
        {
            Log.Warning("MainWindow", $"Apertura cartella log fallita: {ex.Message}");
        }
    }

    /// <summary>
    /// Distrugge tutti i pannelli telecamera (rilascia risorse)
    /// </summary>
    private void DestroyAllPanels()
    {
        Log.Debug("MainWindow", "Distruggo tutti i pannelli...");
        foreach (var panel in _cameraPanels.ToList())
            RemovePanel(panel);
        Tiles.ReleaseParked(ReleasePanel);

        // I riquadri si tolgono da soli dalla griglia quando il loro flusso è fermo
        foreach (var empty in _emptyCells) CameraGrid.Children.Remove(empty);
        _emptyCells.Clear();
        _status.ForgetAllStreams();
        CameraGrid.RowDefinitions.Clear();
        CameraGrid.ColumnDefinitions.Clear();
        Log.Debug("MainWindow", "Pannelli distrutti");
    }

    /// <summary>
    /// Esce dalla modalità impostazioni: ricrea i pannelli
    /// </summary>
    private void SettingsPanel_Closed(object sender, SettingsClosedEventArgs e)
    {
        Log.Debug("MainWindow", $"Uscita da impostazioni, salva={e.SaveChanges}, nvrCambiato={e.NvrChanged}");

        if (e.SaveChanges)
        {
            // Salva le modifiche nella configurazione
            SettingsPanel.SaveToConfig(_config);
            _configService.Save(_config);

            // Nomi, canali e visibilità possono essere cambiati: telecamera principale rivista,
            // elenco «Telecamera» rifatto, disposizione con nome deselezionata
            ShowLayoutOutcome(_layout.AfterSettingsSaved());

            // Rilegge la pianificazione della chiusura (orario/attivazione aggiornati)
            SetupScheduledExit();

            // Avviso sonoro: attivazione, file e intervallo aggiornati
            _motionSound.Configure(_config.MotionSound);

            if (e.NvrChanged)
            {
                // IP/credenziali/canali cambiati: aggiorna la status bar; gli URL
                // vengono rigenerati a ogni avvio stream, quindi basta ApplyLayout
                _status.ResetConnection();
                ConnectionInfo.Text = _status.ConnectionText;
            }

            StatusText.Text = LiveText.StatusSettingsSaved;
        }

        // «Salva» senza uscire: il pannello riparte dalla configurazione appena salvata
        if (e.StayOpen)
        {
            SettingsPanel.LoadSettings(_config);
            return;
        }

        // Torna al live: ricrea pannelli e motion detection con la nuova configurazione
        ShowView(NavigationViewModel.ViewAfterSettings);
    }

    /// <summary>
    /// Avvia in background lo smontaggio della sorgente movimento corrente
    /// (chiusura sessioni RTSP + TEARDOWN, o disabilitazione cattura frame) senza
    /// bloccare il thread UI. Salva il Task in <see cref="_motionTeardownTask"/> così
    /// che una successiva ricostruzione possa attenderne il completamento ed evitare
    /// sessioni RTSP doppie sullo stesso canale (limite di connessioni dell'NVR).
    /// </summary>
    private void StopMotionSourceBackground()
    {
        var src = _motionSource;
        var capture = _frameCaptureService;
        if (src != null)
            src.MotionStateChanged -= OnLocalMotionDetected;
        _motionSource = null;
        _frameCaptureService = null;

        if (src == null && capture == null)
            return;

        _motionTeardownTask = Task.Run(() =>
        {
            try
            {
                src?.Dispose();
                capture?.Dispose();
            }
            catch (Exception ex)
            {
                Log.Warning("MainWindow", "Chiusura della sorgente del movimento non riuscita", ex);
            }
        });
    }

    /// <summary>
    /// Ricostruisce da zero la sorgente movimento con le impostazioni aggiornate.
    /// Attende (senza bloccare la UI) che il teardown della sorgente precedente sia
    /// completo prima di riaprire, così un cambio di modalità/canali non crea
    /// sessioni RTSP doppie sullo stesso canale.
    /// </summary>
    private async Task RebuildMotionDetectionAsync()
    {
        Log.Debug("MainWindow", "Ricostruzione motion detection...");

        // Smonta l'eventuale sorgente ancora attiva (di norma già fermata da EnterSettingsMode)
        StopMotionSourceBackground();

        // Attende la chiusura completa delle sessioni precedenti (TEARDOWN inviati)
        try { await _motionTeardownTask; }
        catch (OperationCanceledException) { /* errori di teardown già loggati */ }

        InitializeLocalMotionDetection();
    }

    /// <summary>
    /// Chiusura con teardown ordinato: gli Stop dei player (bloccanti, inviano
    /// il TEARDOWN RTSP che libera gli slot su NVR/telecamere) avvengono in
    /// parallelo su thread in background, MAI sul thread UI dove gli eventi
    /// LibVLC in arrivo creerebbero un deadlock. Timeout + Exit garantiscono
    /// che non restino processi zombie a tenere occupate le connessioni.
    /// </summary>
    /// <summary>Vero quando è Windows a chiudere la sessione (spegnimento/logoff).</summary>
    private bool _sessionEnding;

    /// <summary>
    /// Chiusura richiesta da Windows (WM_QUERYENDSESSION): linee guida Windows,
    /// l'app non deve bloccare lo spegnimento. Teardown con timeout breve (2 s) e
    /// nessun avvio di shutdown.exe (il sistema si sta già spegnendo).
    /// </summary>
    public void RequestSessionEndTeardown()
    {
        _sessionEnding = true;
        _shutdownPcOnExit = false;
        Log.Info("MainWindow", "Fine sessione Windows: teardown rapido");
        Close();
    }

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        // Teardown già in corso: la chiusura vera arriva da Environment.Exit
        e.Cancel = true;
        if (_isShuttingDown) return;
        _isShuttingDown = true;
        App.IsShuttingDown = true; // disattiva il popup del crash handler

        Log.Info("MainWindow", "Chiusura: avvio teardown...");

        // Ricorda dove sta la finestra (prima di nasconderla). A tutto schermo lo stato da
        // ricordare è quello di prima: il tutto schermo all'avvio ha la sua impostazione
        var placement = WindowPlacement.Capture(this,
            _isFullscreenWindow ? _preFullscreenState == WindowState.Maximized : null);
        if (placement != null)
        {
            _config.Window = placement;
            _configService.Save(_config);
        }

        // Niente altri scatti della chiusura programmata durante il teardown
        _scheduleTimer?.Stop();

        // Stacca subito eventi e VideoView (thread UI, operazioni veloci)
        if (_motionSource != null)
            _motionSource.MotionStateChanged -= OnLocalMotionDetected;
        if (_cameraService != null)
            _cameraService.StatusChanged -= OnGlobalStatusChanged;
        foreach (var panel in _cameraPanels.Concat(Tiles.Parked)) panel.Detach();
        RecordingsView.ShutdownPlayback();

        // Nasconde prima le finestre possedute, poi la principale. Ogni VideoView ha
        // una finestra flottante (ForegroundWindow di LibVLCSharp) con la barra del
        // nome: Win32 non nasconde le finestre possedute quando si nasconde l'owner,
        // e LibVLCSharp le chiude solo se Closing non è annullato (qui lo è sempre):
        // senza questo ciclo restano sul desktop per tutto il teardown.
        foreach (Window owned in OwnedWindows)
        {
            owned.Hide();
        }
        Hide();

        var teardown = Task.Run(DisposeStreamingServices);

        Task.Run(async () =>
        {
            // Con Windows in spegnimento il sistema concede pochi secondi: teardown breve
            var completed = await Task.WhenAny(teardown, Task.Delay(TimeSpan.FromSeconds(_sessionEnding ? 2 : 10)));
            if (completed != teardown)
                Log.Warning("MainWindow", "Timeout teardown: uscita forzata");

            // Spegnimento del PC solo a teardown concluso (le sessioni RTSP sono
            // già state chiuse) e subito prima di uscire
            if (_shutdownPcOnExit)
                PcShutdown.Launch();

            // Termina sempre il processo: un'istanza zombie terrebbe occupati
            // gli slot RTSP fino al timeout del firmware
            Environment.Exit(0);
        });
    }

    /// <summary>Chiude le sessioni RTSP del dal vivo e del movimento. Da un thread in background.</summary>
    private void DisposeStreamingServices()
    {
        try
        {
            // Attende un eventuale teardown motion già avviato (es. chiusura mentre
            // si è in impostazioni): le vecchie sessioni devono inviare il TEARDOWN
            try { _motionTeardownTask.Wait(TimeSpan.FromSeconds(_sessionEnding ? 1 : 3)); } catch (AggregateException) { }

            // Prima la sorgente motion (invia il TEARDOWN delle sessioni metadata
            // oppure, in modalità pixel, disabilita la cattura frame mentre il
            // FrameCaptureService è ancora vivo), poi la cattura frame, infine i player
            _motionSource?.Dispose();
            _frameCaptureService?.Dispose();
            _cameraService?.Dispose();
            Log.Info("MainWindow", "Teardown completato");
        }
        catch (Exception ex)
        {
            Log.Warning("MainWindow", "Chiusura delle sessioni non riuscita", ex);
        }
    }

    /// <summary>
    /// Uscita dopo un errore non previsto. Lo stato dell'interfaccia non è più affidabile, quindi
    /// niente di ciò che fa la chiusura normale sui controlli; ma le sessioni RTSP vanno chiuse lo
    /// stesso, o restano appese sul dispositivo. L'uscita è garantita da un limite di tempo che
    /// non dipende da nient'altro.
    /// </summary>
    public void EmergencyTeardownAndExit(int exitCode)
    {
        _isShuttingDown = true;
        var teardown = Task.Run(DisposeStreamingServices);
        Task.Run(async () =>
        {
            if (await Task.WhenAny(teardown, Task.Delay(TimeSpan.FromSeconds(5))) != teardown)
                Log.Warning("MainWindow", "Timeout teardown dopo un errore: uscita forzata");
            Environment.Exit(exitCode);
        });
        // La riproduzione tocca i controlli: ci si prova, e se fallisce l'uscita è già in corso
        Dispatcher.BeginInvoke(RecordingsView.ShutdownPlayback);
    }

    private void LockLayout_Changed(object sender, RoutedEventArgs e)
    {
        if (_layout is null) return;

        var outcome = _layout.SetLocked(!LockLayoutButton.IsChecked.GetValueOrDefault());
        if (!outcome.Changed) return;

        // Aggiorna lo stato drag su tutti i pannelli
        foreach (var panel in _cameraPanels) panel.SetDragEnabled(!_layout.IsLocked);
        ShowLayoutOutcome(outcome);
    }

    private void OnPanelDragStarted(object? sender, int channel)
    {
        Log.Debug("MainWindow", $"Drag iniziato da CH{channel}");
    }

    private void OnPanelDropReceived(object? sender, int sourceChannel)
    {
        if (sender is CameraPanel targetPanel)
            ExchangePanels(sourceChannel, targetPanel.Channel);
    }

    private void OnPanelSwapRequested(object? sender, (int CurrentChannel, int TargetChannel) e) =>
        ExchangePanels(e.CurrentChannel, e.TargetChannel);

    /// <summary>
    /// Scambia due telecamere nella disposizione, trascinando un riquadro su un altro oppure dal
    /// menu di un riquadro. Cosa cambia e come ridisegnare lo decide il modello
    /// (<see cref="LiveLayoutViewModel.Exchange"/>).
    /// </summary>
    private void ExchangePanels(int source, int target)
    {
        var outcome = _layout.Exchange(source, target);
        try
        {
            ShowLayoutOutcome(outcome);
        }
        catch (Exception ex)
        {
            Log.Error("MainWindow", "Scambio dei riquadri non riuscito", ex);
            StatusText.Text = TextLookup.Format(LiveText.StatusSwapError, ex.Message);
        }
    }

    /// <summary>
    /// Scambia le posizioni di due pannelli nella griglia senza ricrearli. Il modello lo chiede
    /// solo nelle disposizioni a celle uguali.
    /// </summary>
    /// <returns>True se lo swap è stato possibile, false se serve ricreare il layout</returns>
    private bool SwapPanelGridPositions(int channel1, int channel2)
    {
        // Trova i due pannelli
        var panel1 = _cameraPanels.FirstOrDefault(p => p.Channel == channel1);
        var panel2 = _cameraPanels.FirstOrDefault(p => p.Channel == channel2);

        if (panel1 == null || panel2 == null)
        {
            Log.Warning("MainWindow", $"SwapPanelGridPositions: pannelli non trovati");
            return false;
        }

        TileGrid.Swap(panel1, panel2);
        return true;
    }
}
