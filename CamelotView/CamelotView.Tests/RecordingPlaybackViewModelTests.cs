using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// The playback state in the Recordings view, without a window and without LibVLC: titles,
/// status texts, long commands one at a time and their outcome, jump scanning.
/// </summary>
public class RecordingPlaybackViewModelTests
{
    private static readonly DateTime Start = new(2025, 1, 2, 1, 0, 0);
    private static readonly DateTime Stop = new(2025, 1, 2, 2, 0, 0);

    [Fact]
    public void A_single_camera_has_a_title_with_name_and_interval_and_starts_connecting()
    {
        var model = new RecordingPlaybackViewModel();

        model.BeginSingle("Ingresso", Start, Stop);

        Assert.Equal(PlaybackMode.Single, model.Mode);
        Assert.Equal($"Ingresso · {Start:dd/MM} 01:00:00 → 02:00:00", model.Title);
        Assert.Equal(("Connecting…", false), (model.Status.Text, model.Status.IsError));
        Assert.Equal("❚❚", model.PlayPauseGlyph);
        Assert.Equal("00:10:00 / 01:00:00  ·  01:10:00", model.PositionText(600, 3600));

        model.PlayerStarted(rate: 1);
        Assert.Equal("Playing", model.Status.Text);
        model.PlayerEnded();
        Assert.Equal(("End of range", "▶"), (model.Status.Text, model.PlayPauseGlyph));

        model.Close();
        Assert.Equal(PlaybackMode.None, model.Mode);
    }

    [Fact]
    public void A_failed_command_leaves_the_error_on_screen_and_tells_the_caller_not_to_go_on()
    {
        UiThread.Run(async () =>
        {
            var model = new RecordingPlaybackViewModel();
            model.BeginSingle("Ingresso", Start, Stop);
            bool followedUp = false;

            // Like the view: the follow-up (the "Playing x4" status) only if the command succeeded
            if (await model.RunCommandAsync("Speed x4…", () => throw new InvalidOperationException("session refused")))
            {
                followedUp = true;
                model.RateApplied(4, smooth: true, paused: false);
            }

            Assert.False(followedUp);
            Assert.Equal(("Error: session refused", true), (model.Status.Text, model.Status.IsError));
            Assert.False(model.IsCommandBusy);
        });
    }

