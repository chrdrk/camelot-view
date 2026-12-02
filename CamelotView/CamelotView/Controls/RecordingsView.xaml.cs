using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Controls;

/// <summary>
/// "Recordings" view: read-only search of the intervals recorded on the NVR
/// (frmFlashVideoQuery) with the day per channel, list, RTSP playback of one camera
/// or of several together, exports. State and decisions live in the models
/// (<see cref="RecordingSearchViewModel"/>, <see cref="RecordingPlaybackViewModel"/>,
/// <see cref="RecordingRanges"/>, <see cref="RecordingExportText"/>), which the view applies to the
/// controls at every change. What remains here: the video tiles and their order (player attached
/// before the Play, detached before the Stop), the timers, the dialog windows and
/// the order of the commands to the playback services.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "WPF control: nobody calls Dispose. Player and export are disposed in ShutdownPlayback, the NVR session when leaving the view")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1506:Avoid excessive class coupling", Justification = "Counted debt: depends on too many types, the logic has to move into the services")]
public partial class RecordingsView : UserControl
{
    private readonly RecordingSearchViewModel _search;
    private readonly RecordingPlaybackViewModel _state = new();

    private AppConfig? _config;
    private NvrApiService? _api;

    private readonly PlaybackService _playback = new();
    private readonly DispatcherTimer _positionTimer;
    /// <summary>Time since the last seek of the scan (see <see cref="RecordingPlaybackViewModel.NextScan"/>).</summary>
    private readonly System.Diagnostics.Stopwatch _scanClock = new();

    // Several cameras together (up to 4 tiles): see MultiPlaybackService
    private readonly MultiPlaybackService _multi = new();
    private readonly LibVLCSharp.WPF.VideoView[] _multiVideos;
    private readonly Button[] _multiTitles;
    private readonly FrameworkElement[] _multiTiles;

    private readonly ClipExportService _clipExport = new();
    private readonly DispatcherTimer _clipTimer;
    private bool _exportDialogOpen;

    public RecordingsView()
    {
        InitializeComponent();
        _search = new RecordingSearchViewModel(GetApi, TimeProvider.System);
        ChannelList.ItemsSource = _search.Channels;
        TimelineList.ItemsSource = _search.Timelines;
        SegmentsGrid.ItemsSource = _search.Segments;
        DayPicker.SelectedDate = _search.Today;
        _multiVideos = [MultiVideo0, MultiVideo1, MultiVideo2, MultiVideo3];
        _multiTitles = [MultiTitle0, MultiTitle1, MultiTitle2, MultiTitle3];
        _multiTiles = [MultiTile0, MultiTile1, MultiTile2, MultiTile3];

        AddHandler(DayTimelineBar.TimeClickedEvent, new EventHandler<TimeClickedEventArgs>(Timeline_TimeClicked));

        _search.PropertyChanged += (s, e) => ApplySearch();
        _search.Status.PropertyChanged += (s, e) => ApplySearch();
        _search.MultiHint.PropertyChanged += (s, e) => ApplySearch();
        _state.PropertyChanged += (s, e) => ApplyPlayback();
        _state.Status.PropertyChanged += (s, e) => ApplyPlayback();
        ApplySearch();

        // The events of the players come from the LibVLC threads
        _playback.Playing += (s, e) => Dispatcher.BeginInvoke(() => _state.PlayerStarted(_playback.Rate));
        _playback.EndReached += (s, e) => Dispatcher.BeginInvoke(() => _state.PlayerEnded());
        _playback.Error += (s, msg) => Dispatcher.BeginInvoke(() => _state.ShowError(msg));

        _positionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _positionTimer.Tick += (s, e) => UpdatePositionUi();

        // The events of the export come from LibVLC threads / thread pool
        _clipExport.Started += (s, e) => Dispatcher.BeginInvoke(() => UpdateClipExportUi());
        _clipExport.Finished += (s, r) => Dispatcher.BeginInvoke(() => OnClipExportFinished(r));
        _clipTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _clipTimer.Tick += (s, e) => { _clipExport.Poll(); UpdateClipExportUi(); };
    }

    /// <summary>Prepares the view with the configured cameras. Must be called at every opening.</summary>
    public void Initialize(AppConfig config)
    {
        _config = config;
        _search.LoadChannels(config);
        DayPicker.SelectedDate ??= _search.Today;
    }

