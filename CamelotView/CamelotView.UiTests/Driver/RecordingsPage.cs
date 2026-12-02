using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using CamelotView.UiTests.Fakes;

namespace CamelotView.UiTests;

/// <summary>
/// The Recordings view as the tests see it: search, list of intervals, day timeline rows
/// and playback controls, all by identifier (x:Name) and with UI Automation
/// commands. The two hand-drawn bars (day and position) are sliders with the value
/// in seconds: setting it does what the click does. The position for measuring the pace is read from
/// the text next to the bar, which has a resolution of one second like the bar.
/// </summary>
public sealed partial class RecordingsPage(AppSession app, FakeRecorder recorder)
{
    public const string SearchDone = "Ricerca completata";
    public const string NoResults = "Nessun risultato";
    public const string Unavailable = "Registrazioni non disponibili";

    /// <summary>Opens the view and waits until the live view has closed its sessions.</summary>
    public void Open()
    {
        app.Find("NavRecordings").Select();
        Wait.For(() => app.IsShown("SearchButton"), TimeSpan.FromSeconds(10), () => "the Recordings view did not appear");
        Wait.For(() => recorder.Rtsp.OpenSessions == 0, TimeSpan.FromSeconds(10), () => $"live view sessions still open: {recorder.Rtsp.OpenSessions}");
        app.Note("Recordings view");
    }

    /// <summary>Presses "Search" and waits for the outcome; returns the status text of the search.</summary>
    public string Search()
    {
        var before = recorder.Model.Recordings.Queries.Count;
        app.Find("SearchButton").Invoke();
        Wait.For(() => app.Find("SearchButton").IsEnabled() && IsFinished(app.Text("SearchStatusText")), TimeSpan.FromSeconds(20),
            () => $"the search did not finish: «{app.Text("SearchStatusText")}»");
        var status = app.Text("SearchStatusText");
        app.Note($"search: «{status}» · «{app.Text("SummaryText")}» · requests to the recorder {recorder.Model.Recordings.Queries.Count - before}");
        return status;
    }

    private static bool IsFinished(string status) =>
        status is SearchDone or NoResults or Unavailable || status.StartsWith("Errore", StringComparison.Ordinal);

    // ------------------------------------------------------------------ list and day timeline

    /// <summary>The rows of the list of intervals: camera, start, end, duration, type.</summary>
    public List<string[]> SegmentRows()
    {
        var grid = (GridPattern)app.Find("SegmentsGrid").GetCurrentPattern(GridPattern.Pattern);
        int rows = grid.Current.RowCount, columns = grid.Current.ColumnCount;
        return Enumerable.Range(0, rows)
            .Select(r => Enumerable.Range(0, columns).Select(c => grid.GetItem(r, c).Value()).ToArray())
            .ToList();
    }

