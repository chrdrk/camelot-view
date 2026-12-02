using CamelotView.Localization;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>What is in the playback panel of the Recordings.</summary>
public enum PlaybackMode
{
    None,
    /// <summary>One camera, in the large tile.</summary>
    Single,
    /// <summary>Several cameras together, in the grid (see <c>MultiPlaybackService</c>).</summary>
    Together,
}

/// <summary>What to do on a tick of the position timer during the scan by seeks.</summary>
public enum ScanStep
{
    /// <summary>Nothing: there is no scan, or it is not time to seek yet.</summary>
    Wait,
    /// <summary>Seek forward to the given point.</summary>
    Jump,
    /// <summary>The seek would leave the interval: back to normal speed.</summary>
    End,
}

/// <summary>
/// The playback state in the Recordings view: one camera or several together, title,
/// pause, speed (smooth or by seeks), command to the recorder in progress and status line.
/// It decides the texts and the steps; the commands to the playback services (which create LibVLC) are given by the
/// view, in the order the video tiles need, and it has them run here by
/// <see cref="RunCommandAsync"/> when they open or close sessions.
///
/// Created and used on the UI thread; the view applies the state to the controls at every
/// change (<see cref="ObservableObject.PropertyChanged"/>, also of <see cref="Status"/>).
/// </summary>
public sealed partial class RecordingPlaybackViewModel : ObservableObject
{
    /// <summary>
    /// Scan by seeks, for the recorders without the fast format (they always send in real
    /// time): these seconds are played and then it seeks forward by (speed − 1) times as much.
    /// </summary>
    public const double ScanStepSeconds = 2.0;

    private string _togetherNote = string.Empty;

    public RecordingPlaybackViewModel() => Title = string.Empty;

    /// <summary>The status line next to the playback controls.</summary>
    public StatusLine Status { get; } = new();

    [ObservableProperty]
    public partial PlaybackMode Mode { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; }

    /// <summary>Paused or at the end: the button says "play".</summary>
    [ObservableProperty]
    public partial bool IsPaused { get; private set; }

    /// <summary>
    /// A command that opens or closes sessions on the recorder is in progress: the controls that
    /// would query the services (and would wait for the command) stay disabled.
    /// </summary>
    [ObservableProperty]
    public partial bool IsCommandBusy { get; private set; }

    /// <summary>Speed of the scan by seeks; 1 if there is none (normal speed or smooth fast).</summary>
    public int ScanRate { get; private set; } = 1;

    /// <summary>Start of the interval played: position 0.</summary>
    public DateTime Start { get; private set; }

    /// <summary>The camera played (with several cameras, the chosen one).</summary>
    public string ChannelName { get; private set; } = string.Empty;

    public string PlayPauseGlyph => IsPaused ? "▶" : "❚❚";

    partial void OnIsPausedChanged(bool value) => OnPropertyChanged(nameof(PlayPauseGlyph));

    // ------------------------------------------------------------------ start and end

    public void BeginSingle(string channelName, DateTime start, DateTime stop)
    {
        Begin(channelName, start, $"{channelName} · {Interval(start, stop)}", string.Empty);
        Mode = PlaybackMode.Single;
        Status.Set(RecordingsText.StatusConnecting);
    }

    /// <summary>Several cameras together: the note of the plan (the ticked ones without a recording) goes into the status.</summary>
    public void BeginTogether(TogetherPlan plan, DateTime start, DateTime stop)
    {
        Begin(plan.Channels[0].Name, start, TextLookup.Format(RecordingsText.TogetherTitle, plan.Channels.Count, Interval(start, stop)), plan.Note);
        Mode = PlaybackMode.Together;
    }

    private void Begin(string channelName, DateTime start, string title, string note)
    {
        ChannelName = channelName;
        Start = start;
        Title = title;
        _togetherNote = note;
        ScanRate = 1;
        IsPaused = false;
    }

    private static string Interval(DateTime start, DateTime stop) => $"{start:dd/MM HH:mm:ss} → {stop:HH:mm:ss}";

    /// <summary>Panel closed: nothing playing any more.</summary>
    public void Close()
    {
        Mode = PlaybackMode.None;
        ScanRate = 1;
    }

    // ------------------------------------------------------------------ long commands

    /// <summary>
    /// Runs off the UI thread a command that opens or closes sessions on the
    /// recorder (start, seek, change of speed or quality): it can take a few seconds.
    /// One at a time: with a command in progress it does not start and answers false. If it fails the status
    /// says the error and it answers false: the caller does not go on, so what follows does not cover it.
    /// </summary>
    public async Task<bool> RunCommandAsync(string status, Action command)
    {
        if (IsCommandBusy) return false;
        IsCommandBusy = true;
        Status.Set(status);
        try
        {
            await Task.Run(command);
            return true;
        }
        catch (Exception ex)
        {
            // Boundary: the command comes from LibVLC and the RTSP sessions, which can fail in
            // many ways; the user must see the error and be able to retry, not lose the program
            Log.Error("Playback", $"Command \"{status}\" failed", ex);
            Status.Set(TextLookup.Format(RecordingsText.ErrorWithMessage, ex.Message), error: true);
            return false;
        }
        finally
        {
            IsCommandBusy = false;
        }
    }