    /// <summary>Called when the view is hidden: cancels searches, stops playback
    /// and export (the RTSP sessions must not stay open), closes the HTTP session.</summary>
    public void OnHidden()
    {
        _search.Cancel();
        StopPlayback();
        if (_clipExport.IsActive)
        {
            Log.Info("ClipExport", "View closed: export cancelled");
            _clipExport.Cancel();
        }
        _clipTimer.Stop();
        _api?.Dispose();
        _api = null;
    }

    /// <summary>Application exit: detaches the VideoView and frees LibVLC (sends the TEARDOWN).</summary>
    public void ShutdownPlayback()
    {
        _positionTimer.Stop();
        _clipTimer.Stop();
        PlaybackVideo.MediaPlayer = null;
        foreach (var video in _multiVideos) video.MediaPlayer = null;
        _playback.Dispose();
        _multi.Dispose();
        _clipExport.Dispose();
    }

    private NvrApiService GetApi()
    {
        if (_api == null && _config != null)
        {
            // A single session (a single login) for the whole stay in the view:
            // the NVR accumulates the sessions and exposes no logout
            _api = new NvrApiService();
            _api.Initialize(_config.Nvr.Ip, _config.Nvr.HttpPort, _config.Nvr.Username, _config.Nvr.Password);
        }
        return _api!;
    }

    // ------------------------------------------------------------------ state on screen

    private Brush Tone(bool error) => (Brush)FindResource(error ? "Brush.Danger" : "Brush.Fg.Muted");

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    private void ApplySearch()
    {
        SearchButton.IsEnabled = !_search.IsSearching;
        SearchStatusText.Text = _search.Status.Text;
        SearchStatusText.Foreground = Tone(_search.Status.IsError);
        SummaryText.Text = _search.Summary;
        TimelineEmptyText.Visibility = Shown(_search.ShowTimelineEmpty);
        TimelineHintText.Visibility = Shown(_search.ShowTimelineHint);
        MultiHintText.Visibility = Shown(_search.ShowMultiHint);
        MultiHintText.Text = _search.MultiHint.Text;
        MultiHintText.Foreground = Tone(_search.MultiHint.IsError);
        ExportButton.IsEnabled = _search.CanExport;
    }

    private void ApplyPlayback()
    {
        PlaybackTitleText.Text = _state.Title;
        PlayPauseButton.Content = _state.PlayPauseGlyph;
        PlaybackStatusText.Text = _state.Status.Text;
        PlaybackStatusText.Foreground = Tone(_state.Status.IsError);
        // While a long command is in progress the coordinator is busy: the controls that would
        // query it (and would block the interface waiting for it) stay disabled
        bool enabled = !_state.IsCommandBusy;
        PlayPauseButton.IsEnabled = enabled;
        PositionBar.IsEnabled = enabled;
        MultiGrid.IsEnabled = enabled;
        foreach (var radio in new[] { Speed1, Speed2, Speed4, Speed8 }) radio.IsEnabled = enabled;
    }

