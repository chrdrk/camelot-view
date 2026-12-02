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
    Justification = "WPF window: nobody calls Dispose. The services are disposed in Window_Closing and in StopMotionSourceBackground")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1506:Avoid excessive class coupling", Justification = "Counted debt: depends on too many types, the logic has to move into the services")]
public partial class MainWindow : Window
{
    private readonly ConfigService _configService;
    private readonly AppConfig _config;
    private readonly CameraService? _cameraService;
    private FrameCaptureService? _frameCaptureService; // only in pixel mode
    private IMotionSource? _motionSource;
    private readonly MotionSoundService _motionSound = new();
    private readonly List<CameraPanel> _cameraPanels = new();

    /// <summary>
    /// Layout, main camera, single view, lock, named layouts: the state and the decisions. Here
    /// the controls are aligned and the tiles redrawn. It is null during InitializeComponent,
    /// when the events of the controls carry only the initial values of the XAML.
    /// </summary>
    private readonly LiveLayoutViewModel _layout;

    /// <summary>The cells without a camera of the layout on screen (rebuilt at every change).</summary>
    private readonly List<Border> _emptyCells = new();
    private bool _isShuttingDown;
    /// <summary>
    /// The active view and the rules to change it. It already exists during InitializeComponent:
    /// the XAML selects "Live" and that event arrives here without effects.
    /// </summary>
    private readonly NavigationViewModel _nav = new();
    /// <summary>The status bar: state of the streams on screen, source, last motion.</summary>
    private readonly StatusBarViewModel _status;
    private Task _motionTeardownTask = Task.CompletedTask;
    // Coalescing of the DpiChanged events: a single Win+arrow can raise several of them
    private System.Windows.Threading.DispatcherTimer? _dpiDebounceTimer;

    // ---- Full screen mode (kiosk) ----
    private bool _isFullscreenWindow;
    private WindowStyle _preFullscreenStyle;
    private WindowState _preFullscreenState;
    private ResizeMode _preFullscreenResize;

    // ---- Scheduled exit ----
    private System.Windows.Threading.DispatcherTimer? _scheduleTimer;
    /// <summary>Decides when the scheduled exit fires, starting from the moment of start-up.</summary>
    private readonly ScheduledExitClock _exitClock = new(DateTime.Now);
    /// <summary>Set before Close() when the exit must also shut down the PC.</summary>
    private bool _shutdownPcOnExit;

    public MainWindow()
    {
        try
        {
            Log.Debug("MainWindow", "Constructor starting...");
            InitializeComponent();
            Log.Debug("MainWindow", "InitializeComponent completed");

            // Load the configuration
            _configService = new ConfigService(App.ConfigPathArg);
            _config = _configService.Load();

            // Layout from the configuration; if closed in single view by the double click, it
            // starts again from the previous layout (the model decides)
            _layout = new LiveLayoutViewModel(_config, () => _configService.Save(_config));
            Log.Debug("MainWindow", "Config loaded");

            // First start, or no device given yet: first-run wizard
            // before opening the streams
            if (_configService.IsFirstRun || !_config.IsConfigured)
            {
                Log.Info("MainWindow", "First start: showing the first-run wizard");
                var wizard = new FirstRunDialog(_config);
                if (wizard.ShowDialog() == true)
                {
                    _configService.Save(_config);
                    Log.Info("MainWindow", "Initial configuration saved");
                }
            }

            // Update the info in the status bar
            _status = new StatusBarViewModel(_config);
            ConnectionInfo.Text = _status.ConnectionText;

            // Sound alert on motion
            _motionSound.Configure(_config.MotionSound);

            // The first-run wizard may have changed the cameras: the main one among the visible ones
            _layout.ReviewFocusCamera();

            // Initialize the camera service
            _cameraService = new CameraService(_config);
            _cameraService.StatusChanged += OnGlobalStatusChanged;
            Log.Debug("MainWindow", "CameraService created");

            // "Layout" bar aligned to the model: layout, main camera, lock,
            // saved layouts (none selected at start-up: the current state may not
            // match any of them)
            SyncLayoutControls();
            // A button of the bar or an item of "More ▾": a layout of any kind
            LayoutBarPanel.Chosen += (_, key) => ShowLayoutOutcome(_layout.ChooseEntry(key));
            Log.Debug("MainWindow", $"Layout selected: {_layout.Layout}");
            Log.Debug("MainWindow", "Constructor completed; layout at the first render");

            // The layout (and with it the choice of the Auto quality) is applied at the FIRST RENDER,
            // when the video area has the real size of the monitor the window is on.
            // Doing it here would use the primary-screen fallback, wrong with several monitors.
            ContentRendered += OnFirstContentRendered;
        }
        catch (Exception ex)
        {
            Log.Error("MainWindow", "Error in the constructor", ex);
            throw;
        }
    }

