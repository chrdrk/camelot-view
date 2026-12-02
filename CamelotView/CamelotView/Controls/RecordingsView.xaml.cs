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
/// Vista "Registrazioni": ricerca in sola lettura degli intervalli registrati sull'NVR
/// (frmFlashVideoQuery) con la giornata per canale, elenco, riproduzione RTSP di una telecamera
/// o di più insieme, esportazioni. Stato e decisioni stanno nei modelli
/// (<see cref="RecordingSearchViewModel"/>, <see cref="RecordingPlaybackViewModel"/>,
/// <see cref="RecordingRanges"/>, <see cref="RecordingExportText"/>), che la vista applica ai
/// controlli a ogni cambiamento. Qui restano i riquadri video e il loro ordine (player agganciato
/// prima del Play, staccato prima dello Stop), i temporizzatori, le finestre di dialogo e
/// l'ordine dei comandi ai servizi di riproduzione.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "Controllo WPF: nessuno chiama Dispose. Player ed export vengono dismessi in ShutdownPlayback, la sessione NVR all'uscita dalla vista")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1506:Avoid excessive class coupling", Justification = "Debito contato: dipende da troppi tipi, la logica va portata nei servizi")]
public partial class RecordingsView : UserControl
{
    private readonly RecordingSearchViewModel _search;
    private readonly RecordingPlaybackViewModel _state = new();

    private AppConfig? _config;
    private NvrApiService? _api;

    private readonly PlaybackService _playback = new();
    private readonly DispatcherTimer _positionTimer;
    /// <summary>Tempo dall'ultimo salto della scansione (vedi <see cref="RecordingPlaybackViewModel.NextScan"/>).</summary>
    private readonly System.Diagnostics.Stopwatch _scanClock = new();

    // Più telecamere insieme (fino a 4 riquadri): vedi MultiPlaybackService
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

        // Gli eventi dei player arrivano dai thread di LibVLC
        _playback.Playing += (s, e) => Dispatcher.BeginInvoke(() => _state.PlayerStarted(_playback.Rate));
        _playback.EndReached += (s, e) => Dispatcher.BeginInvoke(() => _state.PlayerEnded());
        _playback.Error += (s, msg) => Dispatcher.BeginInvoke(() => _state.ShowError(msg));

        _positionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _positionTimer.Tick += (s, e) => UpdatePositionUi();

