using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// The search of the Recordings view, without a window: checks before starting, results,
/// summary, "no recordings" kept apart from "recorder cannot be queried", superseded
/// searches, ticks of the cameras to play together. The service is the real one, on a
/// fake recorder in place of the network.
/// </summary>
public class RecordingSearchViewModelTests
{
    private static readonly DateTime Today = new(2025, 1, 2);

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2025, 1, 2, 12, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    /// <summary>Channel 1: one continuous hour and one minute of motion; channel 2: one continuous hour.</summary>
    private const string TwoChannels = """
        {"data": {"search_result": [
            {"ch": 0, "data": [[1, 3600, 7200, 255], [2, 36000, 36060, 255]]},
            {"ch": 1, "data": [[1, 3600, 7200, 255]]}
        ]}}
        """;

    private static AppConfig Config(int cameras = 2, string ip = "192.0.2.10")
    {
        var config = FakeNvrWeb.Config(ip);
        config.Cameras = Enumerable.Range(1, cameras).Select(i => new CameraConfig { Channel = i, Name = $"Telecamera {i}", Position = i }).ToList();
        return config;
    }

    /// <summary>The model as the view creates it: a single session for the whole visit.</summary>
    private static RecordingSearchViewModel Model(FakeNvrWeb web, AppConfig config)
    {
        NvrApiService? session = null;
        var model = new RecordingSearchViewModel(() => session ??= web.Open(config), new FixedClock());
        model.LoadChannels(config);
        return model;
    }

    [Fact]
    public void Before_starting_it_checks_recorder_cameras_and_day_without_calling_the_recorder()
    {
        UiThread.Run(async () =>
        {
            var web = new FakeNvrWeb();
            var model = Model(web, Config());

            Assert.Equal(SearchOutcome.Invalid, await model.SearchAsync("", Today, RecordingType.All));
            Assert.StartsWith("Registratore non configurato", model.Status.Text, StringComparison.Ordinal);
            Assert.True(model.Status.IsError);

            Assert.Equal(SearchOutcome.Invalid, await model.SearchAsync("192.0.2.10", Today.AddDays(1), RecordingType.All));
            Assert.Equal("Il giorno scelto è nel futuro", model.Status.Text);

            model.SelectAll(false);
            Assert.Equal(SearchOutcome.Invalid, await model.SearchAsync("192.0.2.10", Today, RecordingType.All));
            Assert.Equal("Seleziona almeno una telecamera", model.Status.Text);

            Assert.Empty(web.Calls);
            Assert.Equal(RecordingSearchViewModel.InitialSummary, model.Summary);
        });
    }

    [Fact]
    public void The_results_fill_list_day_rows_and_summary_with_a_single_login()
    {
        UiThread.Run(async () =>
        {
            var web = new FakeNvrWeb();
            web.Answer("frmFlashVideoQuery", TwoChannels);
            var model = Model(web, Config(cameras: 3));

            Assert.Equal(SearchOutcome.Found, await model.SearchAsync("192.0.2.10", Today, RecordingType.All));

            Assert.Equal(3, model.Segments.Count);
            Assert.Equal([1, 2, 3], model.Timelines.Select(r => r.Channel));          // one row per searched camera, even if empty
            Assert.Equal([2, 1, 0], model.Timelines.Select(r => r.Segments.Count));
            Assert.Equal("Telecamera 1", model.Timelines[0].Name);
            Assert.EndsWith(": 3 intervalli, 2 h 01 min registrati, 1 con movimento", model.Summary, StringComparison.Ordinal);
            Assert.Equal(("Ricerca completata", false), (model.Status.Text, model.Status.IsError));
            Assert.Equal((false, true, true), (model.ShowTimelineEmpty, model.ShowTimelineHint, model.ShowMultiHint));
            Assert.True(model.CanExport);
            Assert.False(model.IsSearching);
            Assert.Equal(DateOnly.FromDateTime(Today), model.ResultDay);

            // A second search reuses the login: the recorder has no logout
            await model.SearchAsync("192.0.2.10", Today, RecordingType.Motion);
            Assert.Equal(1, web.SessionsOpened);
            Assert.Equal(1, web.Calls.Count(c => c == "frmUserLogin"));
        });
    }

