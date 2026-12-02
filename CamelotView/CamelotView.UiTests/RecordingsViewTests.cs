using System.Globalization;
using System.IO;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>
/// The Recordings view against the fake recorder: search (web interface), playback
/// (RTSP, in real time and in the fast format), seeks and starts from the two bars, exports and
/// snapshots. The driver starts the program with <c>--output-dir</c> in the test folder:
/// the files go there, without "Save as" and without clipboard.
/// </summary>
public sealed class RecordingsViewTests(ITestOutputHelper output)
{
    private static readonly DateOnly Today = FakeRecordingCatalog.Today;

    private static string Day(DateOnly day) => day.ToString("dd/MM", CultureInfo.InvariantCulture);

    [UiFact]
    public void The_search_shows_summary_list_and_day_timeline_rows_with_a_single_login_per_visit()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        Assert.Equal("Scegli giorno e telecamere, poi premi Cerca", app.Text("SummaryText"));
        Assert.Equal(4, page.ChannelChecks().Count);

        // Today, all the cameras: for each one an hour of continuous recording and a minute of motion
        Assert.Equal(RecordingsPage.SearchDone, page.Search());
        var summary = app.Text("SummaryText");
        Assert.Contains("8 intervalli, 4 h 04 min registrati, 4 con movimento", summary, StringComparison.Ordinal);
        var rows = page.SegmentRows();
        Assert.Equal(8, rows.Count);
        Assert.Equal(["Finta 1", "01:00:00", "02:00:00", "01:00:00"], rows[0][..4]);
        Assert.Equal(["Finta 1", "10:00:00", "10:01:00", "00:01:00"], rows[1][..4]);
        Assert.Equal(["Finta 4", "10:00:00"], rows[7][..2]);
        Assert.NotEqual(rows[0][4], rows[1][4]);                    // different types: continuous and motion
        Assert.Equal(4, page.TimelineChecks().Count);               // one day timeline row per camera
        Assert.True(app.IsShown("TimelineHintText"));
        Assert.False(app.IsShown("TimelineEmptyText"));
        Assert.True(app.Find("ExportButton").IsEnabled());
        var query = Assert.Single(recorder.Model.Recordings.Queries);
        Assert.Equal(Today, query.Day);
        Assert.Equal([1, 2, 3, 4], query.Channels);

        // Only the second camera
        page.ChooseChannels(1);
        Assert.Equal(RecordingsPage.SearchDone, page.Search());
        Assert.Equal(2, page.SegmentRows().Count);
        Assert.Single(page.TimelineChecks());
        Assert.Equal([2], recorder.Model.Recordings.Queries.Last().Channels);

        // The day before has no recordings: the day timeline row is there, empty, and the list is empty
        app.Find("PrevDayButton").Invoke();
        Assert.Equal(RecordingsPage.NoResults, page.Search());
        Assert.StartsWith("Nessuna registrazione il ", app.Text("SummaryText"), StringComparison.Ordinal);
        Assert.Empty(page.SegmentRows());
        Assert.False(app.IsShown("TimelineHintText"));
        Assert.False(app.Find("ExportButton").IsEnabled());
        Assert.Equal(Today.AddDays(-1), recorder.Model.Recordings.Queries.Last().Day);

        // The day after today cannot be chosen; "Today" brings back to today
        app.Find("TodayButton").Invoke();
        app.Find("NextDayButton").Invoke();
        Assert.Equal(RecordingsPage.SearchDone, page.Search());
        Assert.Equal(Today, recorder.Model.Recordings.Queries.Last().Day);