    /// <summary>
    /// The window exists but is not on screen yet: this is the moment to put it back where it was
    /// at the last exit (same screen), so it already appears in the right place.
    /// </summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var saved = _config?.Window;
        if (saved == null) return;

        if (WindowPlacement.Apply(this, saved))
        {
            WindowState = saved.Maximized ? WindowState.Maximized : WindowState.Normal;
            Log.Info("MainWindow", $"Window restored to {saved.Left},{saved.Top} {saved.Width}x{saved.Height} (maximized: {saved.Maximized})");
        }
        else
        {
            Log.Warning("MainWindow", "Saved window position no longer valid (screen disconnected?): default start");
        }
    }

    private bool _firstRenderDone;

    /// <summary>
    /// First render completed: the video area now has the real size of the current
    /// monitor. Only now do we apply the layout (correct Auto quality) and start
    /// motion and enumeration.
    /// </summary>
    private void OnFirstContentRendered(object? sender, EventArgs e)
    {
        if (_firstRenderDone) return;
        _firstRenderDone = true;

        // Full screen at start-up: from the setting or from the command line (--fullscreen/--kiosk).
        // It is independent of the start with Windows.
        if (App.StartFullscreenArg || _config.StartFullscreen)
        {
            Log.Info("Kiosk", $"Starting in full screen (argument={App.StartFullscreenArg}, setting={_config.StartFullscreen})");
            SetFullscreenMode(true);
        }

        SetupScheduledExit();

        // Start with Windows: waits for the network to be ready before connecting
        var delay = App.AutostartArg ? Math.Clamp(_config.AutostartDelaySeconds, 0, 600) : 0;
        if (delay > 0)
        {
            Log.Info("Autostart", $"Start with Windows: connecting to the NVR in {delay} s");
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
                Log.Info("Autostart", "Wait over: starting the streams");
                StartStreamsAfterFirstRender();
            };
            timer.Start();
            return;
        }

        StartStreamsAfterFirstRender();
    }

    /// <summary>Start of the streams, of the motion and of the quality enumeration after the first render.</summary>
    private void StartStreamsAfterFirstRender()
    {
        ApplyLayout();
        InitializeLocalMotionDetection();
        StartStreamEnumerationIfNeeded();
    }

    // ------------------------------------------------------------ "Layout" bar and model

    /// <summary>
    /// Shows the outcome of an operation of the model: controls aligned, tiles redrawn or moved,
    /// text in the status bar. An outcome without changes does nothing: that is the case of the
    /// events that the controls aligned here fire.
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
    /// Aligns the "Layout" bar to the state of the model. The controls that change fire their
    /// events, which reach the model as requests for the state it is already in: no effect.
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
    /// The window has moved to a monitor with a different DPI scaling (e.g. from 4K@150% to
    /// 1440p@125%): the tiles change physical size, so we recompute the Auto quality
    /// by applying the layout again. (Between monitors with the SAME scaling the
    /// recomputation does not fire: in that case changing layout once is enough.)
    /// </summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (!_firstRenderDone || _isShuttingDown || _cameraService == null
            || CameraGrid.Visibility != Visibility.Visible)
            return;

        Log.Info("MainWindow", $"Monitor change (scaling {oldDpi.DpiScaleX:P0} -> {newDpi.DpiScaleX:P0}): debouncing the Auto quality recomputation");

        // NO teardown/rebuild here: it was the cause of the freeze (the blocking
        // player.Stop() calls ran in sequence on the UI thread). Only a debounce, then
        // a recomputation that restarts in the background only the channels whose Auto
        // quality really changes. A Win+arrow can emit several DpiChanged in a row.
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
    /// After a monitor change (different DPI scaling) the grid and the channels shown
    /// are identical: only the physical size of the cells changes. So panels and
    /// VideoViews are NOT rebuilt; the "Auto" quality is recomputed for each visible
    /// channel and only the one whose choice changes is restarted (in the background).
    /// The channels with unchanged quality stay untouched: no black, no freeze.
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
            if (newQuality == null) continue; // manual quality (Main/Sub): left alone

            // Default consistent with StartStreamInternal when "Auto" has never been resolved
            var current = _cameraService.GetResolvedQuality(cam.Channel) ?? StreamQuality.MainStream;
            if (newQuality.Value == current) continue; // no change: stream untouched

            Log.Info("MainWindow", $"CH{cam.Channel}: Auto quality {current} -> {newQuality.Value} after monitor change, restarting the stream");
            _cameraService.RestartStreamWithQuality(cam.Channel, newQuality.Value);
            restarted++;
        }

        Log.Info("MainWindow", $"Monitor change: {restarted} streams restarted for the new Auto quality (the others unchanged)");
    }

    /// <summary>
    /// Initializes the local motion detection service (frame analysis)
    /// Uses frame capture in memory - zero writes to disk
    /// </summary>
    private void InitializeLocalMotionDetection()
    {
        if (!_config.IsConfigured) return;

        try
        {
            // Create the source according to the configured mode
            _motionSource = CreateMotionSource();
            _motionSource.MotionStateChanged += OnLocalMotionDetected;

            // Start monitoring only for enabled cameras with motion active
            var channelsToMonitor = _config.Cameras
                .Where(c => c.Enabled && c.MotionDetectionEnabled && _config.HasSource(c.Channel))
                .Select(c => c.Channel);

            _motionSource.Start(channelsToMonitor);

            // Per-channel sensitivity (relevant only for the pixel source)
            foreach (var cam in _config.Cameras.Where(c => c.MotionDetectionEnabled))
            {
                _motionSource.SetChannelSensitivity(cam.Channel, cam.MotionSensitivity);
            }
        }
        catch (Exception ex)
        {
            Log.Error("MainWindow", "Starting the motion detection failed", ex);
        }
    }

    /// <summary>
    /// Creates the motion source according to the configuration:
    /// "pixel" uses the local frame analysis, any other value (default) uses
    /// the native events of the NVR via ONVIF metadata.
    /// </summary>
    private IMotionSource CreateMotionSource()
    {
        if (string.Equals(_config.MotionDetectionMode, "pixel", StringComparison.OrdinalIgnoreCase))
        {
            Log.Info("MainWindow", "Motion detection: PIXEL mode (local frame analysis)");
            _frameCaptureService = new FrameCaptureService(_config);
            return new MotionDetectionService(_frameCaptureService)
            {
                AnalysisIntervalMs = 500,
                MotionThreshold = 0.02,
                PixelDiffThreshold = 25,
                MotionCooldownMs = 3000
            };
        }

        Log.Info("MainWindow", "Motion detection: METADATA mode (native NVR events)");
        return new MetadataMotionSource(_config);
    }

    /// <summary>
    /// Handles the local motion detection
    /// </summary>
    private void OnLocalMotionDetected(object? sender, MotionEventArgs e)
    {
        // Sound alert: right away, from the event's thread (it does not wait for the UI thread).
        // Only at the start of the motion; activation and interval are handled by the service.
        if (e.IsMotionDetected)
            _motionSound.NotifyMotion();

        // BeginInvoke: the event comes from a network/timer thread; a
        // synchronous call can cross with Stop() on the UI thread (deadlock)
        Dispatcher.BeginInvoke(() =>
        {
            // Red border on the panel, if the channel is currently shown
            var panel = _cameraPanels.FirstOrDefault(p => p.Channel == e.Channel);
            panel?.SetMotionDetected(e.IsMotionDetected);

            // Status bar: always, even if the channel is not in the current layout
            _status.ShowMotion(e.Channel, e.IsMotionDetected, e.Timestamp);
            MotionStatusText.Text = _status.MotionText;
            MotionStatusText.Foreground = (System.Windows.Media.Brush)FindResource(_status.IsMotionActive ? "Brush.Motion" : "Brush.Fg.Muted");
        });
    }

    private void OpenSettingsFromEmptyState_Click(object sender, RoutedEventArgs e) => ShowView(AppView.Settings);

    /// <summary>
    /// Shows a layout. The tiles of the cameras that stay on screen are kept, with their stream
    /// open, and only moved; the ones that leave are closed and the ones that enter are opened.
    /// A kept stream restarts only if, as the tile changes size, the "Auto" quality chooses
    /// the other stream.
    /// </summary>
    /// <param name="rebuild">True to close and reopen everything (reconnection asked by the user).</param>
    private void ApplyLayout(bool rebuild = false)
    {
        // No device configured: no tiles and no connections, only the invitation
        NotConfiguredPanel.Visibility = _config.IsConfigured ? Visibility.Collapsed : Visibility.Visible;
        if (rebuild || !_config.IsConfigured) DestroyAllPanels();
        if (!_config.IsConfigured) return;

        // Reset the counter to avoid accumulated delays
        _cameraService?.ResetStreamStartCounter();

        // The layout on screen, built-in or custom (the model computes it)
        LayoutDefinition layout = _layout.BuildDefinition();

        // Away with the tiles of the cameras that are not in this layout
        var shown = layout.Cells.Where(c => c.CameraChannel.HasValue).Select(c => c.CameraChannel!.Value).ToHashSet();
        // (entering the single view they are set aside with the stream open, for the return)
        foreach (var panel in _cameraPanels.Where(panel => !shown.Contains(panel.Channel)).ToList())
            RemovePanel(panel, park: _layout.IsSingleView);

        // Rows, columns and empty cells are rebuilt from scratch: they have nothing to keep
        foreach (var empty in _emptyCells) CameraGrid.Children.Remove(empty);
        _emptyCells.Clear();
        TileGrid.SetSize(CameraGrid, layout.Rows, layout.Columns);

        int kept = 0;
        foreach (var cell in layout.Cells)
        {
            if (cell.CameraChannel.HasValue) kept += PlaceCamera(layout, cell) ? 1 : 0;
            else _emptyCells.Add(TileGrid.AddEmpty(CameraGrid, cell));
        }

        StatusText.Text = TextLookup.Format(TextLookup.Plural(_cameraPanels.Count, LiveText.StatusLayoutShownOne, LiveText.StatusLayoutShownMany), layout.Name, _cameraPanels.Count);
        Log.Debug("MainWindow", $"Layout {_layout.LogName}: {_cameraPanels.Count} tiles, {kept} kept with the stream open");
        UpdateStreamStatusBar();
    }

    /// <summary>
    /// Puts the camera of a cell in its slot: reuses the tile if it already exists, otherwise
    /// creates it (and opens the stream). Returns true if the tile already existed.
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
            // The tile has become bigger than the open stream can carry: switch to the main stream.
            // The opposite is not done: a tile that became small is not worth an interruption
            Log.Info("MainWindow", $"CH{cameraConfig.Channel}: Auto quality -> {wanted} in the new layout, restarting the stream");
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
        // If a tile of the same channel is still releasing the player, this one takes it afterwards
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
    /// Removes a tile from the layout. Usually the stream closes; with
    /// <paramref name="park"/> it stays open and hidden for a while (<see cref="TileLifetime"/>), unless
    /// it is the one being listened to: nobody wants audio that goes on without video.
    /// </summary>
    private void RemovePanel(CameraPanel panel, bool park = false)
    {
        _cameraPanels.Remove(panel);
        if (park && _cameraService?.AudioChannel != panel.Channel) Tiles.Park(panel, ReleasePanel);
        else ReleasePanel(panel);
    }

    /// <summary>Closes the stream of a tile already out of the layout and removes it from the window.</summary>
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

    /// <summary>Takes back, if there is one, the tile set aside for that channel: its stream is still open.</summary>
    private CameraPanel? Unpark(int channel)
    {
        var panel = Tiles.Unpark(channel);
        if (panel != null) _cameraPanels.Add(panel);
        return panel;
    }

    private TileLifetime? _tiles;
    private TileLifetime Tiles => _tiles ??= new TileLifetime(CameraGrid);

    /// <summary>
    /// For the cameras in "Auto" mode, chooses the quality from the estimated physical
    /// width of the tile in the current layout. Returns null for the cameras
    /// with manual quality (Main/Sub), which must not be overwritten.
    /// </summary>
    private StreamQuality? ResolveAutoQuality(CameraConfig cam, LayoutDefinition layout, CellDefinition cell)
    {
        if (cam.StreamQuality != StreamQuality.Auto)
            return null;

        // Size of the video area in physical pixels (takes the DPI scaling into account)
        double areaWdip = CameraGrid.ActualWidth > 0 ? CameraGrid.ActualWidth : SystemParameters.PrimaryScreenWidth;
        double areaHdip = CameraGrid.ActualHeight > 0 ? CameraGrid.ActualHeight : SystemParameters.PrimaryScreenHeight;
        double dpiScale = 1.0;
        try { dpiScale = System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX; } catch (InvalidOperationException) { }

        int effectiveWidthPx = TileGeometry.EffectiveVideoWidthPx(areaWdip, areaHdip, dpiScale,
            layout.Columns, layout.Rows, cell.ColumnSpan, cell.RowSpan, TileGeometry.VideoAspect(cam));

        var chosen = cam.ChooseQuality(effectiveWidthPx, _config.AutoQualityTolerance);
        Log.Debug("Auto", $"CH{cam.Channel}: area {(int)areaWdip}x{(int)areaHdip} at scale {dpiScale:F2}, " +
            $"tile {cell.ColumnSpan}x{cell.RowSpan} of {layout.Columns}x{layout.Rows}, video {effectiveWidthPx} px wide -> {chosen}");
        return chosen;
    }

    /// <summary>
    /// Has the resolutions of the streams missing from the configuration detected once, in the
    /// background (<see cref="StreamEnumeration"/>): from the next time the "Auto" quality uses the real data.
    /// </summary>
    private void StartStreamEnumerationIfNeeded()
    {
        var missing = StreamEnumeration.Missing(_config);
        var service = _cameraService;
        if (missing.Count == 0 || service == null) return;

        Task.Run(async () =>
        {
            // Let the live streams settle before making other requests to the device
            await Task.Delay(TimeSpan.FromSeconds(20));
            bool changed = await StreamEnumeration.DetectAsync(_config, missing, service, () => _isShuttingDown || _cameraService == null);
            if (changed && !_isShuttingDown) _configService.Save(_config);
        });
    }

    // ------------------------------------------------------------ requests to change the layout
    //
    // Each handler takes the request to the model with the method of whoever makes it (the effects
    // differ: see LiveLayoutViewModel) and shows the outcome. The events that arrive while the window
    // aligns the controls become requests for the state already in force, and the model answers "nothing".

    private void FocusCamera_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_layout is null) return;
        if (FocusCameraCombo.SelectedItem is ComboBoxItem { Tag: int channel })
            ShowLayoutOutcome(_layout.ChooseFocusCamera(channel));
    }

    /// <summary>Double click on a tile: single view of that camera, or return to the previous layout.</summary>
    private void OnFullscreenRequested(object? sender, int channel)
    {
        Log.Debug("MainWindow", $"OnFullscreenRequested CH{channel}");
        ShowLayoutOutcome(_layout.ToggleSingleView(channel));
    }

    // ------------------------------------------------------------ full screen (kiosk)

    /// <summary>
    /// Enters/leaves the full screen mode: no window frame, no side bar, toolbar
    /// or status bar; only the video tiles remain. The previous state of the
    /// window is stored and restored on exit.
    /// </summary>
    private void SetFullscreenMode(bool enable)
    {
        if (enable == _isFullscreenWindow) return;

        if (enable)
        {
            // Full screen makes sense only on the live view
            if (_nav.ViewForFullscreen() is AppView view) ShowView(view);

            // Hint before hiding the status bar (it stays visible on exit)
            StatusText.Text = LiveText.StatusFullscreenHint;

            _preFullscreenStyle = WindowStyle;
            _preFullscreenState = WindowState;
            _preFullscreenResize = ResizeMode;

            NavRail.Visibility = Visibility.Collapsed;
            NavColumn.Width = new GridLength(0);
            LiveToolbar.Visibility = Visibility.Collapsed;
            StatusBarBorder.Visibility = Visibility.Collapsed;

            // From Maximized the taskbar is not covered: go through Normal
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;

            _isFullscreenWindow = true;
            FullscreenWindowButton.Content = LiveText.FullscreenExitButton;
            Log.Info("Kiosk", "Full screen mode on");
        }
        else
        {
            // As on entry: go through Normal, otherwise a maximized window
            // without a frame can stay above the taskbar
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
            Log.Info("Kiosk", "Full screen mode off");
        }

        // The tiles have changed size: the "Auto" choice between main and sub stream
        // has to be made again (once the layout is redrawn), restarting only those that change
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(RecomputeAutoQualityForDpiChange));
    }

    private void FullscreenWindow_Click(object sender, RoutedEventArgs e)
    {
        SetFullscreenMode(!_isFullscreenWindow);
    }

    // ------------------------------------------------------------ performance test

    private Windows.PerformanceTestWindow? _performanceWindow;

    /// <summary>
    /// Starts the performance test on the layout on screen. It measures in full screen, because
    /// that is how the app is used: if it was not, it enters it and leaves it when the test is closed.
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

        // The window opens after the full screen layout has been redrawn and the "Auto"
        // quality reviewed: the test measures what is really seen in steady state
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() => OpenPerformanceWindow(enteredFullscreen)));
    }

    private void OpenPerformanceWindow(bool enteredFullscreen)
    {
        if (_performanceWindow != null || _cameraService == null || _isShuttingDown) return;

        var cameras = _cameraPanels
            .Select(p => (p.Channel, Name: _config.Cameras.FirstOrDefault(c => c.Channel == p.Channel)?.Name ?? $"CH{p.Channel}"))
            .ToList();
        Log.Info("PerformanceTest", $"Starting the test on {cameras.Count} cameras (layout {_layout.Layout}, " +
                          $"decoding on the {(_cameraService.UsesHardwareDecoding ? "graphics card" : "processor")})");

        var window = new Windows.PerformanceTestWindow(_cameraService, cameras) { Owner = this };
        window.Closed += (s, a) =>
        {
            _performanceWindow = null;
            if (enteredFullscreen && !_isShuttingDown) SetFullscreenMode(false);
        };
        _performanceWindow = window;
        window.Show();
    }

    /// <summary>"Full screen" item of a tile's menu: like F11.</summary>
    private void OnPanelWindowFullscreenRequested(object? sender, EventArgs e)
    {
        SetFullscreenMode(!_isFullscreenWindow);
    }

    // ------------------------------------------------------------ scheduled exit

    /// <summary>
    /// (Re)configures the timer of the scheduled exit according to the current
    /// configuration. Must be called again after every save of the settings.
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
            Log.Info("ScheduledExit", $"Scheduled exit active: every day at " +
                              $"{time.Hours:D2}:{time.Minutes:D2} (shut down PC: {cfg.ShutdownPc})");
        }
        else
        {
            _scheduleTimer.Stop();
            Log.Info("ScheduledExit", "Scheduled exit disabled");
        }
    }

    /// <summary>Every 30 seconds asks <see cref="ScheduledExitClock"/> whether it is time to warn or to exit.</summary>
    private void OnScheduleTick(object? sender, EventArgs e)
    {
        if (_isShuttingDown) return;

        var cfg = _config.ScheduledExit;
        switch (_exitClock.Check(cfg, DateTime.Now))
        {
            case ScheduledExitAction.Warn:
                StatusText.Text = TextLookup.Format(LiveText.StatusScheduledExitWarning, cfg.Time);
                Log.Info("ScheduledExit", $"Warning shown: scheduled exit at {cfg.Time}");
                break;

            case ScheduledExitAction.Exit:
                _shutdownPcOnExit = cfg.ShutdownPc;
                Log.Info("ScheduledExit", $"Scheduled time {cfg.Time} reached: clean exit of the application (shut down PC: {cfg.ShutdownPc})");
                // Same path as the manual exit: Window_Closing closes the RTSP sessions
                Close();
                break;
        }
    }

    private void OnGlobalStatusChanged(object? sender, CameraStatusEventArgs e)
    {
        // BeginInvoke: the event comes from a LibVLC thread (see CameraPanel)
        Dispatcher.BeginInvoke(() =>
        {
            _status.SetStreamStatus(e.Channel, e.Status);
            UpdateStreamStatusBar();
        });
    }

    /// <summary>
    /// Updates the dot and the stream counter in the status bar from the last known
    /// state of the channels currently shown (the computation is <see cref="StatusBarViewModel"/>'s).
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

    // ------------------------------------------------------------ navigation between views

    /// <summary>
    /// A button of the side bar has been selected, by the user or by <see cref="SelectNav"/>:
    /// in the second case the model is already on the view and the request has no effect.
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
    /// Switches to the requested view, if <see cref="NavigationViewModel"/> says it changes. Leaving
    /// the live view the streams are closed (the other views do not need them and the RTSP sessions
    /// of the NVR are counted); coming back they are recreated with the current configuration.
    /// </summary>
    private async void ShowView(AppView view)
    {
        var change = _nav.Navigate(view);
        if (change == null) return;
        Log.Info("MainWindow", $"View: {change.From} → {change.To}");
        SelectNav(view);

        switch (change.From)
        {
            case AppView.Live:
                // Stop the motion detection in the background: the Stop can take up to ~1.5s
                // (closing of the RTSP sessions + TEARDOWN) and must not freeze the UI thread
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
                // The "Layouts" page may have changed bar and layouts: the model reviews them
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
    /// Aligns the navigation buttons to the view. Their events reach <see cref="ShowView"/>
    /// and change nothing: the model is already on the view.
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
        // F11 and Esc govern the full screen and take precedence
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

        // F1-F5 change view, except in full screen (the rule belongs to the model)
        int functionKey = e.Key >= Key.F1 && e.Key <= Key.F5 ? e.Key - Key.F1 + 1 : 0;
        if (NavigationViewModel.ViewForFunctionKey(functionKey, _isFullscreenWindow) is AppView view)
        {
            ShowView(view);
            e.Handled = true;
        }

        // Ctrl+1…9 in the live view: the layouts of the bar, in order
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
            Log.Warning("MainWindow", $"Opening the log folder failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Destroys all the camera panels (releases resources)
    /// </summary>
    private void DestroyAllPanels()
    {
        Log.Debug("MainWindow", "Destroying all the panels...");
        foreach (var panel in _cameraPanels.ToList())
            RemovePanel(panel);
        Tiles.ReleaseParked(ReleasePanel);

        // The tiles remove themselves from the grid when their stream is stopped
        foreach (var empty in _emptyCells) CameraGrid.Children.Remove(empty);
        _emptyCells.Clear();
        _status.ForgetAllStreams();
        CameraGrid.RowDefinitions.Clear();
        CameraGrid.ColumnDefinitions.Clear();
        Log.Debug("MainWindow", "Panels destroyed");
    }

    /// <summary>
    /// Leaves the settings mode: recreates the panels
    /// </summary>
    private void SettingsPanel_Closed(object sender, SettingsClosedEventArgs e)
    {
        Log.Debug("MainWindow", $"Leaving settings, save={e.SaveChanges}, nvrChanged={e.NvrChanged}");

        if (e.SaveChanges)
        {
            // Save the changes into the configuration
            SettingsPanel.SaveToConfig(_config);
            _configService.Save(_config);

            // Names, channels and visibility may have changed: main camera reviewed,
            // "Camera" list rebuilt, named layout deselected
            ShowLayoutOutcome(_layout.AfterSettingsSaved());

            // Reread the exit schedule (time/activation updated)
            SetupScheduledExit();

            // Sound alert: activation, file and interval updated
            _motionSound.Configure(_config.MotionSound);

            if (e.NvrChanged)
            {
                // IP/credentials/channels changed: update the status bar; the URLs
                // are regenerated at every stream start, so ApplyLayout is enough
                _status.ResetConnection();
                ConnectionInfo.Text = _status.ConnectionText;
            }

            StatusText.Text = LiveText.StatusSettingsSaved;
        }

        // "Save" without leaving: the panel starts again from the configuration just saved
        if (e.StayOpen)
        {
            SettingsPanel.LoadSettings(_config);
            return;
        }

        // Back to the live view: recreate panels and motion detection with the new configuration
        ShowView(NavigationViewModel.ViewAfterSettings);
    }

    /// <summary>
    /// Starts in the background the teardown of the current motion source
    /// (closing of the RTSP sessions + TEARDOWN, or disabling of the frame capture) without
    /// blocking the UI thread. Stores the Task in <see cref="_motionTeardownTask"/> so
    /// that a later rebuild can wait for its completion and avoid
    /// duplicate RTSP sessions on the same channel (connection limit of the NVR).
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
                Log.Warning("MainWindow", "Closing the motion source failed", ex);
            }
        });
    }

    /// <summary>
    /// Rebuilds the motion source from scratch with the updated settings.
    /// Waits (without blocking the UI) for the teardown of the previous source to be
    /// complete before reopening, so a change of mode/channels does not create
    /// duplicate RTSP sessions on the same channel.
    /// </summary>
    private async Task RebuildMotionDetectionAsync()
    {
        Log.Debug("MainWindow", "Rebuilding the motion detection...");

        // Tear down any source still active (normally ShowView already stopped it when leaving the live view)
        StopMotionSourceBackground();

        // Wait for the previous sessions to close completely (TEARDOWNs sent)
        try { await _motionTeardownTask; }
        catch (OperationCanceledException) { /* never cancelled today; the teardown logs its own errors and does not throw */ }

        InitializeLocalMotionDetection();
    }

    /// <summary>True when it is Windows that ends the session (shutdown/logoff).</summary>
    private bool _sessionEnding;

    /// <summary>
    /// Exit requested by Windows (WM_QUERYENDSESSION): Windows guidelines,
    /// the app must not block the shutdown. Teardown with a short timeout (2 s) and
    /// no start of shutdown.exe (the system is already shutting down).
    /// </summary>
    public void RequestSessionEndTeardown()
    {
        _sessionEnding = true;
        _shutdownPcOnExit = false;
        Log.Info("MainWindow", "Windows session ending: quick teardown");
        Close();
    }

    /// <summary>
    /// Exit with an ordered teardown: the Stops of the players (blocking, they send the RTSP
    /// TEARDOWN that frees the slots on NVR/cameras) run in parallel on a background thread,
    /// never on the UI thread, where a Stop waiting for the video output, which waits for the
    /// window, would hang the program. A timeout and <see cref="Environment.Exit(int)"/>
    /// guarantee that no zombie process remains holding the connections.
    /// </summary>
    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        // Teardown already in progress: the real exit comes from Environment.Exit
        e.Cancel = true;
        if (_isShuttingDown) return;
        _isShuttingDown = true;
        App.IsShuttingDown = true; // disables the popup of the crash handler

        Log.Info("MainWindow", "Exit: starting teardown...");

        // Remember where the window is (before hiding it). In full screen the state to
        // remember is the one before it: full screen at start-up has its own setting
        var placement = WindowPlacement.Capture(this,
            _isFullscreenWindow ? _preFullscreenState == WindowState.Maximized : null);
        if (placement != null)
        {
            _config.Window = placement;
            _configService.Save(_config);
        }

        // No further firing of the scheduled exit during the teardown
        _scheduleTimer?.Stop();

        // Detach events and VideoViews right away (UI thread, fast operations)
        if (_motionSource != null)
            _motionSource.MotionStateChanged -= OnLocalMotionDetected;
        if (_cameraService != null)
            _cameraService.StatusChanged -= OnGlobalStatusChanged;
        foreach (var panel in _cameraPanels.Concat(Tiles.Parked)) panel.Detach();
        RecordingsView.ShutdownPlayback();

        // Hide the owned windows first, then the main one. Every VideoView has
        // a floating window (LibVLCSharp's ForegroundWindow) with the name
        // bar: Win32 does not hide the owned windows when the owner is hidden,
        // and LibVLCSharp closes them only if Closing is not cancelled (here it always is):
        // without this loop they stay on the desktop for the whole teardown.
        foreach (Window owned in OwnedWindows)
        {
            owned.Hide();
        }
        Hide();

        var teardown = Task.Run(DisposeStreamingServices);

        Task.Run(async () =>
        {
            // With Windows shutting down the system grants few seconds: short teardown
            var completed = await Task.WhenAny(teardown, Task.Delay(TimeSpan.FromSeconds(_sessionEnding ? 2 : 10)));
            if (completed != teardown)
                Log.Warning("MainWindow", "Teardown timeout: forced exit");

            // Shutdown of the PC only once the teardown is over (the RTSP sessions have
            // already been closed) and right before exiting
            if (_shutdownPcOnExit)
                PcShutdown.Launch();

            // Always terminate the process: a zombie instance would hold
            // the RTSP slots until the firmware's timeout
            Environment.Exit(0);
        });
    }

    /// <summary>Closes the RTSP sessions of the live view and of the motion. From a background thread.</summary>
    private void DisposeStreamingServices()
    {
        try
        {
            // Wait for a motion teardown already started (e.g. exit while in
            // the settings): the old sessions must send the TEARDOWN
            try { _motionTeardownTask.Wait(TimeSpan.FromSeconds(_sessionEnding ? 1 : 3)); } catch (AggregateException) { }

            // First the motion source (sends the TEARDOWN of the metadata sessions
            // or, in pixel mode, disables the frame capture while the
            // FrameCaptureService is still alive), then the frame capture, finally the players
            _motionSource?.Dispose();
            _frameCaptureService?.Dispose();
            _cameraService?.Dispose();
            Log.Info("MainWindow", "Teardown completed");
        }
        catch (Exception ex)
        {
            Log.Warning("MainWindow", "Closing the sessions failed", ex);
        }
    }

    /// <summary>
    /// Exit after an unexpected error. The state of the interface is no longer reliable, so
    /// nothing of what the normal exit does on the controls; but the RTSP sessions must be closed
    /// all the same, or they stay hanging on the device. The exit is guaranteed by a time limit
    /// that depends on nothing else.
    /// </summary>
    public void EmergencyTeardownAndExit(int exitCode)
    {
        _isShuttingDown = true;
        var teardown = Task.Run(DisposeStreamingServices);
        Task.Run(async () =>
        {
            if (await Task.WhenAny(teardown, Task.Delay(TimeSpan.FromSeconds(5))) != teardown)
                Log.Warning("MainWindow", "Teardown timeout after an error: forced exit");
            Environment.Exit(exitCode);
        });
        // The playback touches the controls: it is attempted, and if it fails the exit is already under way
        Dispatcher.BeginInvoke(RecordingsView.ShutdownPlayback);
    }

    private void LockLayout_Changed(object sender, RoutedEventArgs e)
    {
        if (_layout is null) return;

        var outcome = _layout.SetLocked(!LockLayoutButton.IsChecked.GetValueOrDefault());
        if (!outcome.Changed) return;

        // Update the drag state on all the panels
        foreach (var panel in _cameraPanels) panel.SetDragEnabled(!_layout.IsLocked);
        ShowLayoutOutcome(outcome);
    }

    private void OnPanelDragStarted(object? sender, int channel)
    {
        Log.Debug("MainWindow", $"Drag started from CH{channel}");
    }

    private void OnPanelDropReceived(object? sender, int sourceChannel)
    {
        if (sender is CameraPanel targetPanel)
            ExchangePanels(sourceChannel, targetPanel.Channel);
    }

    private void OnPanelSwapRequested(object? sender, (int CurrentChannel, int TargetChannel) e) =>
        ExchangePanels(e.CurrentChannel, e.TargetChannel);

    /// <summary>
    /// Swaps two cameras in the layout, by dragging a tile onto another or from the
    /// menu of a tile. What changes and how to redraw is decided by the model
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
            Log.Error("MainWindow", "Swapping the tiles failed", ex);
            StatusText.Text = TextLookup.Format(LiveText.StatusSwapError, ex.Message);
        }
    }

    /// <summary>
    /// Swaps the positions of two panels in the grid without recreating them. The model asks for
    /// it only in the layouts with equal cells.
    /// </summary>
    /// <returns>True if the swap was possible, false if the layout has to be recreated</returns>
    private bool SwapPanelGridPositions(int channel1, int channel2)
    {
        // Find the two panels
        var panel1 = _cameraPanels.FirstOrDefault(p => p.Channel == channel1);
        var panel2 = _cameraPanels.FirstOrDefault(p => p.Channel == channel2);

        if (panel1 == null || panel2 == null)
        {
            Log.Warning("MainWindow", $"SwapPanelGridPositions: panels not found");
            return false;
        }

        TileGrid.Swap(panel1, panel2);
        return true;
    }
}