    // ------------------------------------------------------------------ search and filters

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;
        var types = (RecordingType)int.Parse(((ComboBoxItem)TypeCombo.SelectedItem).Tag.ToString()!, CultureInfo.InvariantCulture);
        await _search.SearchAsync(_config.Nvr.Ip, DayPicker.SelectedDate, types);
        ApplySearch();
    }

    private void PrevDay_Click(object sender, RoutedEventArgs e) => ShiftDay(-1);
    private void NextDay_Click(object sender, RoutedEventArgs e) => ShiftDay(+1);
    private void Today_Click(object sender, RoutedEventArgs e) => DayPicker.SelectedDate = _search.Today;

    private void ShiftDay(int days)
    {
        if (_search.Shift(DayPicker.SelectedDate, days) is DateTime day) DayPicker.SelectedDate = day;
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) => _search.SelectAll(true);
    private void SelectNone_Click(object sender, RoutedEventArgs e) => _search.SelectAll(false);

    /// <summary>Check box of a row of the day: the camera enters or leaves those played together.</summary>
    private void MultiRow_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TimelineRow row) _search.TogetherChanged(row);
    }

    // ------------------------------------------------------------------ results

    private void SegmentsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SelectionText.Text = SegmentsGrid.SelectedItem is RecordingSegment s
            ? $"{s.ChannelName}, {s.Start:hh\\:mm\\:ss} → {s.End:hh\\:mm\\:ss} ({s.TypeLabel})"
            : string.Empty;
        UpdateActionButtons();
    }

    private async void SegmentsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e) => await PlaySelectedAsync();

    private async void Play_Click(object sender, RoutedEventArgs e) => await PlaySelectedAsync();

    private async Task PlaySelectedAsync()
    {
        if (SegmentsGrid.SelectedItem is not RecordingSegment s) return;
        var (start, stop) = RecordingRanges.ForSegment(s);
        await StartPlaybackAsync(s.Channel, s.ChannelName, start, stop);
    }

    private async void Timeline_TimeClicked(object? sender, TimeClickedEventArgs e)
    {
        if (e.OriginalSource is not DayTimelineBar { Tag: TimelineRow row }) return;
        if (RecordingRanges.FromTimeOfDay(row, e.Time, e.Segment) is not { } range)
        {
            _state.ShowError(RecordingsText.NoRecordingsForCameraOnDay);
            return;
        }
        await StartPlaybackAsync(row.Channel, row.Name, range.Start, range.Stop);
    }

    /// <summary>Enables the actions according to the selection and to the export in progress
    /// (during the export the device must stay with a single RTSP session).</summary>
    private void UpdateActionButtons()
    {
        var hasSelection = SegmentsGrid.SelectedItem is RecordingSegment;
        var busy = _clipExport.IsActive;
        PlayButton.IsEnabled = hasSelection && !busy;
        ExportClipButton.IsEnabled = hasSelection && !busy && !_exportDialogOpen;
    }

    // ------------------------------------------------------------------ playback

    private List<RecordingSegment> SegmentsOf(int channel, DateTime start, DateTime stop) =>
        _search.Segments.Where(s => s.Channel == channel && s.EndDateTime >= start && s.StartDateTime <= stop).ToList();

    private void ShowPlayer()
    {
        PlayerPanel.Visibility = Visibility.Visible;
        PlayerRow.Height = new GridLength(2, GridUnitType.Star);
    }

    private async Task StartPlaybackAsync(int channel, string channelName, DateTime start, DateTime stop)
    {
        if (_config == null) return;
        if (_clipExport.IsActive)
        {
            // The device supports few RTSP sessions: export and playback exclude each other
            _search.Status.Set(RecordingsText.ClipExportBlocksPlayback, error: true);
            return;
        }
        if (_state.IsCommandBusy) return;
        stop = RecordingRanges.NotEmpty(start, stop);
        var config = _config;

        var plan = _search.PlanTogether(channel, channelName, start, stop, config.GetFastPlaybackUrl(channel, start, stop, subStream: true) != null);
        if (plan != null)
        {
            await StartTogetherAsync(config, plan, start, stop);
            return;
        }
        LeaveTogether();

        // Before bringing the speed back to x1: otherwise the speed change would act
        // on the previous playback, reopening a session that is about to be closed
        _playback.Stop();
        Speed1.IsChecked = true;
        _state.BeginSingle(channelName, start, stop);
        // Bar: recorded intervals of the channel that fall within the interval being played
        PositionBar.SetRange(start, (stop - start).TotalSeconds, SegmentsOf(channel, start, stop));
        _scanClock.Restart();
        ShowPlayer();

        // The VideoView must be attached BEFORE the Play (otherwise LibVLC opens a window of its own)
        PlaybackVideo.MediaPlayer = _playback.EnsurePlayer();
        _playback.Play(start, stop,
            (a, b) => config.GetPlaybackUrl(channel, a, b),
            (a, b) => config.GetFastPlaybackUrl(channel, a, b));
        _positionTimer.Start();
        UpdatePositionUi();
    }

    private void StopPlayback()
    {
        _positionTimer.Stop();
        PlaybackVideo.MediaPlayer = null;
        _playback.Stop();
        LeaveTogether();
        _state.Close();
        PlayerPanel.Visibility = Visibility.Collapsed;
        PlayerRow.Height = new GridLength(0);
    }

    private void StopPlayback_Click(object sender, RoutedEventArgs e) => StopPlayback();

    // ------------------------------------------------------------------ several cameras together

    /// <summary>
    /// Starts the aligned playback of the cameras of the plan (the chosen one and the checked ones with a
    /// recording in the interval, at most <see cref="MultiPlaybackService.MaxChannels"/>).
    /// </summary>
    private async Task StartTogetherAsync(AppConfig config, TogetherPlan plan, DateTime start, DateTime stop)
    {
        // Away with the single playback, in with the grid
        PlaybackVideo.MediaPlayer = null;
        _playback.Stop();
        LeaveTogether();
        Speed1.IsChecked = true;
        _state.BeginTogether(plan, start, stop);
        PlaybackVideo.Visibility = Visibility.Collapsed;
        MultiGrid.Visibility = Visibility.Visible;
        PositionBar.SetRange(start, (stop - start).TotalSeconds, SegmentsOf(plan.Channels[0].Channel, start, stop));
        ShowPlayer();

        // The VideoViews must be attached BEFORE the start (otherwise LibVLC opens windows of its own)
        var slots = _multi.Prepare(plan.Channels, start, stop, (ch, sub, a, b) => config.GetFastPlaybackUrl(ch, a, b, sub));
        for (int i = 0; i < _multiTiles.Length; i++)
        {
            bool used = i < slots.Count;
            _multiTiles[i].Visibility = used ? Visibility.Visible : Visibility.Collapsed;
            _multiVideos[i].MediaPlayer = used ? slots[i].Player : null;
        }
        UpdateTileTitles();

        bool started = await _state.RunCommandAsync(RecordingsText.StatusConnecting, () => _multi.Start());
        if (_state.Mode != PlaybackMode.Together) return;
        _positionTimer.Start();
        UpdatePositionUi();
        UpdateTileTitles();
        if (started) ShowTogetherStatus();
    }

    /// <summary>Closes the grid and its sessions, if it is open, and puts back the single tile.</summary>
    private void LeaveTogether()
    {
        if (_state.Mode != PlaybackMode.Together) return;
        _state.Close();
        foreach (var video in _multiVideos) video.MediaPlayer = null;
        _multi.Stop();
        MultiGrid.Visibility = Visibility.Collapsed;
        PlaybackVideo.Visibility = Visibility.Visible;
    }

    private void ShowTogetherStatus()
    {
        var slots = _multi.Slots;
        _state.ShowTogether(slots.Count(s => s.Started), slots.Count, _multi.IsPaused, _multi.Rate);
    }

    private void UpdateTileTitles()
    {
        var slots = _multi.Slots;
        for (int i = 0; i < slots.Count && i < _multiTitles.Length; i++)
            _multiTitles[i].Content = RecordingPlaybackViewModel.TileTitle(slots[i].Name, slots[i].Started, slots[i].Error, slots[i].IsMainStream);
    }

    private async void MultiTile_Click(object sender, RoutedEventArgs e)
    {
        if (_state.Mode != PlaybackMode.Together || _state.IsCommandBusy) return;
        if (sender is not Button { Tag: string tag } || !int.TryParse(tag, CultureInfo.InvariantCulture, out var index)) return;
        var slots = _multi.Slots;
        if (index >= slots.Count || slots.Count <= MultiPlaybackService.MainStreamUpTo) return;
        int channel = slots[index].Channel;
        // Second click on the same tile: it goes back to the light stream too
        int? target = _multi.PromotedChannel == channel ? null : channel;
        bool done = await _state.RunCommandAsync(RecordingsText.StatusChangingQuality, () => _multi.Promote(target));
        if (_state.Mode != PlaybackMode.Together) return;
        UpdateTileTitles();
        if (done) ShowTogetherStatus();
    }

    // ------------------------------------------------------------------ commands

    private async void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_state.IsCommandBusy) return;
        if (_state.Mode == PlaybackMode.Together)
        {
            if (_multi.IsPaused) _multi.Resume(); else _multi.Pause();
            ShowTogetherStatus();
            return;
        }
        if (_playback.IsPlaying)
        {
            _playback.Pause();
            _state.ShowPlaying(_playback.Rate, paused: true);
            return;
        }
        if (!_playback.IsPaused) return;
        // In fast mode, after a long pause the resume opens a new session
        if (_playback.Rate <= 1) _playback.Resume();
        else if (!await _state.RunCommandAsync(RecordingsText.StatusResuming, _playback.Resume)) return;
        if (_state.Mode == PlaybackMode.Single) _state.ShowPlaying(_playback.Rate, paused: false);
    }

    private async void PositionBar_SeekRequested(object? sender, SeekRequestedEventArgs e)
    {
        if (_state.IsCommandBusy) return;
        var seconds = e.Seconds;
        if (_state.Mode == PlaybackMode.Together)
        {
            bool moved = await _state.RunCommandAsync(RecordingsText.StatusSeeking, () => _multi.Seek(seconds));
            if (_state.Mode != PlaybackMode.Together) return;
            UpdatePositionUi();
            UpdateTileTitles();
            if (moved) ShowTogetherStatus();
            return;
        }
        if (_playback.Rate > 1)
        {
            // In fast mode the seek opens a new session from that point
            if (!await _state.RunCommandAsync(RecordingsText.StatusSeeking, () => _playback.Seek(seconds)) || _state.Mode != PlaybackMode.Single) return;
            _scanClock.Restart();
            UpdatePositionUi();
            _state.ShowPlaying(_playback.Rate, _playback.IsPaused);
            return;
        }
        _playback.Seek(seconds);
        _scanClock.Restart();
        UpdatePositionUi();
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => PositionBar.ZoomIn();
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => PositionBar.ZoomOut();
    private void ZoomReset_Click(object sender, RoutedEventArgs e) => PositionBar.ZoomReset();

    /// <summary>
    /// Speed. With the recorders that offer the fast format (recording_comb) the playback
    /// at xN is smooth and PlaybackService handles it; with the others the device always sends in real
    /// time (it ignores Scale/Speed) and it falls back on the scan by seeks (see <see cref="ScanTick"/>).
    /// </summary>
    private async void Speed_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || !IsLoaded) return;
        // From the button, not from its text
        var rate = rb == Speed2 ? 2 : rb == Speed4 ? 4 : rb == Speed8 ? 8 : 1;
        if (_state.Mode == PlaybackMode.Together)
        {
            _state.ResetScan();
            if (_state.IsCommandBusy) return;                  // the buttons are disabled: only the reset to x1 arrives here
            _multi.SetRate(rate);
            ShowTogetherStatus();
            return;
        }
        if (_state.IsCommandBusy) return;
        if (!_playback.IsActive)
        {
            _state.ResetScan();                                // no playback: only the choice on the button remains
            return;
        }
        // Going from x1 to xN (and back) closes one session and opens another: off the
        // UI thread, which otherwise would stay frozen while waiting
        bool smooth = true;
        if (!await _state.RunCommandAsync(rate == 1 ? RecordingsText.StatusNormalSpeed : TextLookup.Format(RecordingsText.StatusSpeed, rate), () => smooth = _playback.SetRate(rate))
            || _state.Mode != PlaybackMode.Single)
            return;
        _scanClock.Restart();
        _state.RateApplied(rate, smooth, _playback.IsPaused);
    }

    /// <summary>Scan by seeks: at every tick of the timer, if it is time, it seeks forward.</summary>
    private void ScanTick()
    {
        switch (_state.NextScan(_playback.IsPlaying, _playback.PositionSeconds, _playback.DurationSeconds, _scanClock.Elapsed, out var target))
        {
            case ScanStep.End:
                Speed1.IsChecked = true;
                break;
            case ScanStep.Jump:
                _playback.Seek(target);
                _scanClock.Restart();
                break;
        }
    }

    private void UpdatePositionUi()
    {
        bool together = _state.Mode == PlaybackMode.Together;
        if (together && _state.IsCommandBusy) return;       // the coordinator is busy: it updates at the next tick
        if (!together && !_state.IsCommandBusy) ScanTick();
        var pos = together ? _multi.PositionSeconds : _playback.PositionSeconds;
        var total = together ? _multi.DurationSeconds : _playback.DurationSeconds;
        PositionBar.Position = pos;
        PositionText.Text = _state.PositionText(pos, total);
        if (together && _multi.HasEnded) _state.PlayerEnded();
    }

    private void PlaybackSnapshot_Click(object sender, RoutedEventArgs e)
    {
        bool together = _state.Mode == PlaybackMode.Together;
        if (together && _state.IsCommandBusy) return;
        try
        {
            // In the grid: the camera in high quality, otherwise the first one that started
            var slots = together ? _multi.Slots : [];
            var channel = together ? RecordingPlaybackViewModel.SnapshotChannel(slots.Select(s => (s.Channel, s.Started)), _multi.PromotedChannel) : null;
            var name = slots.FirstOrDefault(s => s.Channel == channel)?.Name ?? _state.ChannelName;
            var path = SnapshotStore.NewPath(name, _state.Start.AddSeconds(together ? _multi.PositionSeconds : _playback.PositionSeconds));
            var taken = channel is int ch ? _multi.TakeSnapshot(ch, path) : !together && _playback.TakeSnapshot(path);
            if (taken && File.Exists(path)) _state.SnapshotSaved(Path.GetFileName(path), SnapshotStore.CopyToClipboard(path));
            else _state.SnapshotNotTaken();
        }
        catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex) || ExpectedFailures.IsVlc(ex))
        {
            Log.Warning("Recordings", "Snapshot failed", ex);
            _state.SnapshotFailed(ex.Message);
        }
    }
}