        // All the searches of the visit with a single login; a new visit makes another one
        Assert.Equal(1, recorder.Web.Logins);
        app.Find("NavLive").Select();
        app.WaitForStreams(4);
        page.Open();
        page.Search();
        Assert.Equal(2, recorder.Web.Logins);
        app.CloseAndVerify();
    }

    [UiFact]
    public void With_a_recorder_without_web_interface_the_search_says_why_there_are_no_recordings()
    {
        using var recorder = new FakeRecorder();
        recorder.Web.Mode = FakeWebMode.NotSupported;
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();

        Assert.Equal(RecordingsPage.Unavailable, page.Search());
        var summary = app.Text("SummaryText");
        Assert.Contains("interfaccia web", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("Nessuna registrazione", summary, StringComparison.Ordinal);
        Assert.Empty(page.SegmentRows());
        Assert.False(app.IsShown("TimelineEmptyText"));
        Assert.Equal(0, recorder.Web.Logins);
        Assert.Empty(recorder.Model.Recordings.Queries);

        app.CloseAndVerify();
    }

    [UiFact]
    public void An_interval_from_the_list_plays_pauses_resumes_and_Stop_closes_the_session()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();

        // The continuous hour of "Finta 1", in real time
        page.PlaySegment(0);
        Assert.Equal($"Finta 1 · {Day(Today)} 01:00:00 → 02:00:00", app.Text("PlaybackTitleText"));
        page.WaitForStatus("In riproduzione");
        var playback = Assert.Single(recorder.Rtsp.Playbacks);
        Assert.Equal((1, false, false), (playback.Channel, playback.Fast, playback.SubStream));
        Assert.Equal((Today.ToDateTime(new TimeOnly(1, 0)), Today.ToDateTime(new TimeOnly(2, 0))), (playback.Request.Start, playback.Request.Stop));
        Assert.InRange(page.MeasureRate(TimeSpan.FromSeconds(3)), 0.6, 1.4);

        // Pause: the position stops and the recorder stops sending
        app.Find("PlayPauseButton").Invoke();
        page.WaitForStatus("In pausa");
        Wait.For(() => playback.Pauses == 1, TimeSpan.FromSeconds(5), () => $"the recorder did not receive PAUSE: {playback}");
        int paused = page.Position();
        long frames = playback.FramesSent;
        Thread.Sleep(2500);
        Assert.Equal(paused, page.Position());
        Assert.InRange(playback.FramesSent - frames, 0, 2);

        // Resume: from the same point, on the same session
        app.Find("PlayPauseButton").Invoke();
        page.WaitForStatus("In riproduzione");
        Assert.InRange(page.MeasureRate(TimeSpan.FromSeconds(3)), 0.6, 1.4);
        Assert.Single(recorder.Rtsp.Playbacks);
        Assert.Equal(2, playback.PlayRanges.Count);
        app.Note($"second PLAY: {playback}");

        page.Stop();
        Assert.Equal(FakePlaybackEnd.Teardown, playback.End);
        Assert.Equal(0, recorder.Rtsp.SessionsWithoutTeardown);
        app.CloseAndVerify();
    }

    [UiFact]
    public void Speeds_x2_x4_x8_follow_the_requested_pace_with_a_single_session_and_x1_goes_back_to_real_time()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        page.PlaySegment(0);
        page.WaitForStatus("In riproduzione");
        recorder.Rtsp.ResetPeakPlaybacks();

        // x2: it switches to the fast format, from where it had got to
        int before = page.Position();
        page.SetSpeed(2);
        AssertRate(page.MeasureRate(TimeSpan.FromSeconds(5)), 2);
        page.SetSpeed(4);
        AssertRate(page.MeasureRate(TimeSpan.FromSeconds(5)), 4);
        page.SetSpeed(8);
        AssertRate(page.MeasureRate(TimeSpan.FromSeconds(5)), 8);
        // Changing between fast speeds opens no sessions: the reader sets the pace
        var afterFast = recorder.Rtsp.Playbacks;
        Assert.Equal([false, true], afterFast.Select(p => p.Fast));
        Assert.Equal(1, recorder.Rtsp.ActivePlaybacks);

        // x1: real time again, from the point reached
        int reached = page.Position();
        page.SetSpeed(1);
        AssertRate(page.MeasureRate(TimeSpan.FromSeconds(4)), 1);
        page.WaitForNoPlaybackExcept(1);
        var all = recorder.Rtsp.Playbacks;
        Assert.Equal([false, true, false], all.Select(p => p.Fast));
        Assert.Equal(1, recorder.Rtsp.PeakPlaybacks);
        var fast = all[1];
        Assert.Equal(FakePlaybackEnd.TeardownAndDrained, fast.End);
        Assert.True(fast.FramesSent > 0, $"the fast session sent nothing: {fast}");
        Assert.Equal([null], fast.PlayRanges);                      // fast format: PLAY without Range (PROTOCOL.md)
        // The new sessions start from the point reached: at x1 within a few seconds; from x8
        // between the position read on screen and the last frame received (the position runs at
        // eight times the clock between the read and the change, and the fast session reads ahead)
        var origin = all[0].Request.Start;
        Assert.InRange((fast.Request.Start - origin).TotalSeconds, before - 1, before + 3);
        Assert.InRange((all[2].Request.Start - origin).TotalSeconds, reached - 2, (fast.LastFrameTime!.Value - origin).TotalSeconds + 1);

        page.Stop();
        app.CloseAndVerify();
    }

    private static void AssertRate(double measured, int expected) =>
        Assert.True(measured >= expected * 0.7 && measured <= expected * 1.3, $"measured speed x{measured:F2}, expected x{expected}");

    [UiFact]
    public void Without_fast_format_x4_becomes_a_seek_scan_on_the_same_real_time_session()
    {
        using var recorder = new FakeRecorder();
        recorder.Rtsp.FastFormat = false;
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        page.PlaySegment(0);
        page.WaitForStatus("In riproduzione");
        recorder.Rtsp.ResetPeakPlaybacks();

        // x4: the fast format is refused, real time is reopened from the point reached and
        // the app advances by seeks (2 s played, 6 skipped) with PLAY Range on the same session
        page.SetSpeed(4, "Scansione rapida x4");
        Wait.For(() => recorder.Rtsp.Playbacks is [_, { FramesSent: > 0 }], TimeSpan.FromSeconds(10),
            () => $"expected two real-time playbacks: {string.Join(" | ", recorder.Rtsp.Playbacks)}");
        var scan = recorder.Rtsp.Playbacks[1];
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double rate = page.MeasureRate(TimeSpan.FromSeconds(8));
        Assert.InRange(rate, 2.5, 5.5);
        Assert.Equal(1, recorder.Rtsp.Count("404"));                 // a single attempt on the fast format
        var jumps = scan.PlayRanges.Skip(1).ToList();
        app.Note($"seeks: {scan}");
        Assert.True(jumps.Count >= 2 && jumps.All(j => j.HasValue), $"expected at least two PLAY with Range: {scan}");
        Assert.True(jumps.Zip(jumps.Skip(1)).All(p => p.Second > p.First), $"the seeks do not move forward: {scan}");
        // The recorder really sent video from further ahead than real time would cover
        double sent = (scan.LastFrameTime!.Value - scan.Request.Start).TotalSeconds;
        Assert.True(sent > 2 * clock.Elapsed.TotalSeconds, $"sent {sent:F1} s of recording in {clock.Elapsed.TotalSeconds:F1} s: {scan}");

        // x1: the same session goes on without any more seeks
        page.SetSpeed(1);
        Thread.Sleep(1000);
        int plays = scan.PlayRanges.Count;
        AssertRate(page.MeasureRate(TimeSpan.FromSeconds(4)), 1);
        Assert.Equal(plays, scan.PlayRanges.Count);
        Assert.Equal(2, recorder.Rtsp.Playbacks.Count);
        Assert.Equal(1, recorder.Rtsp.PeakPlaybacks);
        Assert.Equal(FakePlaybackEnd.Teardown, recorder.Rtsp.Playbacks[0].End);

        page.Stop();
        Assert.Equal(FakePlaybackEnd.Teardown, scan.End);
        app.CloseAndVerify();
    }

    [UiFact]
    public void Two_checked_cameras_play_together_and_Stop_closes_both_sessions()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();

        var checks = page.TimelineChecks();
        checks[0].SetChecked(true);
        checks[1].SetChecked(true);
        app.Note($"help below the rows: «{app.Text("MultiHintText")}»");
        recorder.Rtsp.ResetPeakPlaybacks();

        // "Play" on the continuous hour of "Finta 1", checked together with "Finta 2"
        page.PlaySegment(0, expectedPlaybacks: 2);
        Assert.Equal($"2 telecamere · {Day(Today)} 01:00:00 → 02:00:00", app.Text("PlaybackTitleText"));
        page.WaitForStatus("In riproduzione");
        Assert.Equal("Finta 1 · alta qualità", app.Find("MultiTitle0").Name());
        Assert.Equal("Finta 2 · alta qualità", app.Find("MultiTitle1").Name());
        var playbacks = recorder.Rtsp.Playbacks;
        Assert.Equal([1, 2], playbacks.Select(p => p.Channel).Order());
        Assert.All(playbacks, p => Assert.True(p.Fast && !p.SubStream && p.PlayRanges is [null], $"expected fast playback of the main stream, PLAY without Range: {p}"));
        Assert.InRange(page.MeasureRate(TimeSpan.FromSeconds(4)), 0.6, 1.4);

        // x4 on the same sessions: the reader sets the pace, no new sessions
        page.SetSpeed(4);
        AssertRate(page.MeasureRate(TimeSpan.FromSeconds(5)), 4);
        Assert.Equal(2, recorder.Rtsp.Playbacks.Count);

        page.Stop();
        Assert.All(recorder.Rtsp.Playbacks, p => Assert.Equal(FakePlaybackEnd.TeardownAndDrained, p.End));
        Assert.Equal(2, recorder.Rtsp.PeakPlaybacks);
        app.CloseAndVerify();
    }

    // ------------------------------------------------------------------ bars: seek and start

    [UiFact]
    public void The_seek_from_the_bar_in_real_time_repositions_the_same_session_forward_and_back()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        page.PlaySegment(0);
        page.WaitForStatus("In riproduzione");
        var playback = Assert.Single(recorder.Rtsp.Playbacks);
        var (value, maximum) = page.PositionBar();
        Assert.Equal(3600, maximum);
        Assert.InRange(value, 0, 10);

        // Forward: PLAY with Range on the same session, the position restarts from there in real time
        page.SeekTo(1800);
        Wait.For(() => page.Position() >= 1800, TimeSpan.FromSeconds(5), () => $"the position did not reach 1800 s: {page.Position()} s");
        Wait.For(() => playback.PlayRanges.Count >= 2, TimeSpan.FromSeconds(5), () => $"the recorder did not receive the seek: {playback}");
        Assert.InRange(playback.PlayRanges[^1]!.Value, 1798, 1802);
        Assert.InRange(page.MeasureRate(TimeSpan.FromSeconds(3)), 0.6, 1.4);
        Assert.InRange(page.PositionBar().Value, 1800, 1815);

        // Back, on the same session
        page.SeekTo(600);
        Wait.For(() => page.Position() is >= 600 and < 700, TimeSpan.FromSeconds(5), () => $"the position did not go back to 600 s: {page.Position()} s");
        Wait.For(() => playback.PlayRanges.Count >= 3, TimeSpan.FromSeconds(5), () => $"the recorder did not receive the seek: {playback}");
        Assert.InRange(playback.PlayRanges[^1]!.Value, 598, 602);
        Assert.Single(recorder.Rtsp.Playbacks);
        Assert.Equal("In riproduzione", page.Status);

        page.Stop();
        Assert.Equal(FakePlaybackEnd.Teardown, playback.End);
        app.CloseAndVerify();
    }

    [UiFact]
    public void The_seek_in_fast_playback_opens_a_new_session_from_the_requested_point_at_the_same_speed()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        page.PlaySegment(0);
        page.SetSpeed(4);
        Wait.For(() => recorder.Rtsp.Playbacks is [_, { FramesSent: > 0 }], TimeSpan.FromSeconds(10), () => "the fast session is not sending");
        recorder.Rtsp.ResetPeakPlaybacks();

        page.SeekTo(2400);
        Wait.For(() => recorder.Rtsp.Playbacks is [_, _, { FramesSent: > 0 }], TimeSpan.FromSeconds(10),
            () => $"no new session from the requested point: {string.Join(" | ", recorder.Rtsp.Playbacks)}");
        page.WaitForStatus("Riproduzione x4");
        page.WaitForNoPlaybackExcept(1);
        var all = recorder.Rtsp.Playbacks;
        var origin = all[0].Request.Start;
        var jump = all[2];
        Assert.True(jump.Fast, $"the seek in fast playback must stay in the fast format: {jump}");
        Assert.InRange((jump.Request.Start - origin).TotalSeconds, 2399, 2401);
        Assert.Equal(all[0].Request.Stop, jump.Request.Stop);
        Assert.Equal(FakePlaybackEnd.TeardownAndDrained, all[1].End);
        Assert.Equal(1, recorder.Rtsp.PeakPlaybacks);
        Assert.InRange(page.Position(), 2400, 2600);
        AssertRate(page.MeasureRate(TimeSpan.FromSeconds(4)), 4);

        page.Stop();
        app.CloseAndVerify();
    }

    [UiFact]
    public void The_seek_with_two_cameras_restarts_from_that_point_on_both()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        var checks = page.TimelineChecks();
        checks[0].SetChecked(true);
        checks[1].SetChecked(true);
        page.PlaySegment(0, expectedPlaybacks: 2);
        page.WaitForStatus("In riproduzione");
        recorder.Rtsp.ResetPeakPlaybacks();

        page.SeekTo(1200);
        Wait.For(() => recorder.Rtsp.Playbacks.Count == 4 && recorder.Rtsp.Playbacks.Skip(2).All(p => p.FramesSent > 0), TimeSpan.FromSeconds(15),
            () => $"expected two new sessions from the requested point: {string.Join(" | ", recorder.Rtsp.Playbacks)}");
        page.WaitForStatus("In riproduzione");
        page.WaitForNoPlaybackExcept(2);
        var all = recorder.Rtsp.Playbacks;
        var origin = all[0].Request.Start;
        Assert.Equal([1, 2], all.Skip(2).Select(p => p.Channel).Order());
        Assert.All(all.Skip(2), p => Assert.InRange((p.Request.Start - origin).TotalSeconds, 1199, 1201));
        Assert.All(all.Take(2), p => Assert.Equal(FakePlaybackEnd.TeardownAndDrained, p.End));
        app.Note($"maximum simultaneous playbacks during the seek: {recorder.Rtsp.PeakPlaybacks}");
        Assert.InRange(recorder.Rtsp.PeakPlaybacks, 2, 3);
        Wait.For(() => page.Position() >= 1200, TimeSpan.FromSeconds(5), () => $"the common position did not reach 1200 s: {page.Position()} s");
        Assert.InRange(page.MeasureRate(TimeSpan.FromSeconds(4)), 0.6, 1.4);

        page.Stop();
        Assert.All(recorder.Rtsp.Playbacks, p => Assert.Equal(FakePlaybackEnd.TeardownAndDrained, p.End));
        app.CloseAndVerify();
    }

    [UiFact]
    public void A_time_chosen_on_the_day_timeline_starts_playback_from_there_to_the_end_of_the_day()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        var bars = page.TimelineBars();
        Assert.Equal(["Giornata di Finta 1", "Giornata di Finta 2", "Giornata di Finta 3", "Giornata di Finta 4"], bars.Select(b => b.Name()));
        app.Note($"help text of the bar: «{bars[0].Current.HelpText}»");
        Assert.StartsWith("2 intervalli registrati: 01:00:00 → 02:00:00", bars[0].Current.HelpText, StringComparison.Ordinal);

        // Inside the continuous hour of "Finta 1": from that time to the end of the day, in real time
        page.ChooseTime(0, new TimeSpan(1, 30, 0));
        Assert.Equal($"Finta 1 · {Day(Today)} 01:30:00 → 23:59:59", app.Text("PlaybackTitleText"));
        page.WaitForStatus("In riproduzione");
        var first = Assert.Single(recorder.Rtsp.Playbacks);
        Assert.Equal((1, false), (first.Channel, first.Fast));
        Assert.Equal((Today.ToDateTime(new TimeOnly(1, 30)), Today.ToDateTime(new TimeOnly(23, 59, 59))), (first.Request.Start, first.Request.Stop));
        Assert.Equal(5400, page.ChosenTime(0));

        // A time without recording on "Finta 2": playback starts from the next interval (the 10:00 motion)
        page.ChooseTime(1, new TimeSpan(5, 0, 0));
        Assert.Equal($"Finta 2 · {Day(Today)} 10:00:00 → 23:59:59", app.Text("PlaybackTitleText"));
        page.WaitForStatus("In riproduzione");
        page.WaitForNoPlaybackExcept(1);
        var second = recorder.Rtsp.Playbacks[^1];
        Assert.Equal(2, second.Channel);
        Assert.Equal(Today.ToDateTime(new TimeOnly(10, 0)), second.Request.Start);
        Assert.Equal(FakePlaybackEnd.Teardown, first.End);

        page.Stop();
        app.CloseAndVerify();
    }

    [UiFact]
    public void With_several_cameras_checked_the_time_chosen_on_the_bar_starts_them_together_from_there()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        var checks = page.TimelineChecks();
        checks[0].SetChecked(true);
        checks[2].SetChecked(true);
        recorder.Rtsp.ResetPeakPlaybacks();

        // On the bar of "Finta 3": it starts, and "Finta 1" with it, from the same time
        page.ChooseTime(2, new TimeSpan(1, 15, 0), expectedPlaybacks: 2);
        Assert.Equal($"2 telecamere · {Day(Today)} 01:15:00 → 23:59:59", app.Text("PlaybackTitleText"));
        page.WaitForStatus("In riproduzione");
        Assert.Equal("Finta 3 · alta qualità", app.Find("MultiTitle0").Name());
        Assert.Equal("Finta 1 · alta qualità", app.Find("MultiTitle1").Name());
        var playbacks = recorder.Rtsp.Playbacks;
        Assert.Equal([1, 3], playbacks.Select(p => p.Channel).Order());
        Assert.All(playbacks, p => Assert.True(p.Fast && !p.SubStream && p.Request.Start == Today.ToDateTime(new TimeOnly(1, 15)),
            $"expected fast playback of the main stream from 01:15: {p}"));
        Assert.Equal(2, recorder.Rtsp.PeakPlaybacks);
        Assert.InRange(page.MeasureRate(TimeSpan.FromSeconds(4)), 0.6, 1.4);

        page.Stop();
        Assert.All(recorder.Rtsp.Playbacks, p => Assert.Equal(FakePlaybackEnd.TeardownAndDrained, p.End));
        app.CloseAndVerify();
    }

    // ------------------------------------------------------------------ exports and snapshots (test folder)

    [UiFact]
    public void The_list_is_exported_to_CSV_in_the_given_folder_without_asking_where()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();

        var file = page.ExportCsv();
        Assert.Equal($"registrazioni-{Today:yyyyMMdd}.csv", Path.GetFileName(file));
        Assert.Null(app.MessageBox());
        var lines = File.ReadAllLines(file);
        Assert.Equal(9, lines.Length);
        Assert.Equal("Data;Canale;Telecamera;Inizio;Fine;Durata;Tipo", lines[0]);
        Assert.StartsWith($"{Today:yyyy-MM-dd};1;Finta 1;01:00:00;02:00:00;01:00:00;", lines[1], StringComparison.Ordinal);
        Assert.StartsWith($"{Today:yyyy-MM-dd};4;Finta 4;10:00:00;10:01:00;00:01:00;", lines[8], StringComparison.Ordinal);
        Assert.Equal([0xEF, 0xBB, 0xBF], File.ReadAllBytes(file)[..3]);         // with the UTF-8 mark: Excel reads the accents
        app.CloseAndVerify();
    }

    [UiFact]
    public void A_short_clip_is_exported_in_the_fast_format_to_the_given_folder()
    {
        using var recorder = new FakeRecorder();
        recorder.Model.Recordings.Set(Today, 1, FakeSegment.At(FakeSegment.Continuous, "03:00:00", "03:00:06"));
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();

        page.StartClipExport(0);
        var status = page.WaitForClipExport();
        var name = $"Finta 1_{Today:yyyyMMdd}_030000.mp4";
        Assert.StartsWith($"Clip salvata: {name} (", status, StringComparison.Ordinal);
        Assert.Null(app.MessageBox());
        var file = new FileInfo(Path.Combine(app.OutputFolder, name));
        Assert.True(file.Exists && file.Length > 0, $"clip missing or empty: {file.FullName}");
        var export = Assert.Single(recorder.Rtsp.Playbacks);
        Assert.True(export.Fast && export.FramesSent > 0, $"expected the export from the fast format: {export}");
        Assert.Equal((Today.ToDateTime(new TimeOnly(3, 0)), Today.ToDateTime(new TimeOnly(3, 0, 6))), (export.Request.Start, export.Request.Stop));
        Assert.True(app.Find("PlayButton").IsEnabled(), "once the export is finished «Play» is available again");
        app.CloseAndVerify();
    }

    [UiFact]
    public void Without_fast_format_the_clip_is_exported_in_real_time()
    {
        using var recorder = new FakeRecorder();
        recorder.Rtsp.FastFormat = false;
        recorder.Model.Recordings.Set(Today, 1, FakeSegment.At(FakeSegment.Continuous, "03:00:00", "03:00:06"));
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();

        var clock = System.Diagnostics.Stopwatch.StartNew();
        page.StartClipExport(0);
        var status = page.WaitForClipExport();
        app.Note($"real-time export in {clock.Elapsed.TotalSeconds:F1} s");
        var name = $"Finta 1_{Today:yyyyMMdd}_030000.mp4";
        Assert.StartsWith($"Clip salvata: {name} (", status, StringComparison.Ordinal);
        var file = new FileInfo(Path.Combine(app.OutputFolder, name));
        Assert.True(file.Exists && file.Length > 0, $"clip missing or empty: {file.FullName}");
        Assert.Equal(1, recorder.Rtsp.Count("404"));                        // a single attempt on the fast format
        var export = Assert.Single(recorder.Rtsp.Playbacks);
        Assert.True(!export.Fast && export.FramesSent > 0, $"expected the real-time export: {export}");
        Assert.True(clock.Elapsed.TotalSeconds >= 6, "in real time the 6 s clip cannot arrive before 6 s");
        Wait.For(() => export.End == FakePlaybackEnd.Teardown, TimeSpan.FromSeconds(5), () => $"export session not closed: {export}");
        app.CloseAndVerify();
    }

    [UiFact]
    public void A_cancelled_export_closes_the_session_and_keeps_the_downloaded_part()
    {
        using var recorder = new FakeRecorder();
        recorder.Rtsp.FastFormat = false;
        recorder.Model.Recordings.Set(Today, 1, FakeSegment.At(FakeSegment.Continuous, "03:00:00", "03:05:00"));
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();

        page.StartClipExport(0);
        Wait.For(() => recorder.Rtsp.Playbacks is [{ FramesSent: > 50 }], TimeSpan.FromSeconds(15),
            () => $"the recorder is not sending: {string.Join(" | ", recorder.Rtsp.Playbacks)}");
        Assert.False(app.Find("PlayButton").IsEnabled(), "during the export there is no playback: the recorder handles few sessions");
        app.Find("ClipCancelButton").Invoke();
        var status = page.WaitForClipExport();
        var name = $"Finta 1_{Today:yyyyMMdd}_030000.mp4";
        Assert.StartsWith("Annullata: salvati 00:00:0", status, StringComparison.Ordinal);
        Assert.Contains(name, status, StringComparison.Ordinal);
        Assert.True(new FileInfo(Path.Combine(app.OutputFolder, name)).Length > 0, "the downloaded part is not in the file");
        var export = Assert.Single(recorder.Rtsp.Playbacks);
        Wait.For(() => export.End == FakePlaybackEnd.Teardown, TimeSpan.FromSeconds(5), () => $"export session not closed: {export}");
        Assert.False(app.IsShown("ClipCancelButton"));
        app.CloseAndVerify();
    }

    [UiFact]
    public void The_snapshot_during_playback_ends_up_in_the_given_folder_without_clipboard()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        page.PlaySegment(0);
        page.WaitForStatus("In riproduzione");
        page.MeasureRate(TimeSpan.FromSeconds(1));                      // a few frames on screen

        app.Find("PlaybackSnapshotButton").Invoke();
        Wait.For(() => page.Status.StartsWith("Salvato ", StringComparison.Ordinal), TimeSpan.FromSeconds(10), () => $"snapshot not saved: «{page.Status}»");
        var name = page.Status["Salvato ".Length..];
        Assert.Matches($@"^Finta 1_{Today:yyyyMMdd}_01\d{{4}}\.png$", name);   // no «e copiato negli appunti»
        var file = new FileInfo(Path.Combine(app.OutputFolder, name));
        Assert.True(file.Exists && file.Length > 0, $"snapshot missing or empty: {file.FullName}");

        page.Stop();
        app.CloseAndVerify();
    }

    [UiFact]
    public void Leaving_the_view_during_a_fast_playback_closes_the_session_and_the_live_view_restarts()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        page.PlaySegment(0);
        page.SetSpeed(4);

        app.Find("NavLive").Select();
        page.WaitForNoPlayback();
        var playbacks = recorder.Rtsp.Playbacks;
        Assert.Equal([FakePlaybackEnd.Teardown, FakePlaybackEnd.TeardownAndDrained], playbacks.Select(p => p.End));
        app.WaitForStreams(4);
        Assert.Equal(8, recorder.Rtsp.VideoPlays.Count);
        Assert.Equal(["Finta 1", "Finta 2", "Finta 3", "Finta 4"], app.TileNames());
        Assert.Empty(app.StrayVideoWindows());
        app.CloseAndVerify();
    }

    [UiFact]
    public void An_event_plays_with_lead_and_tail_and_closing_the_program_in_fast_playback_sends_the_TEARDOWN()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();

        // The minute of motion at 10:00: 10 s of lead and 5 of tail
        page.PlaySegment(1);
        Assert.Equal($"Finta 1 · {Day(Today)} 09:59:50 → 10:01:05", app.Text("PlaybackTitleText"));
        var first = Assert.Single(recorder.Rtsp.Playbacks);
        Assert.Equal(Today.ToDateTime(new TimeOnly(9, 59, 50)), first.Request.Start);
        Assert.Equal(Today.ToDateTime(new TimeOnly(10, 1, 5)), first.Request.Stop);
        page.SetSpeed(2);

        // Closing the program stops the playback like "Stop": TEARDOWN and reading up to the silence
        app.CloseAndVerify();
        Assert.Equal([FakePlaybackEnd.Teardown, FakePlaybackEnd.TeardownAndDrained], recorder.Rtsp.Playbacks.Select(p => p.End));
    }
}