    [Fact]
    public void A_day_without_recordings_says_no_recordings()
    {
        UiThread.Run(async () =>
        {
            var web = new FakeNvrWeb();
            web.Answer("frmFlashVideoQuery", """{"data": {"search_result": []}}""");
            var model = Model(web, Config());

            Assert.Equal(SearchOutcome.Empty, await model.SearchAsync("192.0.2.10", Today, RecordingType.All));

            Assert.StartsWith("Nessuna registrazione il ", model.Summary, StringComparison.Ordinal);
            Assert.Equal(("Nessun risultato", false), (model.Status.Text, model.Status.IsError));
            Assert.Empty(model.Segments);
            Assert.Equal(2, model.Timelines.Count);
            Assert.Equal((false, false, false), (model.ShowTimelineEmpty, model.ShowTimelineHint, model.ShowMultiHint));
            Assert.False(model.CanExport);
        });
    }

    [Fact]
    public void A_recorder_that_cannot_be_queried_does_not_become_no_recordings()
    {
        UiThread.Run(async () =>
        {
            var web = new FakeNvrWeb();
            web.Answer("frmUserLogin", null);                   // no web interface
            var model = Model(web, Config());

            Assert.Equal(SearchOutcome.Unavailable, await model.SearchAsync("192.0.2.10", Today, RecordingType.All));

            Assert.Equal(("Registrazioni non disponibili", true), (model.Status.Text, model.Status.IsError));
            Assert.DoesNotContain("Nessuna registrazione", model.Summary, StringComparison.Ordinal);
            Assert.NotEqual(RecordingSearchViewModel.InitialSummary, model.Summary);
            Assert.False(model.ShowTimelineEmpty);
            Assert.DoesNotContain("frmFlashVideoQuery", web.Calls);
            Assert.False(model.IsSearching);
        });
    }

    [Fact]
    public void A_search_superseded_by_another_does_not_touch_the_results_and_does_not_re_enable_Search()
    {
        UiThread.Run(async () =>
        {
            var web = new FakeNvrWeb();
            web.Answer("frmFlashVideoQuery", TwoChannels);
            var model = Model(web, Config());
            var hold = web.HoldNext("frmFlashVideoQuery", honorCancellation: false);

            var first = model.SearchAsync("192.0.2.10", Today, RecordingType.All);
            await hold.Reached.Task;
            Assert.True(model.IsSearching);
            Assert.Equal("Ricerca in corso su 2 telecamere…", model.Status.Text);

            web.Answer("frmFlashVideoQuery", """{"data": {"search_result": [{"ch": 1, "data": [[1, 0, 60, 255]]}]}}""");
            var second = model.SearchAsync("192.0.2.10", Today, RecordingType.All);
            hold.Release.SetResult();

            Assert.Equal(SearchOutcome.Found, await second);
            Assert.Equal(SearchOutcome.Cancelled, await first);
            var only = Assert.Single(model.Segments);
            Assert.Equal(2, only.Channel);
            Assert.False(model.IsSearching);
        });
    }

