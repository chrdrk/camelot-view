using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// The evaluation of the performance test, on invented readings: a PC that copes, one with the
/// processor saturated, one that loses frames without a saturated processor, and the cases where
/// the data does not arrive at all (camera, recorder or network), which must not be blamed on the PC.
/// </summary>
public class PerformanceTestRunTests
{
    private const long UsualBytes = 500_000;

    /// <summary>
    /// Simulates <paramref name="seconds"/> readings of one second. <paramref name="perSecond"/> gives
    /// frames shown and lost; <paramref name="bytes"/> the bytes arrived (regular by default).
    /// </summary>
    private static PerformanceReport Run(int seconds, Func<int, int, (int Shown, int Lost)> perSecond, int channels = 2,
        double systemCpu = 20, double freeMemory = 50, Func<int, int, long>? bytes = null)
    {
        var run = new PerformanceTestRun();
        var totals = new (int Shown, int Lost, long Bytes)[channels];
        run.Add(Sample(0));
        for (int second = 1; second <= seconds; second++)
        {
            for (int channel = 0; channel < channels; channel++)
            {
                var (shown, lost) = perSecond(channel, second);
                totals[channel] = (totals[channel].Shown + shown, totals[channel].Lost + lost,
                                   totals[channel].Bytes + (bytes?.Invoke(channel, second) ?? UsualBytes));
            }
            run.Add(Sample(1));
        }
        return run.Evaluate();

        PerformanceSample Sample(double interval) => new(
            interval,
            Enumerable.Range(0, channels).ToDictionary(c => c + 1, c => new StreamCounters(totals[c].Shown, totals[c].Lost, 0, 0, totals[c].Bytes)),
            10, systemCpu, 800, freeMemory);
    }

    [Fact]
    public void Regular_streams_and_an_idle_PC_give_a_good_result()
    {
        // The LibVLC counters swing by a few frames from one second to the next
        var report = Run(30, (c, s) => (s % 2 == 0 ? 27 : 23, 0));

        Assert.Equal(PerformanceLevel.Good, report.Level);
        Assert.All(report.Streams, s => Assert.Equal(25.0, s.ShownPerSecond, 1));
        Assert.All(report.Streams, s => Assert.Equal(0, s.LocalStutterSeconds + s.ArrivalGapSeconds));
        Assert.Empty(report.Suggestions);
    }

    [Fact]
    public void Lost_frames_with_a_saturated_processor_give_an_insufficient_result_and_point_to_the_processor()
    {
        var report = Run(30, (c, s) => (21, 5), systemCpu: 96);

        Assert.Equal(PerformanceLevel.Insufficient, report.Level);
        Assert.All(report.Streams, s => Assert.True(s.LostPercent > 15));
        Assert.Contains(report.Findings, f => f.Contains("processore è saturo", StringComparison.Ordinal));
    }

    [Fact]
    public void Lost_frames_without_a_saturated_processor_point_to_the_graphics_card()
    {
        var report = Run(30, (c, s) => (22, 3), systemCpu: 30);

        Assert.Equal(PerformanceLevel.Insufficient, report.Level);
        Assert.Contains(report.Suggestions, s => s.Contains("scheda video", StringComparison.Ordinal));
    }

    [Fact]
    public void Stutters_with_data_arriving_regularly_are_blamed_on_the_PC_even_without_lost_frames()
    {
        // One second in three only a third of the frames reach the screen, but everything arrives from the network
        var report = Run(30, (c, s) => (s % 3 == 0 ? 8 : 25, 0));

        Assert.Equal(PerformanceLevel.Insufficient, report.Level);
        Assert.All(report.Streams, s => Assert.Equal(10, s.LocalStutterSeconds));
        Assert.All(report.Streams, s => Assert.Equal(0, s.ArrivalGapSeconds));
    }

    [Fact]
    public void A_single_camera_losing_frames_among_many_regular_ones_is_not_the_PC_s_fault()
    {
        // Six cameras, idle processor: only the second loses 5% (like a camera with an
        // irregular stream). A struggling PC would lose them on all of them
        var report = Run(30, (c, s) => c == 1 ? (20, s % 2 == 0 ? 2 : 0) : (25, 0), channels: 6, systemCpu: 12);

        Assert.Equal(PerformanceLevel.Good, report.Level);
        Assert.NotEqual(PerformanceLevel.Good, report.Streams[1].Level);
        Assert.Contains(report.Findings, f => f.Contains("non in questo PC", StringComparison.Ordinal));
    }