    /// <summary>Selects a row of the list and waits until "Play" becomes enabled.</summary>
    public void SelectSegment(int row)
    {
        var rows = app.Find("SegmentsGrid").FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.DataItem));
        Assert.True(rows.Count > row, $"the list has {rows.Count} rows, row {row} requested");
        rows[row].Select();
        Wait.For(() => app.Find("PlayButton").IsEnabled(), TimeSpan.FromSeconds(5), () => "«Play» did not become enabled after the selection");
    }

    /// <summary>The check boxes of the day timeline rows, one per searched camera, in order.</summary>
    public List<AutomationElement> TimelineChecks() => app.Find("TimelineList").FindAllOfType(ControlType.CheckBox);

    /// <summary>The day timelines, one per searched camera, in order (sliders with the value in seconds since midnight).</summary>
    public List<AutomationElement> TimelineBars() => app.Find("TimelineList").FindAllOfType(ControlType.Slider);

    /// <summary>
    /// Chooses a time on the day timeline of a row, like the click at that point, and waits
    /// until the recorder is sending the video of <paramref name="expectedPlaybacks"/> new playbacks.
    /// </summary>
    public void ChooseTime(int row, TimeSpan time, int expectedPlaybacks = 1)
    {
        int before = recorder.Rtsp.Playbacks.Count;
        var bars = TimelineBars();
        Assert.True(bars.Count > row, $"the day timeline rows are {bars.Count}, row {row} requested");
        Range(bars[row]).SetValue(time.TotalSeconds);
        WaitForPlaybacks(before, expectedPlaybacks);
        app.Note($"from day timeline {row} at {time}: «{app.Text("PlaybackTitleText")}»");
    }

    private static RangeValuePattern Range(AutomationElement e) => (RangeValuePattern)e.GetCurrentPattern(RangeValuePattern.Pattern);

    /// <summary>The value of the day timeline of a row: the last time chosen, in seconds.</summary>
    public double ChosenTime(int row) => Range(TimelineBars()[row]).Current.Value;

    /// <summary>The position bar: value and end of scale in seconds from the start of the interval.</summary>
    public (double Value, double Maximum) PositionBar()
    {
        var range = Range(app.Find("PositionBar")).Current;
        return (range.Value, range.Maximum);
    }

    /// <summary>Seeks to a point with the position bar, like the click; waits until the bar accepts commands.</summary>
    public void SeekTo(double seconds)
    {
        var bar = app.Find("PositionBar");
        Wait.For(() => bar.IsEnabled(), TimeSpan.FromSeconds(10), () => "the position bar stays disabled");
        Range(bar).SetValue(seconds);
        app.Note($"seek to {seconds:F0} s");
    }

    /// <summary>The camera check boxes in the search panel, in order.</summary>
    public List<AutomationElement> ChannelChecks() => app.Find("ChannelList").FindAllOfType(ControlType.CheckBox);

    /// <summary>Searches only the given cameras (positions in the list, from 0).</summary>
    public void ChooseChannels(params int[] positions)
    {
        var checks = ChannelChecks();
        for (int i = 0; i < checks.Count; i++) checks[i].SetChecked(positions.Contains(i));
    }

    // ------------------------------------------------------------------ exports

    /// <summary>
    /// Presses "Export CSV" and waits for the outcome; returns the file written in the test folder
    /// (with <c>--output-dir</c> the program does not ask where to save).
    /// </summary>
    public string ExportCsv()
    {
        app.Find("ExportButton").Invoke();
        Wait.For(() => app.Text("SearchStatusText").StartsWith("Esportato: ", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            () => $"the export of the list did not finish: «{app.Text("SearchStatusText")}»");
        var name = app.Text("SearchStatusText")["Esportato: ".Length..];
        app.Note($"list exported: {name}");
        return Path.Combine(app.OutputFolder, name);
    }

    /// <summary>Selects a row and presses "Export clip"; waits until the export has started.</summary>
    public void StartClipExport(int row)
    {
        SelectSegment(row);
        app.Find("ExportClipButton").Invoke();
        Wait.For(() => app.IsShown("ClipCancelButton") || IsClipFinished(app.Text("ClipExportStatusText")), TimeSpan.FromSeconds(15),
            () => $"the export did not start: «{app.Text("ClipExportStatusText")}» · «{app.Text("SearchStatusText")}»");
        app.Note($"export: «{app.Text("ClipExportStatusText")}»");
    }

    /// <summary>Waits for the end of the clip export and returns its outcome on screen.</summary>
    public string WaitForClipExport(int seconds = 30)
    {
        Wait.For(() => IsClipFinished(app.Text("ClipExportStatusText")), TimeSpan.FromSeconds(seconds),
            () => $"the export did not finish: «{app.Text("ClipExportStatusText")}»");
        var status = app.Text("ClipExportStatusText");
        app.Note($"export finished: «{status}»");
        return status;
    }

    private static bool IsClipFinished(string status) =>
        !status.StartsWith("Esportazione ", StringComparison.Ordinal) && !status.StartsWith("Connessione", StringComparison.Ordinal)
        && !status.StartsWith("Annullamento", StringComparison.Ordinal) && status.Length > 0
        || status.StartsWith("Esportazione annullata", StringComparison.Ordinal) || status.StartsWith("Esportazione fallita", StringComparison.Ordinal);

    // ------------------------------------------------------------------ playback

    /// <summary>Selects a row and presses "Play"; waits until the recorder has the session playing.</summary>
    public void PlaySegment(int row, int expectedPlaybacks = 1)
    {
        int before = recorder.Rtsp.Playbacks.Count;
        SelectSegment(row);
        app.Find("PlayButton").Invoke();
        WaitForPlaybacks(before, expectedPlaybacks);
        app.Note($"playback: «{app.Text("PlaybackTitleText")}»");
    }

    /// <summary>Waits for the playback panel and for the video of <paramref name="expected"/> playbacks started after the first <paramref name="before"/>.</summary>
    public void WaitForPlaybacks(int before, int expected)
    {
        Wait.For(() => app.IsShown("PlaybackTitleText"), TimeSpan.FromSeconds(10), () => "the playback panel did not appear");
        Wait.For(() => recorder.Rtsp.Playbacks.Skip(before).Count(p => p.FramesSent > 0) >= expected, TimeSpan.FromSeconds(15),
            () => $"the recorder is not sending video: {string.Join(" | ", recorder.Rtsp.Playbacks.Skip(before))}");
    }

    public string Status => app.Text("PlaybackStatusText");

    public void WaitForStatus(string expected, int seconds = 15) =>
        Wait.For(() => Status == expected, TimeSpan.FromSeconds(seconds), () => $"playback status «{Status}», expected «{expected}»");

    [GeneratedRegex(@"^(\d+):(\d\d):(\d\d) / ")]
    private static partial Regex PositionPattern();

    /// <summary>The position in seconds read from the text next to the bar ("hh:mm:ss / hh:mm:ss · time").</summary>
    public int Position()
    {
        var text = app.Text("PositionText");
        var m = PositionPattern().Match(text);
        Assert.True(m.Success, $"unreadable position: «{text}»");
        return Int(m.Groups[1].Value) * 3600 + Int(m.Groups[2].Value) * 60 + Int(m.Groups[3].Value);
    }

    private static int Int(string s) => int.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>
    /// Seconds of recording per second of wall clock, measured over the given duration. The position
    /// on screen has a resolution of one second and updates every half second: it waits until it
    /// changes, measures from there and up to its next change at the end.
    /// </summary>
    public double MeasureRate(TimeSpan span)
    {
        int start = WaitForPositionChange();
        var clock = Stopwatch.StartNew();
        Thread.Sleep(span);
        int end = WaitForPositionChange();
        double rate = (end - start) / clock.Elapsed.TotalSeconds;
        app.Note($"position from {start} s to {end} s in {clock.Elapsed.TotalSeconds:F1} s: x{rate:F2}");
        return rate;
    }

    private int WaitForPositionChange()
    {
        int first = Position();
        int now = first;
        Wait.For(() => (now = Position()) != first, TimeSpan.FromSeconds(5), () => $"the position stays at {first} s («{Status}»)");
        return now;
    }

    /// <summary>
    /// Chooses a speed (1, 2, 4, 8) and waits until it is in effect: the status on screen is the
    /// given one or, if missing, the one of smooth playback at that speed.
    /// </summary>
    public void SetSpeed(int rate, string? expectedStatus = null)
    {
        app.Find($"Speed{rate}").Select();
        WaitForStatus(expectedStatus ?? (rate == 1 ? "In riproduzione" : $"Riproduzione x{rate}"));
        Wait.For(() => app.Find("Speed1").IsEnabled(), TimeSpan.FromSeconds(10), () => "the speed buttons stay disabled");
        app.Note($"speed x{rate}");
    }

    /// <summary>Presses "Stop" and waits until the panel disappears and the recorder has no more playbacks.</summary>
    public void Stop()
    {
        app.Find("StopPlaybackButton").Invoke();
        Wait.For(() => !app.IsShown("PlaybackTitleText"), TimeSpan.FromSeconds(10), () => "the playback panel is still on screen");
        WaitForNoPlayback();
    }

    /// <summary>
    /// Waits until every playback is closed and, for the fast ones, until the client has also closed
    /// the connection after the TEARDOWN (the final state says whether it read to the end).
    /// </summary>
    public void WaitForNoPlayback() =>
        Wait.For(() => recorder.Rtsp.ActivePlaybacks == 0 && recorder.Rtsp.Playbacks.All(IsFinal), TimeSpan.FromSeconds(10),
            () => $"playbacks still open on the recorder: {string.Join(" | ", recorder.Rtsp.Playbacks)}");

    /// <summary>Like <see cref="WaitForNoPlayback"/>, leaving open the last <paramref name="stillPlaying"/> (the ones in progress).</summary>
    public void WaitForNoPlaybackExcept(int stillPlaying) =>
        Wait.For(() => recorder.Rtsp.ActivePlaybacks == stillPlaying && recorder.Rtsp.Playbacks.SkipLast(stillPlaying).All(IsFinal), TimeSpan.FromSeconds(10),
            () => $"earlier playbacks still open on the recorder: {string.Join(" | ", recorder.Rtsp.Playbacks)}");

    private static bool IsFinal(FakePlayback p) => p.End != FakePlaybackEnd.Open && !(p.Fast && p.End == FakePlaybackEnd.Teardown);
}
