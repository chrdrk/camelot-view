using System.Collections.ObjectModel;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>Camera that can be selected in the search panel.</summary>
public sealed partial class ChannelChoice : ObservableObject
{
    public ChannelChoice() => IsSelected = true;

    public int Channel { get; init; }
    public string Name { get; init; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>Day timeline row: a camera with its intervals of the searched day.</summary>
public sealed partial class TimelineRow : ObservableObject
{
    public int Channel { get; init; }
    public string Name { get; init; } = string.Empty;
    public DateOnly Date { get; init; }
    public IReadOnlyList<RecordingSegment> Segments { get; init; } = [];

    /// <summary>Ticked among the cameras to play together.</summary>
    [ObservableProperty]
    public partial bool IsMultiSelected { get; set; }
}

/// <summary>How a search ended.</summary>
public enum SearchOutcome
{
    /// <summary>Not started: something is missing (recorder, cameras, valid day). The reason is in the status.</summary>
    Invalid,
    Found,
    /// <summary>The recorder answered: no recordings.</summary>
    Empty,
    /// <summary>The recorder cannot be queried (login refused, interface missing): it is not "no recordings".</summary>
    Unavailable,
    Failed,
    /// <summary>Superseded by a new search or by leaving the view.</summary>
    Cancelled,
}

/// <summary>The cameras to play together, the first being the chosen one, and the note on the ticked ones left out.</summary>
public sealed record TogetherPlan(IReadOnlyList<(int Channel, string Name)> Channels, string Note);

/// <summary>
/// The search of the Recordings view: cameras and day to search, checks before
/// starting, results (list and day timeline rows), summary and status, ticks of the cameras
/// to play together. The session with the recorder is given by the view (one per visit, see
/// <c>NvrApiService</c>): here it is only used.
///
/// Created and used on the UI thread; the view applies the state to the controls at every
/// change (<see cref="ObservableObject.PropertyChanged"/>, also of <see cref="Status"/> and <see cref="MultiHint"/>).
/// </summary>
public sealed partial class RecordingSearchViewModel : ObservableObject
{
    /// <summary>The summary before the first search.</summary>
    public static string InitialSummary => RecordingsText.SearchPrompt;

    /// <summary>How many cameras are played together at most.</summary>
    public const int MaxTogether = MultiPlaybackService.MaxChannels;

    private readonly Func<NvrApiService> _session;
    private readonly TimeProvider _clock;

    /// <summary>Cameras ticked for playing together: they survive the searches.</summary>
    private readonly HashSet<int> _together = [];
    private CancellationTokenSource? _cts;

    public RecordingSearchViewModel(Func<NvrApiService> session, TimeProvider clock)
    {
        _session = session;
        _clock = clock;
        Summary = InitialSummary;
        ShowTimelineEmpty = true;
        UpdateMultiHint(tooMany: false);
    }

    public ObservableCollection<ChannelChoice> Channels { get; } = [];
    public ObservableCollection<TimelineRow> Timelines { get; } = [];
    public ObservableCollection<RecordingSegment> Segments { get; } = [];

    /// <summary>The status line under "Search".</summary>
    public StatusLine Status { get; } = new();

    /// <summary>The help line under the day timeline rows: how to play several cameras, or the warning about the maximum (error).</summary>
    public StatusLine MultiHint { get; } = new();

    [ObservableProperty]
    public partial string Summary { get; private set; }

    [ObservableProperty]
    public partial bool IsSearching { get; private set; }

    [ObservableProperty]
    public partial bool ShowTimelineEmpty { get; private set; }

    [ObservableProperty]
    public partial bool ShowTimelineHint { get; private set; }

    [ObservableProperty]
    public partial bool ShowMultiHint { get; private set; }

    /// <summary>The day of the results on screen.</summary>
    public DateOnly ResultDay { get; private set; }

    public bool CanExport => Segments.Count > 0 && !IsSearching;

    public DateTime Today => _clock.GetLocalNow().Date;

    /// <summary>The configured cameras, at every opening of the view: the previous choices stay.</summary>
    public void LoadChannels(AppConfig config)
    {
        var previous = Channels.ToDictionary(c => c.Channel, c => c.IsSelected);
        Channels.Clear();
        foreach (var cam in config.Cameras.Where(c => c.Enabled).OrderBy(c => c.Position))
            Channels.Add(new ChannelChoice { Channel = cam.Channel, Name = cam.Name, IsSelected = previous.GetValueOrDefault(cam.Channel, true) });
        Status.Set(string.Empty);
    }

    public void SelectAll(bool selected)
    {
        foreach (var c in Channels) c.IsSelected = selected;
    }

    /// <summary>The day moved by <paramref name="days"/>, or null if it would end up in the future.</summary>
    public DateTime? Shift(DateTime? day, int days)
    {
        var d = (day ?? Today).AddDays(days);
        return d.Date > Today ? null : d;
    }

    /// <summary>Cancels the search in progress (leaving the view).</summary>
    public void Cancel() => _cts?.Cancel();

    /// <summary>
    /// Searches the recordings of the day on the chosen cameras. First it checks that it can:
    /// recorder configured, at least one camera, day not in the future.
    /// </summary>
    public async Task<SearchOutcome> SearchAsync(string? recorderAddress, DateTime? chosenDay, RecordingType types)
    {
        var day = (chosenDay ?? Today).Date;
        var selected = Channels.Where(c => c.IsSelected).Select(c => c.Channel).ToList();
        var problem = string.IsNullOrWhiteSpace(recorderAddress) ? RecordingsText.RecorderNotConfigured
            : selected.Count == 0 ? RecordingsText.SelectAtLeastOneCamera
            : day > Today ? RecordingsText.DayInFuture
            : null;
        if (problem != null)
        {
            Status.Set(problem, error: true);
            return SearchOutcome.Invalid;
        }

        _cts?.Cancel();
        var cts = new CancellationTokenSource();
        _cts = cts;
        Segments.Clear();
        Timelines.Clear();
        IsSearching = true;
        Status.Set(TextLookup.FormatCount(selected.Count, RecordingsText.SearchingOne, RecordingsText.SearchingMany));
        try
        {
            var names = Channels.ToDictionary(c => c.Channel, c => c.Name);
            var date = DateOnly.FromDateTime(day);
            var result = await _session().SearchRecordingsAsync(date, selected, types, names, cts.Token);
            if (cts.IsCancellationRequested) return SearchOutcome.Cancelled;
            Show(date, selected, names, result);
            return result.Count == 0 ? SearchOutcome.Empty : SearchOutcome.Found;
        }
        catch (OperationCanceledException)
        {
            Status.Set(RecordingsText.SearchCancelled);
            return SearchOutcome.Cancelled;
        }
        catch (NvrUnavailableException ex)
        {
            Log.Warning("Recordings", $"Search not possible: {ex.Reason}");
            ShowTimelineEmpty = false;
            Summary = ex.Message;
            Status.Set(RecordingsText.RecordingsUnavailable, error: true);
            return SearchOutcome.Unavailable;
        }
        catch (Exception ex) when (ExpectedFailures.IsDeviceRequest(ex))
        {
            Log.Error("Recordings", "Search failed", ex);
            Status.Set(TextLookup.Format(RecordingsText.ErrorWithMessage, ex.Message), error: true);
            return SearchOutcome.Failed;
        }
        finally
        {
            if (ReferenceEquals(_cts, cts)) IsSearching = false;
        }
    }

    private void Show(DateOnly day, List<int> channels, Dictionary<int, string> names, List<RecordingSegment> result)
    {
        ResultDay = day;
        foreach (var s in result) Segments.Add(s);
        foreach (var ch in channels)
        {
            // The ticks of the previous search stay, always within the maximum
            bool ticked = _together.Contains(ch) && Timelines.Count(r => r.IsMultiSelected) < MaxTogether;
            Timelines.Add(new TimelineRow { Channel = ch, Name = names[ch], Date = day, Segments = result.Where(s => s.Channel == ch).ToList(), IsMultiSelected = ticked });
        }
        ShowTimelineEmpty = Timelines.Count == 0;
        ShowTimelineHint = result.Count > 0;
        ShowMultiHint = result.Count > 0 && Timelines.Count > 1;
        UpdateMultiHint(tooMany: false);

        var total = TimeSpan.FromSeconds(result.Sum(s => s.Duration.TotalSeconds));
        var motion = result.Count(s => s.Type.HasFlag(RecordingType.Motion));
        var date = day.ToDateTime(TimeOnly.MinValue);
        Summary = result.Count == 0
            ? TextLookup.Format(RecordingsText.NoRecordingsOnDay, date)
            : TextLookup.Format(TextLookup.Plural(result.Count, RecordingsText.DaySummaryOne, RecordingsText.DaySummaryMany), date, result.Count, FormatDuration(total), motion);
        Status.Set(result.Count == 0 ? RecordingsText.NoResults : RecordingsText.SearchCompleted);
    }

    public static string FormatDuration(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes:D2} min" : $"{t.Minutes} min {t.Seconds:D2} s";

    // ------------------------------------------------------------------ several cameras together

    /// <summary>
    /// The tick of a row has just changed: the camera joins or leaves those played
    /// together. Beyond <see cref="MaxTogether"/> the tick is removed and the help becomes a warning.
    /// </summary>
    public void TogetherChanged(TimelineRow row)
    {
        bool tooMany = row.IsMultiSelected && Timelines.Count(r => r.IsMultiSelected) > MaxTogether;
        if (tooMany) row.IsMultiSelected = false;
        foreach (var r in Timelines)
        {
            if (r.IsMultiSelected) _together.Add(r.Channel);
            else _together.Remove(r.Channel);
        }
        UpdateMultiHint(tooMany);
    }

    private void UpdateMultiHint(bool tooMany)
    {
        int ticked = Timelines.Count(r => r.IsMultiSelected);
        var text = tooMany ? TextLookup.Format(RecordingsText.TooManyTogether, MaxTogether)
            : ticked > 1 ? TextLookup.Format(RecordingsText.CamerasTicked, ticked)
            : TextLookup.Format(RecordingsText.HowToPlayTogether, MaxTogether);
        MultiHint.Set(text, tooMany);
    }

    /// <summary>
    /// Whether the chosen camera is to be played together with others: only if it is among the ticked ones and there is
    /// at least one other. Together with it the other ticked ones that have a recording
    /// in the interval, up to the maximum. Null = playback of it alone; when there is a reason to
    /// tell (device that does not allow it, no other with recordings) it writes it in the status.
    /// </summary>
    /// <param name="deviceSupportsTogether">The device offers fast playback of the sub stream, which is needed to play several together.</param>
    public TogetherPlan? PlanTogether(int channel, string name, DateTime start, DateTime stop, bool deviceSupportsTogether)
    {
        var ticked = Timelines.Where(r => r.IsMultiSelected).ToList();
        if (ticked.Count < 2 || ticked.All(r => r.Channel != channel)) return null;
        if (!deviceSupportsTogether)
        {
            Status.Set(RecordingsText.TogetherNotSupported, error: true);
            return null;
        }

        var others = ticked.Where(r => r.Channel != channel).ToList();
        var recorded = others
            .Where(r => r.Segments.Any(s => s.EndDateTime > start && s.StartDateTime < stop))
            .Select(r => (r.Channel, r.Name))
            .Take(MaxTogether - 1)
            .ToList();
        if (recorded.Count == 0)
        {
            Status.Set(RecordingsText.OthersNotRecorded);
            return null;
        }

        int left = others.Count - recorded.Count;
        return new TogetherPlan([(channel, name), .. recorded], left > 0 ? TextLookup.FormatCount(left, RecordingsText.TogetherLeftOutOne, RecordingsText.TogetherLeftOutMany) : string.Empty);
    }
}