    [Fact]
    public void Frames_lost_on_streams_that_already_arrive_incomplete_are_not_the_PC_s_fault()
    {
        // Three cameras out of six lose frames, but the timing check says their streams
        // arrive slowed down: the PC has nothing to do with it (case measured on an installation)
        var run = new PerformanceTestRun();
        var totals = new int[6, 2];
        run.Add(Sample(0));
        for (int second = 1; second <= 30; second++)
        {
            for (int c = 0; c < 6; c++) { totals[c, 0] += c < 3 ? 21 : 25; totals[c, 1] += c < 3 ? 2 : 0; }
            run.Add(Sample(1));
        }
        PerformanceSample Sample(double interval) => new(interval,
            Enumerable.Range(0, 6).ToDictionary(c => c + 1, c => new StreamCounters(totals[c, 0], totals[c, 1], 0, 0, 500_000L * totals[c, 0] / 25)),
            10, 12, 800, 50);

        Assert.Equal(PerformanceLevel.Insufficient, run.Evaluate().Level);

        var report = run.Evaluate(new HashSet<int> { 1, 2, 3 });
        Assert.Equal(PerformanceLevel.Good, report.Level);
        Assert.True(report.Streams[0].SourceLimited);
        Assert.False(report.Streams[5].SourceLimited);
        Assert.Contains(report.Findings, f => f.Contains("non contano in questo giudizio", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Findings, f => f.Contains("non stavano riproducendo", StringComparison.Ordinal));
    }

    [Fact]
    public void Many_cameras_losing_frames_remain_the_PC_s_fault()
    {
        var report = Run(30, (c, s) => c < 3 ? (21, 3) : (25, 0), channels: 6, systemCpu: 12);

        Assert.Equal(PerformanceLevel.Insufficient, report.Level);
    }

    [Fact]
    public void Few_lost_frames_give_a_borderline_result()
    {
        // 4% lost on the first channel: above the background noise, below the threshold of visible stutters
        var report = Run(50, (c, s) => (c == 0 && s % 2 == 0 ? 23 : 25, c == 0 && s % 2 == 0 ? 2 : 0));

        Assert.Equal(PerformanceLevel.Borderline, report.Level);
        Assert.Equal(PerformanceLevel.Borderline, report.Streams[0].Level);
        Assert.Equal(PerformanceLevel.Good, report.Streams[1].Level);
    }

    [Fact]
    public void The_background_noise_of_lost_frames_does_not_lower_the_result()
    {
        // One frame lost every four seconds (1%): it happens even on an idle PC
        var report = Run(40, (c, s) => (25, s % 4 == 0 ? 1 : 0), channels: 6);

        Assert.Equal(PerformanceLevel.Good, report.Level);
        Assert.All(report.Streams, s => Assert.Equal(PerformanceLevel.Good, s.Level));
    }

    [Fact]
    public void A_camera_whose_data_does_not_arrive_is_not_the_PC_s_fault()
    {
        // Channel 1 stays three seconds without data, then receives it all at once and discards
        // ten frames because they are late by now: neither the gap nor that tail is blamed on the PC
        var report = Run(30,
            (c, s) => c == 0 && s is >= 10 and <= 12 ? (0, 0) : c == 0 && s == 13 ? (25, 10) : (25, 0),
            bytes: (c, s) => c == 0 && s is >= 10 and <= 12 ? 0 : UsualBytes);

        Assert.Equal(PerformanceLevel.Good, report.Level);
        Assert.Equal(3, report.Streams[0].ArrivalGapSeconds);
        Assert.Equal(0, report.Streams[0].LocalStutterSeconds);
        Assert.Equal(0.0, report.Streams[0].LostPercent, 3);
        Assert.Equal(0, report.SharedArrivalGapSeconds);
        Assert.Contains(report.Findings, f => f.Contains("Non dipende da questo PC", StringComparison.Ordinal));
    }

    [Fact]
    public void Data_missing_from_several_cameras_in_the_same_seconds_points_to_the_recorder()
    {
        var report = Run(30,
            (c, s) => s is 10 or 11 ? (2, 0) : (25, 0),
            channels: 4,
            bytes: (c, s) => s is 10 or 11 ? UsualBytes / 10 : UsualBytes);

        Assert.Equal(PerformanceLevel.Good, report.Level);
        Assert.Equal(2, report.SharedArrivalGapSeconds);
        Assert.Contains(report.Findings, f => f.Contains("registratore", StringComparison.Ordinal));
        Assert.Contains(report.Suggestions, s => s.Contains("Alleggerisci il registratore", StringComparison.Ordinal));
    }

    [Fact]
    public void A_very_busy_processor_or_almost_exhausted_memory_lowers_a_good_result()
    {
        Assert.Equal(PerformanceLevel.Borderline, Run(20, (c, s) => (25, 0), systemCpu: 78).Level);
        Assert.Equal(PerformanceLevel.Borderline, Run(20, (c, s) => (25, 0), freeMemory: 6).Level);
    }

    [Fact]
    public void A_stream_reconnected_during_the_test_does_not_produce_negative_numbers()
    {
        var run = new PerformanceTestRun();
        run.Add(new PerformanceSample(0, new Dictionary<int, StreamCounters> { [1] = new(1000, 0, 0, 0) }, 0, 0, 0, 100));
        run.Add(new PerformanceSample(1, new Dictionary<int, StreamCounters> { [1] = new(1025, 0, 0, 0) }, 10, 20, 800, 50));
        run.Add(new PerformanceSample(1, new Dictionary<int, StreamCounters> { [1] = new(3, 0, 0, 0) }, 10, 20, 800, 50));      // restarted from zero
        run.Add(new PerformanceSample(1, new Dictionary<int, StreamCounters> { [1] = new(28, 0, 0, 0) }, 10, 20, 800, 50));

        var stream = Assert.Single(run.Evaluate().Streams);
        Assert.Equal(25.0, stream.ShownPerSecond, 1);
        Assert.Equal(1, stream.SourceGlitches);
    }

    [Fact]
    public void Without_measurable_streams_the_result_says_the_test_did_not_succeed()
    {
        var run = new PerformanceTestRun();
        run.Add(new PerformanceSample(0, new Dictionary<int, StreamCounters>(), 0, 0, 0, 100));
        run.Add(new PerformanceSample(1, new Dictionary<int, StreamCounters>(), 10, 20, 800, 50));

        Assert.Equal(PerformanceLevel.NoData, run.Evaluate().Level);
    }
}