    // ------------------------------------------------------------------ status

    public static string PlayingText(int rate, bool paused) =>
        paused ? RecordingsText.Paused : rate > 1 ? TextLookup.Format(RecordingsText.PlayingAtRate, rate) : RecordingsText.Playing;

    /// <summary>Playing (or paused) at the given speed; during the scan by seeks it says so.</summary>
    public void ShowPlaying(int rate, bool paused)
    {
        IsPaused = paused;
        Status.Set(!paused && ScanRate > 1 ? TextLookup.Format(RecordingsText.ScanningAtRate, ScanRate) : PlayingText(rate, paused));
    }

    /// <summary>The player of a single camera has started: the status says so, except during the scan by seeks, which has its own.</summary>
    public void PlayerStarted(int rate)
    {
        if (ScanRate <= 1) Status.Set(PlayingText(rate, paused: false));
    }

    /// <summary>Reached the end of the interval.</summary>
    public void PlayerEnded()
    {
        IsPaused = true;
        Status.Set(RecordingsText.EndOfRange);
    }

    /// <summary>An error to show (playback failed, nothing to play).</summary>
    public void ShowError(string message) => Status.Set(message, error: true);

    /// <summary>
    /// Speed changed on a single camera. <paramref name="smooth"/> false: the recorder
    /// does not have the fast format, it goes by seeks.
    /// </summary>
    public void RateApplied(int rate, bool smooth, bool paused)
    {
        ScanRate = smooth ? 1 : rate;
        IsPaused = paused;
        Status.Set(paused ? RecordingsText.Paused : rate == 1 ? RecordingsText.Playing
            : TextLookup.Format(smooth ? RecordingsText.PlayingAtRate : RecordingsText.ScanningAtRate, rate));
    }

    /// <summary>No scan by seeks (several cameras, or nothing playing).</summary>
    public void ResetScan() => ScanRate = 1;

    /// <summary>The status of the playback of several cameras: how many really started.</summary>
    public void ShowTogether(int started, int total, bool paused, int rate)
    {
        IsPaused = paused;
        if (started == 0)
        {
            Status.Set(RecordingsText.RecorderStartedNoCamera, error: true);
            return;
        }
        var text = PlayingText(rate, paused);
        if (started < total) text += TextLookup.Format(TextLookup.Plural(started, RecordingsText.StartedCamerasOfTotalOne, RecordingsText.StartedCamerasOfTotalMany), started, total);
        Status.Set(text + _togetherNote, error: started < total);
    }

    /// <summary>The title of a tile of the grid.</summary>
    public static string TileTitle(string name, bool started, string? error, bool mainStream) =>
        TextLookup.Format(!started && error != null ? RecordingsText.TileNotStarted
            : mainStream ? RecordingsText.TileHighQuality : RecordingsText.TileLight, name);

    /// <summary>The position next to the bar: time from the start, duration and time of day of the recording.</summary>
    public string PositionText(double position, double duration) =>
        $"{TimeSpan.FromSeconds(position):hh\\:mm\\:ss} / {TimeSpan.FromSeconds(duration):hh\\:mm\\:ss}  ·  {Start.AddSeconds(position):HH:mm:ss}";

    /// <summary>
    /// Scan by seeks: on every tick of the timer, if it has been playing for at least
    /// <see cref="ScanStepSeconds"/>, it seeks forward by (speed − 1) times as much.
    /// </summary>
    public ScanStep NextScan(bool playing, double position, double duration, TimeSpan sinceLastJump, out double target)
    {
        target = position + (ScanRate - 1) * ScanStepSeconds;
        if (ScanRate <= 1 || !playing || sinceLastJump.TotalSeconds < ScanStepSeconds) return ScanStep.Wait;
        return target >= duration ? ScanStep.End : ScanStep.Jump;
    }

    // ------------------------------------------------------------------ snapshot

    /// <summary>Which camera of the grid to take the snapshot of: the one in high quality, otherwise the first started.</summary>
    public static int? SnapshotChannel(IEnumerable<(int Channel, bool Started)> tiles, int? promoted)
    {
        var list = tiles.ToList();
        if (promoted is int p && list.Any(t => t.Channel == p)) return p;
        return list.Where(t => t.Started).Select(t => (int?)t.Channel).FirstOrDefault();
    }

    public void SnapshotSaved(string fileName, bool copied) =>
        Status.Set(TextLookup.Format(copied ? RecordingsText.SnapshotSavedAndCopied : RecordingsText.SnapshotSaved, fileName));

    public void SnapshotNotTaken() => Status.Set(RecordingsText.SnapshotNotTaken);

    public void SnapshotFailed(string message) => Status.Set(TextLookup.Format(RecordingsText.SnapshotFailed, message), error: true);
}