    [Fact]
    public void One_command_at_a_time_and_controls_disabled_while_it_lasts()
    {
        UiThread.Run(async () =>
        {
            var model = new RecordingPlaybackViewModel();
            var busySeen = new List<bool>();
            model.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(model.IsCommandBusy)) busySeen.Add(model.IsCommandBusy); };
            using var release = new ManualResetEventSlim();

            var first = model.RunCommandAsync("Seeking…", () => release.Wait(TimeSpan.FromSeconds(5)));
            Assert.True(model.IsCommandBusy);
            Assert.Equal("Seeking…", model.Status.Text);
            Assert.False(await model.RunCommandAsync("Speed x2…", () => throw new InvalidOperationException("must not start")));
            Assert.Equal("Seeking…", model.Status.Text);

            release.Set();
            Assert.True(await first);
            Assert.Equal([true, false], busySeen);
        });
    }

    [Theory]
    [InlineData(1, true, false, "Playing", 1)]
    [InlineData(4, true, false, "Playing x4", 1)]
    [InlineData(4, false, false, "Fast scan x4", 4)]
    [InlineData(8, true, true, "Paused", 1)]
    public void The_speed_change_tells_whether_it_is_smooth_or_by_jumps(int rate, bool smooth, bool paused, string expected, int scanRate)
    {
        var model = new RecordingPlaybackViewModel();
        model.BeginSingle("Ingresso", Start, Stop);

        model.RateApplied(rate, smooth, paused);

        Assert.Equal(expected, model.Status.Text);
        Assert.Equal(scanRate, model.ScanRate);
        Assert.Equal(paused, model.IsPaused);
    }

    [Fact]
    public void During_jump_scanning_the_player_start_does_not_hide_the_status_and_resuming_finds_it_again()
    {
        var model = new RecordingPlaybackViewModel();
        model.BeginSingle("Ingresso", Start, Stop);
        model.RateApplied(4, smooth: false, paused: false);

        model.PlayerStarted(rate: 1);
        Assert.Equal("Fast scan x4", model.Status.Text);

        model.ShowPlaying(1, paused: true);
        Assert.Equal(("Paused", "▶"), (model.Status.Text, model.PlayPauseGlyph));
        model.ShowPlaying(1, paused: false);
        Assert.Equal("Fast scan x4", model.Status.Text);
    }

    [Fact]
    public void Scanning_jumps_every_two_seconds_by_what_the_speed_asks_and_stops_at_the_end()
    {
        var model = new RecordingPlaybackViewModel();
        model.BeginSingle("Ingresso", Start, Stop);

        Assert.Equal(ScanStep.Wait, model.NextScan(true, 100, 3600, TimeSpan.FromSeconds(5), out _));     // at x1 no jumps
        model.RateApplied(4, smooth: false, paused: false);
        Assert.Equal(ScanStep.Wait, model.NextScan(true, 100, 3600, TimeSpan.FromSeconds(1), out _));
        Assert.Equal(ScanStep.Wait, model.NextScan(false, 100, 3600, TimeSpan.FromSeconds(5), out _));   // paused
        Assert.Equal(ScanStep.Jump, model.NextScan(true, 100, 3600, TimeSpan.FromSeconds(2), out var target));
        Assert.Equal(106, target);
        Assert.Equal(ScanStep.End, model.NextScan(true, 3595, 3600, TimeSpan.FromSeconds(2), out _));

        model.ResetScan();
        Assert.Equal(ScanStep.Wait, model.NextScan(true, 100, 3600, TimeSpan.FromSeconds(5), out _));
    }

    [Fact]
    public void Several_cameras_together_tell_how_many_started_with_the_plan_note()
    {
        var model = new RecordingPlaybackViewModel();
        var plan = new TogetherPlan([(1, "Ingresso"), (2, "Cortile"), (3, "Garage")], " · 1 checked with no recording in this range");

        model.BeginTogether(plan, Start, Stop);
        Assert.Equal(PlaybackMode.Together, model.Mode);
        Assert.Equal($"3 cameras · {Start:dd/MM} 01:00:00 → 02:00:00", model.Title);
        Assert.Equal("Ingresso", model.ChannelName);

        model.ShowTogether(started: 3, total: 3, paused: false, rate: 1);
        Assert.Equal(("Playing · 1 checked with no recording in this range", false), (model.Status.Text, model.Status.IsError));
        model.ShowTogether(started: 2, total: 3, paused: false, rate: 4);
        Assert.Equal(("Playing x4 · 2 of 3 cameras started · 1 checked with no recording in this range", true), (model.Status.Text, model.Status.IsError));
        model.ShowTogether(started: 0, total: 3, paused: false, rate: 1);
        Assert.Equal(("The recorder did not start any camera", true), (model.Status.Text, model.Status.IsError));
        model.ShowTogether(started: 3, total: 3, paused: true, rate: 1);
        Assert.Equal("▶", model.PlayPauseGlyph);
    }

    [Fact]
    public void Tile_titles_and_snapshot_camera()
    {
        Assert.Equal("Cortile · high quality", RecordingPlaybackViewModel.TileTitle("Cortile", true, null, mainStream: true));
        Assert.Equal("Cortile · light", RecordingPlaybackViewModel.TileTitle("Cortile", true, null, mainStream: false));
        Assert.Equal("Cortile · not started", RecordingPlaybackViewModel.TileTitle("Cortile", false, "refused", mainStream: false));

        Assert.Equal(3, RecordingPlaybackViewModel.SnapshotChannel([(1, true), (3, true)], promoted: 3));
        Assert.Equal(2, RecordingPlaybackViewModel.SnapshotChannel([(1, false), (2, true)], promoted: null));
        Assert.Null(RecordingPlaybackViewModel.SnapshotChannel([(1, false)], promoted: null));
    }

    [Fact]
    public void Snapshot_outcome()
    {
        var model = new RecordingPlaybackViewModel();
        model.SnapshotSaved("Ingresso_20250102_010000.png", copied: true);
        Assert.Equal("Saved Ingresso_20250102_010000.png and copied to the clipboard", model.Status.Text);
        model.SnapshotSaved("Ingresso_20250102_010000.png", copied: false);
        Assert.Equal("Saved Ingresso_20250102_010000.png", model.Status.Text);
        model.SnapshotFailed("disk full");
        Assert.Equal(("Snapshot failed: disk full", true), (model.Status.Text, model.Status.IsError));
    }
}
