using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.Themes;
using VlcMediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace CamelotView.Controls;

public partial class CameraPanel : UserControl
{
    private CameraService? _cameraService;
    private int _channel;
    private string _cameraName = string.Empty;
    private VlcMediaPlayer? _mediaPlayer;
    /// <summary>Vero da quando il riquadro è stato fermato o staccato: non deve più prendere il player.</summary>
    private bool _released;
    private bool _isDragEnabled;
    private DateTime _lastClickTime = DateTime.MinValue;
    private Point _dragStartPoint;
    private List<CameraConfig> _swapCandidates = new();
    private string? _lastSnapshotPath;
    private DispatcherTimer? _noticeTimer;
    private DispatcherTimer? _audioProbeTimer;
    private int _audioProbeLeft;
    private bool _hasAudioTrack;

    public event EventHandler<int>? FullscreenRequested;
    /// <summary>Richiesta di mettere o togliere il tutto schermo dell'intera finestra (come F11).</summary>
    public event EventHandler? WindowFullscreenRequested;
    public event EventHandler<int>? DragStarted;
    public event EventHandler<int>? DropReceived;
    public event EventHandler<(int CurrentChannel, int TargetChannel)>? SwapRequested;

    public int Channel => _channel;

    /// <summary>
    /// Mette in basso (o riporta in alto) la barra con nome, stato e pulsanti, e sposta di
    /// conseguenza l'area sensibile ai clic sul video.
    /// </summary>
    public void SetTitleBarAtBottom(bool bottom)
    {
        DragHandle.VerticalAlignment = bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        ClickOverlay.Margin = bottom ? new Thickness(0, 0, 0, DragHandle.Height) : new Thickness(0, DragHandle.Height, 0, 0);
    }

    /// <summary>
    /// True se il riquadro è l'unico a video (vista singola): doppio clic e voce di menu
    /// riportano alla disposizione di prima invece di ingrandire.
    /// </summary>
    public bool IsSingleView { get; set; }

    public CameraPanel()
    {
        InitializeComponent();
        // MouseLeftButtonDown e MouseRightButtonDown sono registrati nel XAML
        DragHandle.MouseMove += DragHandle_MouseMove;
        DragHandle.MouseEnter += DragHandle_MouseEnter;
        DragHandle.MouseLeave += DragHandle_MouseLeave;

        // Gestisci drag & drop sulla Grid interna
        OverlayGrid.DragEnter += OverlayGrid_DragEnter;
        OverlayGrid.DragOver += OverlayGrid_DragOver;
        OverlayGrid.Drop += OverlayGrid_Drop;
    }

