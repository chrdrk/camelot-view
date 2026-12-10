using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CamelotView.Localization;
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
    /// <summary>True from when the tile was stopped or detached: it must no longer take the player.</summary>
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
    /// <summary>Request to turn on or off the full screen of the whole window (like F11).</summary>
    public event EventHandler? WindowFullscreenRequested;
    public event EventHandler<int>? DragStarted;
    public event EventHandler<int>? DropReceived;
    public event EventHandler<(int CurrentChannel, int TargetChannel)>? SwapRequested;

    public int Channel => _channel;

    /// <summary>
    /// Moves to the bottom (or back to the top) the bar with name, state and buttons, and moves
    /// accordingly the area of the video that responds to clicks.
    /// </summary>
    public void SetTitleBarAtBottom(bool bottom)
    {
        DragHandle.VerticalAlignment = bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        ClickOverlay.Margin = bottom ? new Thickness(0, 0, 0, DragHandle.Height) : new Thickness(0, DragHandle.Height, 0, 0);
    }

    /// <summary>
    /// True if the tile is the only one on screen (single view): double click and menu item
    /// go back to the previous layout instead of enlarging.
    /// </summary>
    public bool IsSingleView { get; set; }

    public CameraPanel()
    {
        InitializeComponent();
        // MouseLeftButtonDown and MouseRightButtonDown are registered in the XAML
        DragHandle.MouseMove += DragHandle_MouseMove;
        DragHandle.MouseEnter += DragHandle_MouseEnter;
        DragHandle.MouseLeave += DragHandle_MouseLeave;

        // Handle drag & drop on the inner Grid
        OverlayGrid.DragEnter += OverlayGrid_DragEnter;
        OverlayGrid.DragOver += OverlayGrid_DragOver;
        OverlayGrid.Drop += OverlayGrid_Drop;

        // The bar over the video stays where the video is, also between monitors at different scales
        OverlayWindowAligner.Follow(VideoPlayer, OverlayGrid, () => $"CH{_channel}");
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
        Log.Debug("CameraPanel", $"CH{_channel}: Drop received!");
        if (_isDragEnabled && e.Data.GetDataPresent(typeof(int)))
        {
            var sourceChannel = (int)e.Data.GetData(typeof(int));
            Log.Debug("CameraPanel", $"CH{_channel}: Drop from CH{sourceChannel}");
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

        // Start the drag only if it moved enough (avoids accidental drags)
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
        // Detect the double click by hand
        var now = DateTime.Now;
        var elapsed = (now - _lastClickTime).TotalMilliseconds;
        Log.Debug("CameraPanel", $"CH{_channel}: Left click, elapsed={elapsed}ms");

        if (elapsed < 400) // Raised to 400ms for more tolerance
        {
            // Double click detected
            Log.Debug("CameraPanel", $"CH{_channel}: DOUBLE CLICK -> Fullscreen!");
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
        // A menu without a target is drawn at the scale of the main monitor, whatever the
        // monitor it opens on: one and a half times too large on a monitor at 100% next to one
        // at 150%. With a target it takes the scale of the window of the target.
        var contextMenu = new ContextMenu
        {
            PlacementTarget = OverlayGrid,
            Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint
        };

        var snapshotItem = new MenuItem { Header = LiveText.MenuSnapshot };
        snapshotItem.Click += Snapshot_Click;
        contextMenu.Items.Add(snapshotItem);

        var folderItem = new MenuItem { Header = LiveText.MenuOpenSnapshotFolder };
        folderItem.Click += OpenSnapshotFolder_Click;
        contextMenu.Items.Add(folderItem);

        var reconnectItem = new MenuItem { Header = LiveText.MenuReconnect };
        reconnectItem.Click += Reconnect_Click;
        contextMenu.Items.Add(reconnectItem);

        // Audio: the item appears only if the stream of this camera really has an audio track
        var cameraService = _cameraService;
        if (cameraService != null && cameraService.HasAudioTrack(_channel))
        {
            bool listening = cameraService.AudioChannel == _channel;
            var channel = _channel;
            var audioItem = new MenuItem { Header = listening ? LiveText.MenuAudioOff : LiveText.TileListenAudio };
            audioItem.Click += (s, a) => cameraService.SetAudioChannel(listening ? null : channel);
            contextMenu.Items.Add(audioItem);
        }

        contextMenu.Items.Add(new Separator());

        // Two different things: the single view enlarges THIS camera, the full
        // screen removes frame and bars leaving the current layout on screen
        var fullscreenItem = new MenuItem { Header = IsSingleView ? LiveText.MenuBackToPreviousLayout : LiveText.MenuEnlargeCamera };
        fullscreenItem.Click += Fullscreen_Click;
        contextMenu.Items.Add(fullscreenItem);

        bool windowFullscreen = Window.GetWindow(this)?.WindowStyle == WindowStyle.None;
        var windowItem = new MenuItem { Header = windowFullscreen ? LiveText.MenuExitFullscreen : LiveText.MenuFullscreen };
        windowItem.Click += (s, a) => WindowFullscreenRequested?.Invoke(this, EventArgs.Empty);
        contextMenu.Items.Add(windowItem);

        // Add the "Swap with..." submenu if the layout is unlocked and there are candidates
        if (_isDragEnabled && _swapCandidates.Count > 0)
        {
            contextMenu.Items.Add(new Separator());

            var swapMenu = new MenuItem { Header = LiveText.MenuSwapWith };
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
            Log.Debug("CameraPanel", $"CH{_channel}: Swap requested with CH{targetChannel}");
            SwapRequested?.Invoke(this, (_channel, targetChannel));
        }
    }

    /// <param name="previousOwner">
    /// The task with which a tile just removed is releasing the player of this same channel
    /// (stop, then detach), or null. A channel has only one player: attached here before
    /// the other tile has detached it, it would be left without a window at the moment of the detach
    /// and LibVLC would open one of its own on the desktop (it happens with "Reconnect all").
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
            Log.Warning("CameraPanel", $"CH{_channel}: the previous tile did not close the stream cleanly: {ex.Message}");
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
    /// Shows or hides what the tile lays over the video (bar with the name, messages).
    /// It lives in a separate LibVLCSharp window, which does not disappear when the tile is
    /// hidden: for a tile out of the layout it has to be turned off by hand.
    /// </summary>
    public void SetOverlayVisible(bool visible) =>
        OverlayGrid.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    public void Stop() => _ = StopAsync();

    /// <summary>
    /// Stops the stream of the tile. The task ends when LibVLC has really stopped the player:
    /// only then can it be detached from the tile (<see cref="Detach"/>) without LibVLC, left
    /// with an active player and no window, opening one of its own.
    /// </summary>
    public Task StopAsync()
    {
        _released = true;
        // Detach the handler first: the Stop raises events (Stopped) that must no
        // longer bounce onto the Dispatcher of a panel being dismantled
        if (_cameraService != null)
        {
            _cameraService.StatusChanged -= OnCameraStatusChanged;
            _cameraService.AudioChannelChanged -= OnAudioChannelChanged;
        }
        _audioProbeTimer?.Stop();
        // A tile that never had the player (it was waiting for the previous one) has nothing to
        // stop: the stream of the channel, if there is one, belongs to another tile
        if (_mediaPlayer == null) return Task.CompletedTask;
        // In the background: a LibVLC Stop on the UI thread can block it forever
        return _cameraService?.StopStreamAsync(_channel) ?? Task.CompletedTask;
    }

    /// <summary>
    /// Detaches the panel from events and player WITHOUT stopping the stream.
    /// Used at application exit: the (blocking) Stops then happen
    /// in parallel on background threads.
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
        // BeginInvoke: a synchronous call from a LibVLC/timer thread can
        // block if the UI thread is in turn waiting for LibVLC (deadlock)
        Dispatcher.BeginInvoke(() =>
        {
            if (motionDetected)
            {
                // Motion active - red icon and border
                MotionIcon.Foreground = ThemeBrushes.MotionFrame;
                MotionIcon.ToolTip = LiveText.TileMotionDetectedTooltip;
                MotionBorder.BorderBrush = ThemeBrushes.MotionFrame;
            }
            else
            {
                // No motion - grey icon, transparent border
                MotionIcon.Foreground = ThemeBrushes.FgOnVideoDim;
                MotionIcon.ToolTip = LiveText.TileMotionTooltip;
                MotionBorder.BorderBrush = Brushes.Transparent;
            }
        });
    }

    private void OnCameraStatusChanged(object? sender, CameraStatusEventArgs e)
    {
        if (e.Channel != _channel) return;

        // BeginInvoke: the event comes from a LibVLC thread while the UI thread
        // may be inside player.Stop() — a synchronous Invoke here is the deadlock
        // cycle that blocks the exit of the application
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
                    DisconnectedMessage.Text = LiveText.TileError;
                    DisconnectedMessage.Visibility = Visibility.Visible;
                    break;
                case CameraStatus.Disconnected:
                    StatusIndicator.Fill = ThemeBrushes.StatusStopped;
                    DisconnectedMessage.Text = LiveText.TileDisconnected;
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
    /// Saves a snapshot of the video in Pictures\CamelotView and copies it to the
    /// clipboard, ready to paste. No confirmation window: the outcome
    /// appears for a few seconds in place of the camera name.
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
                Log.Info("CameraPanel", $"CH{_channel}: Snapshot {filePath} (clipboard: {copied})");
                ShowNotice(copied ? LiveText.TileSnapshotSavedAndCopied : LiveText.TileSnapshotSaved);
            }
            else
            {
                ShowNotice(LiveText.TileSnapshotFailedNoVideo);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning("CameraPanel", $"CH{_channel}: Snapshot failed: {ex.Message}");
            ShowNotice(LiveText.TileSnapshotFailed);
        }
    }

    // ------------------------------------------------------------------ audio

    /// <summary>Turns on the audio of this tile (turning it off on the others) or turns it off.</summary>
    private void Audio_Click(object sender, RoutedEventArgs e)
    {
        var service = _cameraService;
        if (service == null) return;
        service.SetAudioChannel(service.AudioChannel == _channel ? null : _channel);
    }

    private void OnAudioChannelChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(UpdateAudioButton);

    /// <summary>
    /// The button is there only if the stream has an audio track (or if this channel is being
    /// listened to: the way to turn it off must remain). The last answer stays valid during the
    /// restarts of the stream, so the button does not disappear and reappear at every start.
    /// </summary>
    private void UpdateAudioButton()
    {
        bool listening = _cameraService != null && _cameraService.AudioChannel == _channel;
        AudioButton.Visibility = _hasAudioTrack || listening ? Visibility.Visible : Visibility.Collapsed;
        AudioButton.Content = listening ? "\uE767" : "\uE74F";
        AudioButton.Foreground = (Brush)FindResource(listening ? "Brush.Accent" : "Brush.Fg.Primary");
        AudioButton.ToolTip = listening
            ? LiveText.TileAudioOn
            : LiveText.TileListenAudioOnlyThis;
    }

    /// <summary>
    /// LibVLC lists the tracks shortly after the start of the playback, not right away: it looks
    /// for a few seconds and stops at the first audio track found.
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

    /// <summary>Shows a notice for three seconds in place of the camera name.</summary>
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
        Log.Debug("CameraPanel", $"CH{_channel}: Fullscreen_Click from the menu");
        FullscreenRequested?.Invoke(this, _channel);
    }
}