        // Gli eventi dell'export arrivano da thread LibVLC / thread pool
        _clipExport.Started += (s, e) => Dispatcher.BeginInvoke(() => UpdateClipExportUi());
        _clipExport.Finished += (s, r) => Dispatcher.BeginInvoke(() => OnClipExportFinished(r));
        _clipTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _clipTimer.Tick += (s, e) => { _clipExport.Poll(); UpdateClipExportUi(); };
    }

    /// <summary>Prepara la vista con le telecamere configurate. Va chiamato a ogni apertura.</summary>
    public void Initialize(AppConfig config)
    {
        _config = config;
        _search.LoadChannels(config);
        DayPicker.SelectedDate ??= _search.Today;
    }

    /// <summary>Chiamato quando la vista viene nascosta: annulla ricerche, ferma riproduzione
    /// ed esportazione (le sessioni RTSP non devono restare aperte), chiude la sessione HTTP.</summary>
    public void OnHidden()
    {
        _search.Cancel();
        StopPlayback();
        if (_clipExport.IsActive)
        {
            Log.Info("ClipExport", "Vista chiusa: esportazione annullata");
            _clipExport.Cancel();
        }
        _clipTimer.Stop();
        _api?.Dispose();
        _api = null;
    }

    /// <summary>Chiusura applicazione: stacca il VideoView e libera LibVLC (invia il TEARDOWN).</summary>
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
            // Una sola sessione (un solo login) per tutta la permanenza nella vista:
            // l'NVR accumula le sessioni e non espone logout
            _api = new NvrApiService();
            _api.Initialize(_config.Nvr.Ip, _config.Nvr.HttpPort, _config.Nvr.Username, _config.Nvr.Password);
        }
        return _api!;
    }

    // ------------------------------------------------------------------ stato a video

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
        // Mentre un comando lungo è in corso il coordinatore è occupato: i controlli che lo
        // interrogherebbero (e bloccherebbero l'interfaccia ad aspettarlo) restano disattivati
        bool enabled = !_state.IsCommandBusy;
        PlayPauseButton.IsEnabled = enabled;
        PositionBar.IsEnabled = enabled;
        MultiGrid.IsEnabled = enabled;
        foreach (var radio in new[] { Speed1, Speed2, Speed4, Speed8 }) radio.IsEnabled = enabled;
    }

    // ------------------------------------------------------------------ ricerca e filtri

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

    /// <summary>Spunta di una riga della giornata: la telecamera entra o esce da quelle riprodotte insieme.</summary>
    private void MultiRow_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TimelineRow row) _search.TogetherChanged(row);
    }

    // ------------------------------------------------------------------ risultati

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

    /// <summary>Abilita le azioni in base alla selezione e all'esportazione in corso
    /// (durante l'export il dispositivo deve restare con una sola sessione RTSP).</summary>
    private void UpdateActionButtons()
    {
        var hasSelection = SegmentsGrid.SelectedItem is RecordingSegment;
        var busy = _clipExport.IsActive;
        PlayButton.IsEnabled = hasSelection && !busy;
        ExportClipButton.IsEnabled = hasSelection && !busy && !_exportDialogOpen;
    }

    // ------------------------------------------------------------------ riproduzione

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
            // Il dispositivo regge poche sessioni RTSP: export e riproduzione si escludono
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

        // Prima di riportare la velocità a x1: altrimenti il cambio di velocità agirebbe
        // sulla riproduzione precedente, riaprendo una sessione che sta per essere chiusa
        _playback.Stop();
        Speed1.IsChecked = true;
        _state.BeginSingle(channelName, start, stop);
        // Barra: intervalli registrati del canale che cadono nell'intervallo riprodotto
        PositionBar.SetRange(start, (stop - start).TotalSeconds, SegmentsOf(channel, start, stop));
        _scanClock.Restart();
        ShowPlayer();

        // Il VideoView va agganciato PRIMA del Play (altrimenti LibVLC apre una finestra propria)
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

    // ------------------------------------------------------------------ più telecamere insieme

    /// <summary>
    /// Avvia la riproduzione allineata delle telecamere del piano (la scelta e le spuntate con una
    /// registrazione nell'intervallo, al massimo <see cref="MultiPlaybackService.MaxChannels"/>).
    /// </summary>
    private async Task StartTogetherAsync(AppConfig config, TogetherPlan plan, DateTime start, DateTime stop)
    {
        // Via la riproduzione singola, dentro la griglia
        PlaybackVideo.MediaPlayer = null;
        _playback.Stop();
        LeaveTogether();
        Speed1.IsChecked = true;
        _state.BeginTogether(plan, start, stop);
        PlaybackVideo.Visibility = Visibility.Collapsed;
        MultiGrid.Visibility = Visibility.Visible;
        PositionBar.SetRange(start, (stop - start).TotalSeconds, SegmentsOf(plan.Channels[0].Channel, start, stop));
        ShowPlayer();

        // I VideoView vanno agganciati PRIMA dell'avvio (altrimenti LibVLC apre finestre proprie)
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

    /// <summary>Chiude la griglia e le sue sessioni, se è aperta, e rimette il riquadro singolo.</summary>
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
        // Secondo click sullo stesso riquadro: torna leggera anche lei
        int? target = _multi.PromotedChannel == channel ? null : channel;
        bool done = await _state.RunCommandAsync(RecordingsText.StatusChangingQuality, () => _multi.Promote(target));
        if (_state.Mode != PlaybackMode.Together) return;
        UpdateTileTitles();
        if (done) ShowTogetherStatus();
    }

    // ------------------------------------------------------------------ comandi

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
        // In modo veloce, dopo una pausa lunga la ripresa apre una sessione nuova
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
            // In modo veloce il salto apre una sessione nuova da quel punto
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
    /// Velocità. Con i registratori che offrono il formato veloce (recording_comb) la riproduzione
    /// a xN è fluida e la gestisce PlaybackService; con gli altri il dispositivo manda sempre a tempo
    /// reale (ignora Scale/Speed) e si ripiega sulla scansione a salti (vedi <see cref="ScanTick"/>).
    /// </summary>
    private async void Speed_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb || !IsLoaded) return;
        // Dal pulsante, non dal suo testo
        var rate = rb == Speed2 ? 2 : rb == Speed4 ? 4 : rb == Speed8 ? 8 : 1;
        if (_state.Mode == PlaybackMode.Together)
        {
            _state.ResetScan();
            if (_state.IsCommandBusy) return;                  // i pulsanti sono disattivati: qui arriva solo il ripristino a x1
            _multi.SetRate(rate);
            ShowTogetherStatus();
            return;
        }
        if (_state.IsCommandBusy) return;
        if (!_playback.IsActive)
        {
            _state.ResetScan();                                // nessuna riproduzione: resta solo la scelta sul pulsante
            return;
        }
        // Passare da x1 a xN (e viceversa) chiude una sessione e ne apre un'altra: fuori dal
        // thread dell'interfaccia, che altrimenti resterebbe ferma nell'attesa
        bool smooth = true;
        if (!await _state.RunCommandAsync(rate == 1 ? RecordingsText.StatusNormalSpeed : TextLookup.Format(RecordingsText.StatusSpeed, rate), () => smooth = _playback.SetRate(rate))
            || _state.Mode != PlaybackMode.Single)
            return;
        _scanClock.Restart();
        _state.RateApplied(rate, smooth, _playback.IsPaused);
    }

    /// <summary>Scansione a salti: a ogni giro del temporizzatore, se è ora, si salta avanti.</summary>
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
        if (together && _state.IsCommandBusy) return;       // il coordinatore è occupato: si aggiorna al giro dopo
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
            // Nella griglia: la telecamera in alta qualità, altrimenti la prima partita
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
            Log.Warning("Recordings", "Istantanea non riuscita", ex);
            _state.SnapshotFailed(ex.Message);
        }
    }
}
