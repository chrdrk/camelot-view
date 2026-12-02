using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// The verdict on a stream's continuity from the frame times, on invented sequences that
/// mirror the measured ones: regular streams, the defect seen on a real channel (video
/// delivered at 66% with a 4-second jump every 13) and the edge cases of the counter.
/// </summary>
public class StreamContinuityTests
{
    private const uint Step25 = 3600;     // 40 ms at 90 kHz

    /// <summary>Regular stream: one frame every <paramref name="stepTicks"/>, delivered in real time.</summary>
    private static ContinuityAnalyzer Regular(double seconds, uint stepTicks = Step25, uint first = 1000)
    {
        var analyzer = new ContinuityAnalyzer();
        uint ts = first;
        for (double t = 0; t < seconds; t += stepTicks / ContinuityAnalyzer.ClockRate)
        {
            analyzer.AddFrame(ts, t);
            ts = unchecked(ts + stepTicks);
        }
        return analyzer;
    }

    [Fact]
    public void A_regular_stream_at_25_frames_is_complete()
    {
        var result = Regular(20).Build();

        Assert.True(result.IsComplete);
        Assert.Equal(25.0, result.FramesPerSecond, 1);
        Assert.Equal(1.0, result.Pace, 2);
        Assert.Empty(result.Jumps);
        Assert.Equal("completo", result.Describe());
    }

    [Fact]
    public void The_sub_stream_at_15_frames_with_alternating_steps_is_complete()
    {
        // The cameras derive 15 frames from 25: steps of 80, 80 and 40 ms
        var analyzer = new ContinuityAnalyzer();
        uint ts = 0; double t = 0;
        uint[] pattern = { 7200, 7200, 3600 };
        for (int i = 0; i < 300; i++)
        {
            analyzer.AddFrame(ts, t);
            ts += pattern[i % 3];
            t += pattern[i % 3] / ContinuityAnalyzer.ClockRate;
        }

        var result = analyzer.Build();
        Assert.True(result.IsComplete);
        Assert.Equal(15.0, result.FramesPerSecond, 1);
    }

    [Fact]
    public void The_defect_seen_for_real_is_recognized_slowed_video_and_forward_jumps()
    {
        // The frames have regular times but arrive every 60 ms instead of 40; every 13 seconds
        // of clock time the source jumps forward by 4.3 seconds to catch up
        var analyzer = new ContinuityAnalyzer();
        uint ts = 5000; double nextJump = 13;
        for (double t = 0; t < 45; t += 0.0606)
        {
            if (t >= nextJump)
            {
                ts += (uint)(4.3 * ContinuityAnalyzer.ClockRate);
                nextJump += 13;
            }
            analyzer.AddFrame(ts, t);
            ts += Step25;
        }

        var result = analyzer.Build();
        Assert.False(result.IsComplete);
        Assert.Equal(3, result.Jumps.Count);
        Assert.Equal(12.9, result.MissingSeconds, 1);
        Assert.InRange(result.Pace, 0.62, 0.70);
        Assert.Equal(13.0, result.Jumps[0].AtSeconds, 0);
        Assert.Contains("3 salti", result.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_stream_delivered_slowly_but_without_jumps_counts_as_slowed_down()
    {
        var analyzer = new ContinuityAnalyzer();
        uint ts = 0;
        for (double t = 0; t < 20; t += 0.0606)
        {
            analyzer.AddFrame(ts, t);
            ts += Step25;
        }

        var result = analyzer.Build();
        Assert.False(result.IsComplete);
        Assert.Empty(result.Jumps);
        Assert.Contains("rallentato", result.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_wraparound_of_the_time_counter_is_not_mistaken_for_a_jump()
    {
        // The 32-bit counter restarts from zero during the check
        var result = Regular(20, first: uint.MaxValue - 100 * Step25).Build();

        Assert.True(result.IsComplete);
        Assert.Empty(result.Jumps);
    }

    [Fact]
    public void Times_that_go_backward_signal_a_restarted_stream()
    {
        var analyzer = new ContinuityAnalyzer();
        uint ts = 9_000_000; double t = 0;
        for (int i = 0; i < 400; i++)
        {
            if (i == 200) ts = 1000;                      // the source restarted the stream
            analyzer.AddFrame(ts, t);
            ts += Step25;
            t += 0.04;
        }

        var result = analyzer.Build();
        Assert.False(result.IsComplete);
        Assert.Single(result.Jumps);
    }

    [Fact]
    public void A_long_silence_with_regular_times_is_an_interruption()
    {
        // Three seconds with nothing arriving, then the backlogged frames all together
        var analyzer = new ContinuityAnalyzer();
        uint ts = 0;
        for (int i = 0; i < 500; i++)
        {
            double due = i * 0.04;
            analyzer.AddFrame(ts, due is > 8 and < 11 ? 11 : due);
            ts += Step25;
        }

        var result = analyzer.Build();
        Assert.False(result.IsComplete);
        Assert.Empty(result.Jumps);
        Assert.Contains("interruzione", result.Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void Without_frames_the_check_is_not_valid()
    {
        var analyzer = new ContinuityAnalyzer();
        analyzer.AddFrame(0, 0);

        var result = analyzer.Build();
        Assert.False(result.Measured);
        Assert.False(result.IsComplete);
        Assert.Equal("non controllato", result.Describe());
    }

    [Fact]
    public void The_summary_tells_all_complete_from_one_incomplete_and_says_which()
    {
        var ok = Regular(20).Build();
        var slow = new ContinuityAnalyzer();
        uint ts = 0;
        for (double t = 0; t < 20; t += 0.0606) { slow.AddFrame(ts, t); ts += Step25; }

        var allGood = ContinuitySummary.Build(new[] { ("Camera 1", ok), ("Camera 3", ok) });
        Assert.True(allGood.AllComplete);
        Assert.Equal("Flussi in arrivo: tutti completi", allGood.Headline);
        Assert.Empty(allGood.Suggestions);

        var oneBad = ContinuitySummary.Build(new[] { ("Camera 1", ok), ("Camera 2", slow.Build()), ("Camera 3", ok) });
        Assert.False(oneBad.AllComplete);
        Assert.Equal("Flussi in arrivo: 1 su 3 incompleto", oneBad.Headline);
        Assert.Contains(oneBad.Findings, f => f.Contains("Camera 2", StringComparison.Ordinal));
        Assert.Contains(oneBad.Findings, f => f.Contains("Questo PC non c'entra", StringComparison.Ordinal));
    }

    [Fact]
    public void If_no_stream_can_be_checked_the_summary_says_so()
    {
        var none = ContinuitySummary.Build(new[] { ("Camera 1", ContinuityResult.Failed("rifiutato")) });

        Assert.False(none.AllComplete);
        Assert.Equal("Flussi in arrivo: non controllati", none.Headline);
    }
}
