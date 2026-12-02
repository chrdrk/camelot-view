using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Motion detection by frame comparison (the fallback), with frames written by hand instead of
/// LibVLC. The analysis rounds are called directly, without waiting for the timer. What matters
/// most is that an error in one round does not stop detection: the round runs on a pool thread,
/// where an unhandled exception would close the program.
/// </summary>
public class MotionDetectionServiceTests
{
    private static readonly byte[] Dark = new byte[100];
    private static readonly byte[] Light = Enumerable.Repeat((byte)255, 100).ToArray();

    /// <summary>Scripted frames: for each channel, what to return at call n (from 0).</summary>
    private sealed class ScriptedFrames(Func<int, int, byte[]?> script) : IFrameSource
    {
        private readonly Dictionary<int, int> _calls = new();

        public void EnableCapture(int channel, int width, int height) { }

        public void DisableCapture(int channel) { }

        public byte[]? GetLastFrame(int channel)
        {
            int n = _calls.GetValueOrDefault(channel);
            _calls[channel] = n + 1;
            return script(channel, n);
        }
    }

    /// <summary>A service started on the given channels, with the timer so slow that it never fires during the test.</summary>
    private static MotionDetectionService Started(Func<int, int, byte[]?> script, params int[] channels)
    {
        var service = new MotionDetectionService(new ScriptedFrames(script)) { AnalysisIntervalMs = 3_600_000 };
        service.Start(channels);
        return service;
    }

    private static List<(int Channel, bool Motion)> Record(MotionDetectionService service)
    {
        var events = new List<(int, bool)>();
        service.MotionStateChanged += (_, e) => events.Add((e.Channel, e.IsMotionDetected));
        return events;
    }

    [Fact]
    public void Two_different_frames_give_a_motion()
    {
        using var service = Started((_, n) => n == 0 ? Dark : Light, 1);
        var events = Record(service);

        service.AnalyzeOnce();
        service.AnalyzeOnce();

        Assert.Equal(new[] { (1, true) }, events);
    }

    [Fact]
    public void An_error_in_one_round_does_not_stop_the_following_rounds()
    {
        using var service = Started((_, n) => n switch
        {
            0 => throw new InvalidOperationException("frame not available"),
            1 => Dark,
            _ => Light
        }, 1);
        var events = Record(service);

        service.AnalyzeOnce();      // the error stays in the round: it does not escape
        service.AnalyzeOnce();
        service.AnalyzeOnce();

        Assert.Equal(new[] { (1, true) }, events);
    }

    [Fact]
    public void A_failing_channel_does_not_stop_the_others()
    {
        using var service = Started((ch, n) => ch == 1
            ? throw new InvalidOperationException("broken channel")
            : n == 0 ? Dark : Light, 1, 2);
        var events = Record(service);

        service.AnalyzeOnce();
        service.AnalyzeOnce();

        Assert.Equal(new[] { (2, true) }, events);
    }

    [Fact]
    public void An_error_of_a_listener_does_not_stop_the_end_of_the_motion()
    {
        using var service = Started((_, n) => n == 0 ? Dark : Light, 1);
        service.MotionCooldownMs = 0;
        var events = Record(service);
        service.MotionStateChanged += (_, _) => throw new InvalidOperationException("the listener has a defect");

        service.AnalyzeOnce();
        service.AnalyzeOnce();      // motion: the listener throws
        Thread.Sleep(20);
        service.AnalyzeOnce();      // frame equal to the previous one: the motion ends, and the listener throws again

        Assert.Equal(new[] { (1, true), (1, false) }, events);
    }

    [Fact]
    public void After_the_stop_a_round_does_nothing()
    {
        int calls = 0;
        using var service = Started((_, _) =>
        {
            calls++;
            return Dark;
        }, 1);

        service.Stop();
        service.AnalyzeOnce();

        Assert.Equal(0, calls);
    }
}
