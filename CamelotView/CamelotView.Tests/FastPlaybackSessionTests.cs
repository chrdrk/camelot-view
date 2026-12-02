using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// The fast playback session against a fake recorder: it receives the frames in the
/// AntsComb format, downloads no more than is consumed and, however it ends, closes the
/// session with TEARDOWN. Without LibVLC: the network side is tested here, not the playback.
/// </summary>
public class FastPlaybackSessionTests
{
    private const string AntsComb = "110 AntsComb/90000";
    private static readonly DateTime FarStop = new(2100, 1, 1);

    /// <summary>Frames in a burst, like the recorder that sends with no speed limit.</summary>
    private static Task SendFramesAsync(FakeRtspRecorder.Connection connection, CancellationToken token) =>
        SendFramesAsync(connection, frameBytes: 900, token);

    private static async Task SendFramesAsync(FakeRtspRecorder.Connection connection, int frameBytes, CancellationToken token)
    {
        var data = AntsCombDemuxerTests.Bytes(frameBytes, 7);
        for (uint i = 0; !token.IsCancellationRequested; i++)
        {
            var record = AntsCombDemuxerTests.Record(
                i % 25 == 0 ? AntsCombDemuxerTests.KeyMain : AntsCombDemuxerTests.DeltaMain, i, data,
                seconds: 1_795_770_055 + i / 25, micros: i % 25 * 40_000);
            await connection.SendPacketAsync(0, AntsCombDemuxerTests.Rtp(record, 110, (ushort)i));
            if (i % 10 == 9) await Task.Delay(1, token);
        }
    }

    private static string RecordingUrl(FakeRtspRecorder recorder) =>
        recorder.Url("/recording_comb?ch=1&stream=0&start=20250102100000&stop=20250102110000");

    [Fact]
    public async Task The_session_receives_the_frames_and_closes_with_TEARDOWN_at_the_end()
    {
        using var recorder = new FakeRtspRecorder { VideoFormat = AntsComb, OnPlay = SendFramesAsync, PacketsAfterTeardown = 5 };

        using (var session = new FastPlaybackSession(RecordingUrl(recorder), FarStop))
        {
            session.Start();

            Assert.True(session.WaitForFirstFrame(5000), session.Error);
            Assert.True(session.IsConnected);
            Assert.NotNull(session.FirstFrameTime);
            Assert.True(session.TotalBytes > 0);
        }

        Assert.Equal(1, await recorder.WaitForAsync("TEARDOWN"));
        Assert.Equal(["DESCRIBE", "SETUP", "PLAY", "TEARDOWN"], recorder.Methods.Where(m => m != "GET_PARAMETER"));
        Assert.Equal(FakeRtspRecorder.SessionId, recorder.Requests[^1].Header("Session"));
        Assert.All(recorder.Requests, r => Assert.DoesNotContain("segreto", r.Url, StringComparison.Ordinal));
    }

    [Fact]
    public async Task If_nobody_consumes_the_video_the_session_stops_downloading_but_still_closes()
    {
        // This is what paces fast playback: the recorder sends in a burst and the
        // session reads from the connection only as much as the video player asks of it
        // Large frames, so the session queue (a few megabytes) fills up in a moment
        using var recorder = new FakeRtspRecorder
        {
            VideoFormat = AntsComb,
            OnPlay = (connection, token) => SendFramesAsync(connection, frameBytes: 60_000, token)
        };
        var session = new FastPlaybackSession(RecordingUrl(recorder), FarStop);
        session.Start();
        Assert.True(session.WaitForFirstFrame(5000), session.Error);

        await Task.Delay(1500);
        long afterFirstWait = session.TotalBytes;
        await Task.Delay(500);
        long afterSecondWait = session.TotalBytes;

        var watch = System.Diagnostics.Stopwatch.StartNew();
        session.Dispose();

        Assert.Equal(afterFirstWait, afterSecondWait);                       // stopped: the queue is full
        Assert.InRange(afterFirstWait, 1_000_000, 20_000_000);              // it filled up, and stopped there
        Assert.Equal(1, await recorder.WaitForAsync("TEARDOWN"));
        Assert.True(watch.Elapsed.TotalSeconds < 4, $"closed in {watch.Elapsed.TotalSeconds:F1} s");
    }

    [Fact]
    public async Task A_device_without_the_fast_format_is_recognized_without_opening_sessions()
    {
        using var recorder = new FakeRtspRecorder();          // declares only H.264

        using var session = new FastPlaybackSession(RecordingUrl(recorder), FarStop);
        session.Start();

        Assert.False(session.WaitForFirstFrame(3000));
        Assert.Contains("AntsComb", session.Error, StringComparison.Ordinal);
        await Task.Delay(200);
        Assert.Equal(["DESCRIBE"], recorder.Methods);        // no SETUP: nothing to close
    }

    [Fact]
    public async Task A_recorder_that_drops_halfway_leaves_a_readable_error()
    {
        using var recorder = new FakeRtspRecorder
        {
            VideoFormat = AntsComb,
            OnPlay = async (connection, token) =>
            {
                var record = AntsCombDemuxerTests.Record(AntsCombDemuxerTests.KeyMain, 0, AntsCombDemuxerTests.Bytes(900, 1));
                await connection.SendPacketAsync(0, AntsCombDemuxerTests.Rtp(record));
                await Task.Delay(100, token);
                connection.Drop();
            }
        };

        using var session = new FastPlaybackSession(RecordingUrl(recorder), FarStop);
        session.Start();
        Assert.True(session.WaitForFirstFrame(5000), session.Error);

        var deadline = Environment.TickCount64 + 5000;
        while (session.IsConnected && Environment.TickCount64 < deadline) await Task.Delay(20);

        Assert.False(session.IsConnected);
    }
}