    [Fact]
    public void The_ticks_to_play_together_have_a_maximum_and_stay_from_one_search_to_the_next()
    {
        UiThread.Run(async () =>
        {
            var web = new FakeNvrWeb();
            web.Answer("frmFlashVideoQuery", TwoChannels);
            var model = Model(web, Config(cameras: 5));
            await model.SearchAsync("192.0.2.10", Today, RecordingType.All);
            Assert.StartsWith("Per riprodurre più telecamere insieme spuntane da 2 a 4", model.MultiHint.Text, StringComparison.Ordinal);

            foreach (var row in model.Timelines.Take(2)) Tick(model, row);
            Assert.Equal("2 telecamere spuntate: clicca sulla barra di una di loro per riprodurle insieme", model.MultiHint.Text);

            foreach (var row in model.Timelines.Skip(2)) Tick(model, row);
            Assert.Equal([true, true, true, true, false], model.Timelines.Select(r => r.IsMultiSelected));
            Assert.True(model.MultiHint.IsError);
            Assert.StartsWith("Si possono riprodurre insieme al massimo 4 telecamere", model.MultiHint.Text, StringComparison.Ordinal);

            // With one tick removed, a new search finds the other three again
            model.Timelines[1].IsMultiSelected = false;
            model.TogetherChanged(model.Timelines[1]);
            await model.SearchAsync("192.0.2.10", Today, RecordingType.All);
            Assert.Equal([true, false, true, true, false], model.Timelines.Select(r => r.IsMultiSelected));
            Assert.False(model.MultiHint.IsError);
        });
    }

    /// <summary>Like the click on the check box: the data binding changes the tick, then the event arrives.</summary>
    private static void Tick(RecordingSearchViewModel model, TimelineRow row)
    {
        row.IsMultiSelected = true;
        model.TogetherChanged(row);
    }

    [Fact]
    public void Together_only_if_the_chosen_camera_is_ticked_and_the_others_have_recordings_in_the_interval()
    {
        UiThread.Run(async () =>
        {
            var web = new FakeNvrWeb();
            web.Answer("frmFlashVideoQuery", TwoChannels);
            var model = Model(web, Config(cameras: 3));
            await model.SearchAsync("192.0.2.10", Today, RecordingType.All);
            var start = Today.AddHours(1);
            var stop = Today.AddHours(2);

            // Only one ticked: on its own
            Tick(model, model.Timelines[0]);
            Assert.Null(model.PlanTogether(1, "Telecamera 1", start, stop, deviceSupportsTogether: true));

            // 1 and 3 ticked, 2 chosen, which is not ticked: on its own
            Tick(model, model.Timelines[2]);
            Assert.Null(model.PlanTogether(2, "Telecamera 2", start, stop, deviceSupportsTogether: true));

            // 1 chosen: 3 has no recordings, so on its own, and it is said
            Assert.Null(model.PlanTogether(1, "Telecamera 1", start, stop, deviceSupportsTogether: true));
            Assert.StartsWith("Le altre telecamere spuntate non hanno registrazioni", model.Status.Text, StringComparison.Ordinal);

            // 2 ticked as well: 1 and 2 together, with the note about 3
            Tick(model, model.Timelines[1]);
            var plan = model.PlanTogether(1, "Telecamera 1", start, stop, deviceSupportsTogether: true);
            Assert.NotNull(plan);
            Assert.Equal(new[] { (1, "Telecamera 1"), (2, "Telecamera 2") }, plan.Channels);
            Assert.Equal(" · 1 spuntate senza registrazione in questo intervallo", plan.Note);

            // A device without fast playback of the sub stream does not allow it
            Assert.Null(model.PlanTogether(1, "Telecamera 1", start, stop, deviceSupportsTogether: false));
            Assert.True(model.Status.IsError);
        });
    }

    [Fact]
    public void The_day_does_not_go_past_today_and_the_camera_choices_stay_on_reopening()
    {
        var web = new FakeNvrWeb();
        var config = Config(cameras: 3);
        var model = Model(web, config);

        Assert.Equal(Today.AddDays(-1), model.Shift(Today, -1));
        Assert.Null(model.Shift(Today, +1));
        Assert.Equal(Today, model.Shift(null, 0));

        model.Channels[1].IsSelected = false;
        config.Cameras.Add(new CameraConfig { Channel = 4, Name = "Nuova", Position = 4 });
        model.LoadChannels(config);
        Assert.Equal([true, false, true, true], model.Channels.Select(c => c.IsSelected));
    }
}