    private void OverlayGrid_DragEnter(object sender, DragEventArgs e)
    {
        Log.Debug("CameraPanel", $"CH{_channel}: DragEnter");
        e.Effects = _isDragEnabled ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OverlayGrid_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = _isDragEnabled ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OverlayGrid_Drop(object sender, DragEventArgs e)
    {
        Log.Debug("CameraPanel", $"CH{_channel}: Drop ricevuto!");
        if (_isDragEnabled && e.Data.GetDataPresent(typeof(int)))
        {
            var sourceChannel = (int)e.Data.GetData(typeof(int));
            Log.Debug("CameraPanel", $"CH{_channel}: Drop da CH{sourceChannel}");
            if (sourceChannel != _channel)
            {
                DropReceived?.Invoke(this, sourceChannel);
            }
        }
        e.Handled = true;
    }

    public void SetDragEnabled(bool enabled)
    {
        _isDragEnabled = enabled;
        DragIcon.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        DragHandle.Cursor = enabled ? Cursors.SizeAll : Cursors.Arrow;
    }

    public void SetSwapCandidates(List<CameraConfig> candidates)
    {
        _swapCandidates = candidates.Where(c => c.Channel != _channel).ToList();
    }

    private void DragHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isDragEnabled)
        {
            _dragStartPoint = e.GetPosition(this);
        }
    }

    private void DragHandle_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragEnabled) return;
        if (e.LeftButton != MouseButtonState.Pressed) return;

        var currentPoint = e.GetPosition(this);
        var diff = _dragStartPoint - currentPoint;

        // Inizia drag solo se si e' mosso abbastanza (evita drag accidentali)
        if (Math.Abs(diff.X) > 5 || Math.Abs(diff.Y) > 5)
        {
            DragStarted?.Invoke(this, _channel);
            DragDrop.DoDragDrop(this, _channel, DragDropEffects.Move);
        }
    }

    private void DragHandle_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_isDragEnabled)
        {
            DragHandle.Background = ThemeBrushes.OverlayAccent;
        }
    }

    private void DragHandle_MouseLeave(object sender, MouseEventArgs e)
    {
        DragHandle.Background = ThemeBrushes.Overlay;
    }

    private void ClickOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Rileva doppio click manualmente
        var now = DateTime.Now;
        var elapsed = (now - _lastClickTime).TotalMilliseconds;
        Log.Debug("CameraPanel", $"CH{_channel}: Click sinistro, elapsed={elapsed}ms");

        if (elapsed < 400) // Aumentato a 400ms per maggiore tolleranza
        {
            // Doppio click rilevato
            Log.Debug("CameraPanel", $"CH{_channel}: DOPPIO CLICK -> Fullscreen!");
            FullscreenRequested?.Invoke(this, _channel);
            _lastClickTime = DateTime.MinValue;
        }
        else
        {
            _lastClickTime = now;
        }
    }

    private void ClickOverlay_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        ShowContextMenu(e);
    }

    private void DragHandle_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        ShowContextMenu(e);
    }

    private void ShowContextMenu(MouseButtonEventArgs e)
    {
        var contextMenu = new ContextMenu();

        var snapshotItem = new MenuItem { Header = "Istantanea (salva e copia)" };
        snapshotItem.Click += Snapshot_Click;
        contextMenu.Items.Add(snapshotItem);

        var folderItem = new MenuItem { Header = "Apri cartella istantanee" };
        folderItem.Click += OpenSnapshotFolder_Click;
        contextMenu.Items.Add(folderItem);

        var reconnectItem = new MenuItem { Header = "Riconnetti" };
        reconnectItem.Click += Reconnect_Click;
        contextMenu.Items.Add(reconnectItem);

        // Audio: la voce compare solo se il flusso di questa telecamera ha davvero una traccia audio
        var cameraService = _cameraService;
        if (cameraService != null && cameraService.HasAudioTrack(_channel))
        {
            bool listening = cameraService.AudioChannel == _channel;
            var channel = _channel;
            var audioItem = new MenuItem { Header = listening ? "Spegni l'audio" : "Ascolta l'audio di questa telecamera" };
            audioItem.Click += (s, a) => cameraService.SetAudioChannel(listening ? null : channel);
            contextMenu.Items.Add(audioItem);
        }

        contextMenu.Items.Add(new Separator());

        // Due cose diverse: la vista singola ingrandisce QUESTA telecamera, il tutto
        // schermo toglie cornice e barre lasciando a video la disposizione corrente
        var fullscreenItem = new MenuItem { Header = IsSingleView ? "Torna alla disposizione precedente" : "Ingrandisci questa telecamera" };
        fullscreenItem.Click += Fullscreen_Click;
        contextMenu.Items.Add(fullscreenItem);

        bool windowFullscreen = Window.GetWindow(this)?.WindowStyle == WindowStyle.None;
        var windowItem = new MenuItem { Header = windowFullscreen ? "Esci dal tutto schermo (Esc)" : "Tutto schermo (F11)" };
        windowItem.Click += (s, a) => WindowFullscreenRequested?.Invoke(this, EventArgs.Empty);
        contextMenu.Items.Add(windowItem);

        // Aggiungi sottomenu "Scambia con..." se layout sbloccato e ci sono candidati
        if (_isDragEnabled && _swapCandidates.Count > 0)
        {
            contextMenu.Items.Add(new Separator());

            var swapMenu = new MenuItem { Header = "Scambia con..." };
            foreach (var cam in _swapCandidates.OrderBy(c => c.Channel))
            {
                var swapItem = new MenuItem
                {
                    Header = $"CH{cam.Channel}: {cam.Name}",
                    Tag = cam.Channel
                };
                swapItem.Click += SwapItem_Click;
                swapMenu.Items.Add(swapItem);
            }
            contextMenu.Items.Add(swapMenu);
        }

        contextMenu.IsOpen = true;
        e.Handled = true;
    }

    private void SwapItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem menuItem && menuItem.Tag is int targetChannel)
        {
            Log.Debug("CameraPanel", $"CH{_channel}: Swap richiesto con CH{targetChannel}");
            SwapRequested?.Invoke(this, (_channel, targetChannel));
        }
    }

    /// <param name="previousOwner">
    /// Il compito con cui un riquadro appena tolto sta lasciando il player di questo stesso canale
    /// (arresto, poi distacco), o null. Il player di un canale è uno solo: agganciato qui prima
    /// che l'altro riquadro l'abbia staccato, resterebbe senza finestra al momento del distacco e
    /// LibVLC ne aprirebbe una sua sul desktop (succede con «Riconnetti tutto»).
    /// </param>
    public void Initialize(CameraService cameraService, CameraConfig config,
        StreamQuality? resolvedAutoQuality = null, Task? previousOwner = null)
    {
        _cameraService = cameraService;
        _channel = config.Channel;
        _cameraName = config.Name;

        CameraNameText.Text = config.Name;
        ChannelText.Text = $"CH {config.Channel}";

        _cameraService.StatusChanged += OnCameraStatusChanged;
        _cameraService.AudioChannelChanged += OnAudioChannelChanged;

        if (previousOwner is { IsCompleted: false })
            _ = AttachAfterAsync(previousOwner, config.Enabled, resolvedAutoQuality);
        else
            Attach(config.Enabled, resolvedAutoQuality);
    }

    private async Task AttachAfterAsync(Task previousOwner, bool start, StreamQuality? resolvedAutoQuality)
    {
        try
        {
            await previousOwner;
        }
        catch (Exception ex) when (ExpectedFailures.IsVlc(ex))
        {
            Log.Warning("CameraPanel", $"CH{_channel}: il riquadro precedente non ha chiuso bene il flusso: {ex.Message}");
        }
        if (!_released) Attach(start, resolvedAutoQuality);
    }

    private void Attach(bool start, StreamQuality? resolvedAutoQuality)
    {
        _mediaPlayer = _cameraService!.CreatePlayer(_channel);
        VideoPlayer.MediaPlayer = _mediaPlayer;
        UpdateAudioButton();
        if (start) _cameraService.StartStream(_channel, _mediaPlayer, resolvedAutoQuality);
    }

    /// <summary>
    /// Mostra o nasconde ciò che il riquadro sovrappone al video (barra con il nome, messaggi).
    /// Sta in una finestra a parte di LibVLCSharp, che non sparisce quando il riquadro viene
    /// nascosto: per un riquadro fuori dalla disposizione va spenta a mano.
    /// </summary>
    public void SetOverlayVisible(bool visible) =>
        OverlayGrid.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    public void Stop() => _ = StopAsync();

    /// <summary>
    /// Ferma il flusso del riquadro. Il compito finisce quando LibVLC ha davvero fermato il player:
    /// solo allora lo si può staccare dal riquadro (<see cref="Detach"/>) senza che LibVLC, rimasto
    /// con un player attivo e senza finestra, ne apra una sua.
    /// </summary>
    public Task StopAsync()
    {
        _released = true;
        // Stacca prima l'handler: lo Stop genera eventi (Stopped) che non devono
        // più rimbalzare sul Dispatcher di un pannello in smantellamento
        if (_cameraService != null)
        {
            _cameraService.StatusChanged -= OnCameraStatusChanged;
            _cameraService.AudioChannelChanged -= OnAudioChannelChanged;
        }
        _audioProbeTimer?.Stop();
        // Un riquadro che non ha mai avuto il player (aspettava il precedente) non ha niente da
        // fermare: il flusso del canale, se c'è, appartiene a un altro riquadro
        if (_mediaPlayer == null) return Task.CompletedTask;
        // In background: uno Stop di LibVLC sul thread dell'interfaccia può bloccarla per sempre
        return _cameraService?.StopStreamAsync(_channel) ?? Task.CompletedTask;
    }

    /// <summary>
    /// Stacca il pannello da eventi e player SENZA fermare lo stream.
    /// Usato in chiusura applicazione: gli Stop (bloccanti) avvengono poi
    /// in parallelo su thread in background.
    /// </summary>
    public void Detach()
    {
        _released = true;
        if (_cameraService != null)
        {
            _cameraService.StatusChanged -= OnCameraStatusChanged;
            _cameraService.AudioChannelChanged -= OnAudioChannelChanged;
        }
        _audioProbeTimer?.Stop();
        VideoPlayer.MediaPlayer = null;
    }

    public void UpdateTitle(string newName)
    {
        _cameraName = newName;
        _noticeTimer?.Stop();
        _noticeTimer = null;
        CameraNameText.Text = newName;
    }

    public void SetMotionDetected(bool motionDetected)
    {
        // BeginInvoke: una chiamata sincrona da un thread LibVLC/timer può
        // bloccarsi se il thread UI sta a sua volta attendendo LibVLC (deadlock)
        Dispatcher.BeginInvoke(() =>
        {
            if (motionDetected)
            {
                // Motion attivo - icona e bordo rossi
                MotionIcon.Foreground = ThemeBrushes.MotionFrame;
                MotionIcon.ToolTip = "Movimento rilevato!";
                MotionBorder.BorderBrush = ThemeBrushes.MotionFrame;
            }
            else
            {
                // Nessun motion - icona grigia, bordo trasparente
                MotionIcon.Foreground = ThemeBrushes.FgOnVideoDim;
                MotionIcon.ToolTip = "Motion Detection";
                MotionBorder.BorderBrush = Brushes.Transparent;
            }
        });
    }

    private void OnCameraStatusChanged(object? sender, CameraStatusEventArgs e)
    {
        if (e.Channel != _channel) return;

        // BeginInvoke: l'evento arriva da un thread LibVLC mentre il thread UI
        // può essere dentro player.Stop() — un Invoke sincrono qui è il ciclo
        // di deadlock che blocca la chiusura dell'applicazione
        Dispatcher.BeginInvoke(() =>
        {
            switch (e.Status)
            {
                case CameraStatus.Connected:
                    StatusIndicator.Fill = ThemeBrushes.StatusPlaying;
                    DisconnectedMessage.Visibility = Visibility.Collapsed;
                    StartAudioProbe();
                    break;
                case CameraStatus.Connecting:
                    StatusIndicator.Fill = ThemeBrushes.StatusConnecting;
                    DisconnectedMessage.Visibility = Visibility.Collapsed;
                    break;
                case CameraStatus.Error:
                    StatusIndicator.Fill = ThemeBrushes.StatusError;
                    DisconnectedMessage.Text = "Errore - riconnessione automatica...";
                    DisconnectedMessage.Visibility = Visibility.Visible;
                    break;
                case CameraStatus.Disconnected:
                    StatusIndicator.Fill = ThemeBrushes.StatusStopped;
                    DisconnectedMessage.Text = "Disconnesso";
                    DisconnectedMessage.Visibility = Visibility.Visible;
                    break;
            }
        });
    }

    private void VideoPlayer_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        FullscreenRequested?.Invoke(this, _channel);
    }

    /// <summary>
    /// Salva un'istantanea del video in Immagini\CamelotView e la copia negli
    /// appunti, pronta da incollare. Nessuna finestra di conferma: l'esito
    /// compare per qualche secondo al posto del nome della telecamera.
    /// </summary>
    private void Snapshot_Click(object sender, RoutedEventArgs e)
    {
        if (_cameraService == null) return;

        try
        {
            var filePath = SnapshotStore.NewPath(_cameraName, DateTime.Now);
            if (_cameraService.TakeSnapshot(_channel, filePath) && File.Exists(filePath))
            {
                _lastSnapshotPath = filePath;
                var copied = SnapshotStore.CopyToClipboard(filePath);
                Log.Info("CameraPanel", $"CH{_channel}: Istantanea {filePath} (appunti: {copied})");
                ShowNotice(copied ? "Istantanea salvata e copiata negli appunti" : "Istantanea salvata");
            }
            else
            {
                ShowNotice("Istantanea non riuscita (nessun video?)");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning("CameraPanel", $"CH{_channel}: Istantanea non riuscita: {ex.Message}");
            ShowNotice("Istantanea non riuscita");
        }
    }

    // ------------------------------------------------------------------ audio

    /// <summary>Accende l'audio di questo riquadro (spegnendolo sugli altri) o lo spegne.</summary>
    private void Audio_Click(object sender, RoutedEventArgs e)
    {
        var service = _cameraService;
        if (service == null) return;
        service.SetAudioChannel(service.AudioChannel == _channel ? null : _channel);
    }

    private void OnAudioChannelChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(UpdateAudioButton);

    /// <summary>
    /// Il pulsante c'è solo se il flusso ha una traccia audio (o se si sta ascoltando questo
    /// canale: deve restare il modo di spegnere). L'ultima risposta resta valida durante i
    /// riavvii del flusso, così il pulsante non sparisce e ricompare a ogni accensione.
    /// </summary>
    private void UpdateAudioButton()
    {
        bool listening = _cameraService != null && _cameraService.AudioChannel == _channel;
        AudioButton.Visibility = _hasAudioTrack || listening ? Visibility.Visible : Visibility.Collapsed;
        AudioButton.Content = listening ? "\uE767" : "\uE74F";
        AudioButton.Foreground = (Brush)FindResource(listening ? "Brush.Accent" : "Brush.Fg.Primary");
        AudioButton.ToolTip = listening
            ? "Audio acceso: clicca per spegnerlo"
            : "Ascolta l'audio di questa telecamera (spegne quello delle altre)";
    }

    /// <summary>
    /// LibVLC elenca le tracce poco dopo l'inizio della riproduzione, non subito: si guarda
    /// per qualche secondo e ci si ferma alla prima traccia audio trovata.
    /// </summary>
    private void StartAudioProbe()
    {
        _audioProbeLeft = 12;
        if (_audioProbeTimer == null)
        {
            _audioProbeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _audioProbeTimer.Tick += AudioProbe_Tick;
        }
        _audioProbeTimer.Start();
    }

    private void AudioProbe_Tick(object? sender, EventArgs e)
    {
        bool found = _cameraService != null && _cameraService.HasAudioTrack(_channel);
        if (!found && --_audioProbeLeft > 0) return;
        _audioProbeTimer?.Stop();
        _hasAudioTrack = found;
        UpdateAudioButton();
    }

    private void OpenSnapshotFolder_Click(object sender, RoutedEventArgs e)
    {
        SnapshotStore.OpenFolder(_lastSnapshotPath);
    }

    /// <summary>Mostra un avviso per tre secondi al posto del nome della telecamera.</summary>
    private void ShowNotice(string text)
    {
        CameraNameText.Text = text;
        _noticeTimer?.Stop();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (ReferenceEquals(_noticeTimer, timer))
            {
                _noticeTimer = null;
                CameraNameText.Text = _cameraName;
            }
        };
        _noticeTimer = timer;
        timer.Start();
    }

    private void Reconnect_Click(object sender, RoutedEventArgs e)
    {
        _cameraService?.RestartStream(_channel);
    }

    private void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        _ = _cameraService?.StopStreamAsync(_channel);
    }

    private void Fullscreen_Click(object sender, RoutedEventArgs e)
    {
        Log.Debug("CameraPanel", $"CH{_channel}: Fullscreen_Click dal menu");
        FullscreenRequested?.Invoke(this, _channel);
    }
}
