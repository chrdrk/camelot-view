using System.Text;
using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// The RTSP sessions the program opens by hand, tested against a fake recorder on this PC:
/// opening, reading and above all closing. Real devices handle few sessions at once, so a
/// session left open is a defect paid for later: here it is checked that every session
/// opened gets its TEARDOWN.
/// </summary>
public class RtspSessionTests
{
    private const string BasicAuth = "Basic dXRlbnRlOnNlZ3JldG8=";   // utente:segreto

    private static AppConfig ConfigFor(FakeRtspRecorder recorder) => new()
    {
        Nvr = new NvrConfig { Ip = "127.0.0.1", Port = recorder.Port, Username = recorder.Username, Password = recorder.Password }
    };

    /// <summary>
    /// Video frames at 25 per second: one packet per frame, with the end-of-frame marker. Frame i
    /// leaves at i × 40 ms from the start, not 40 ms after the previous one: a delay of 40 ms lasts
    /// longer than that (timer resolution, and much more with the PC under load), and added up
    /// frame after frame it would make the fake send at 15-20 frames per second.
    /// </summary>
    private static async Task SendVideoAsync(FakeRtspRecorder.Connection connection, CancellationToken token)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; !token.IsCancellationRequested; i++)
        {
            await connection.SendPacketAsync(0, FakeRtspRecorder.Rtp(96, marker: true, i, (uint)(i * 3600), new byte[200]));
            var untilNext = TimeSpan.FromMilliseconds(40 * (i + 1)) - clock.Elapsed;
            if (untilNext > TimeSpan.Zero) await Task.Delay(untilNext, token);
        }
    }

    private static string MotionDocument(bool state) =>
        "<tt:MetadataStream xmlns:tt=\"http://www.onvif.org/ver10/schema\"><tt:Event><wsnt:NotificationMessage>" +
        "<wsnt:Topic>tns1:VideoSource/MotionAlarm</wsnt:Topic><wsnt:Message><tt:Message><tt:Data>" +
        $"<tt:SimpleItem Name=\"State\" Value=\"{(state ? "true" : "false")}\"/>" +
        "</tt:Data></tt:Message></wsnt:Message></wsnt:NotificationMessage></tt:Event></tt:MetadataStream>";

    private static void AssertNoCredentialsInRequests(FakeRtspRecorder recorder)
    {
        Assert.All(recorder.Requests, r =>
        {
            Assert.Equal(BasicAuth, r.Header("Authorization"));           // credentials travel in the header
            Assert.DoesNotContain("segreto", r.Url, StringComparison.Ordinal);   // never in the request address
            Assert.DoesNotContain("@", r.Url, StringComparison.Ordinal);
        });
    }

    // ---------------------------------------------------------------- check of the incoming streams

    [Fact]
    public void The_stream_check_measures_and_closes_the_session()
    {
        using var recorder = new FakeRtspRecorder { OnPlay = SendVideoAsync, PacketsAfterTeardown = 3 };

        var result = StreamContinuityProbe.Run(recorder.Url(), seconds: 1.2, CancellationToken.None);

        Assert.True(result.Measured, result.Error);
        Assert.InRange(result.Frames, 15, 40);
        Assert.InRange(result.FramesPerSecond, 18, 30);
        Assert.Equal(["DESCRIBE", "SETUP", "PLAY", "TEARDOWN"], recorder.Methods);
        Assert.Equal(FakeRtspRecorder.SessionId, recorder.Requests[^1].Header("Session"));
        Assert.EndsWith("/trackID=0", recorder.Requests[1].Url, StringComparison.Ordinal);   // the declared video track
        AssertNoCredentialsInRequests(recorder);
    }

    [Fact]
    public void An_address_the_device_does_not_know_opens_no_session()
    {
        using var recorder = new FakeRtspRecorder { DescribeStatus = 404 };

        var result = StreamContinuityProbe.Run(recorder.Url(), seconds: 1, CancellationToken.None);

        Assert.False(result.Measured);
        Assert.Contains("404", result.Error, StringComparison.Ordinal);
        Assert.Equal(["DESCRIBE"], recorder.Methods);     // no SETUP: nothing to close
    }

    [Fact]
    public void With_the_wrong_password_the_check_stops_at_the_first_response()
    {
        using var recorder = new FakeRtspRecorder();

        var result = StreamContinuityProbe.Run(recorder.Url(password: "sbagliata"), seconds: 1, CancellationToken.None);

        Assert.False(result.Measured);
        Assert.Contains("401", result.Error, StringComparison.Ordinal);
        Assert.Equal(["DESCRIBE"], recorder.Methods);
    }

    [Fact]
    public void A_device_that_drops_halfway_still_gives_an_outcome()
    {
        // Half a second of video, then the connection drops: what arrived until then counts
        using var recorder = new FakeRtspRecorder
        {
            OnPlay = async (connection, token) =>
            {
                for (int i = 0; i < 12; i++)
                {
                    await connection.SendPacketAsync(0, FakeRtspRecorder.Rtp(96, marker: true, i, (uint)(i * 3600), new byte[100]));
                    await Task.Delay(40, token);
                }
                connection.Drop();
            }
        };

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = StreamContinuityProbe.Run(recorder.Url(), seconds: 10, CancellationToken.None);

        Assert.True(result.Measured, result.Error);
        Assert.Equal(12, result.Frames);
        Assert.True(watch.Elapsed.TotalSeconds < 5, $"it took {watch.Elapsed.TotalSeconds:F1} s");   // it does not wait the 10 seconds
    }

    // ---------------------------------------------------------------- motion events

    [Fact]
    public async Task A_motion_event_reaches_the_program_and_the_session_is_closed()
    {
        using var recorder = new FakeRtspRecorder
        {
            OnPlay = async (connection, token) =>
            {
                await Task.Delay(100, token);
                var document = Encoding.UTF8.GetBytes(MotionDocument(true));
                await connection.SendPacketAsync(1, new byte[20]);                                         // control: to be ignored
                await connection.SendPacketAsync(0, FakeRtspRecorder.Rtp(106, marker: true, 1, 0, document));
            }
        };
        var events = new List<(int Channel, bool Motion)>();
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using (var source = new MetadataMotionSource(ConfigFor(recorder)))
        {
            source.MotionStateChanged += (_, e) =>
            {
                lock (events) events.Add((e.Channel, e.IsMotionDetected));
                if (e.IsMotionDetected) first.TrySetResult();
            };
            source.Start([3]);

            Assert.Same(first.Task, await Task.WhenAny(first.Task, Task.Delay(5000)));
            source.Stop();
        }
        await recorder.WaitForAsync("TEARDOWN");

        Assert.Contains((3, true), events);          // the event belongs to the session's channel
        Assert.Equal((3, false), events[^1]);        // on close the motion does not stay on
        Assert.Equal(["DESCRIBE", "SETUP", "PLAY", "TEARDOWN"], recorder.Methods.Where(m => m != "GET_PARAMETER"));
        Assert.EndsWith("/ch03.264?ctype=app106", recorder.Requests[1].Url, StringComparison.Ordinal);   // only the event track
        Assert.Equal(FakeRtspRecorder.SessionId, recorder.Requests[^1].Header("Session"));
        AssertNoCredentialsInRequests(recorder);
    }

    [Fact]
    public async Task Stopping_and_restarting_leaves_no_sessions_open()
    {
        using var recorder = new FakeRtspRecorder();
        using var source = new MetadataMotionSource(ConfigFor(recorder));

        for (int round = 0; round < 3; round++)
        {
            source.Start([1, 2]);
            Assert.Equal((round + 1) * 2, await recorder.WaitForAsync("PLAY", (round + 1) * 2));   // two sessions opened in this round
            source.Stop();
        }

        Assert.Equal(6, await recorder.WaitForAsync("TEARDOWN", 6));      // as many closes as opens
        Assert.Equal(6, recorder.Methods.Count(m => m == "PLAY"));
    }

    // ---------------------------------------------------------------- video connection check

    [Fact]
    public void The_video_check_reads_what_the_device_declares_without_opening_sessions()
    {
        using var recorder = new FakeRtspRecorder();

        var check = VideoConnectionCheck.Describe(recorder.Url(), CancellationToken.None);

        Assert.Equal(VideoCheckOutcome.Ok, check.Outcome);
        Assert.Equal("H264", check.Codec);
        Assert.True(check.HasMotionEvents);
        Assert.False(check.HasAudio);
        Assert.Equal(["DESCRIBE"], recorder.Methods);        // a single request: nothing to close
        AssertNoCredentialsInRequests(recorder);
    }

    [Fact]
    public void The_video_check_tells_apart_the_reasons_for_the_refusal()
    {
        using var unknown = new FakeRtspRecorder { DescribeStatus = 404 };
        using var recorder = new FakeRtspRecorder { WithMetadataTrack = false };

        Assert.Equal(VideoCheckOutcome.WrongAddress, VideoConnectionCheck.Describe(unknown.Url(), CancellationToken.None).Outcome);
        Assert.Equal(VideoCheckOutcome.WrongCredentials, VideoConnectionCheck.Describe(recorder.Url(password: "sbagliata"), CancellationToken.None).Outcome);
        Assert.False(VideoConnectionCheck.Describe(recorder.Url(), CancellationToken.None).HasMotionEvents);
    }
}

/// <summary>
/// Nobody listening: on Windows an attempt toward a closed port of this PC lasts a couple of
/// seconds, so these cases sit in a class of their own and run in parallel with the others.
/// </summary>
public class RtspUnreachableTests
{
    private static string ClosedPortUrl()
    {
        using var recorder = new FakeRtspRecorder();
        return $"rtsp://utente:segreto@127.0.0.1:{recorder.Port}/ch01.264";   // at the end of the block the port is closed
    }

    [Fact]
    public void If_nobody_listens_on_that_port_the_check_says_so_without_hanging()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = StreamContinuityProbe.Run(ClosedPortUrl(), seconds: 1, CancellationToken.None);

        Assert.False(result.Measured);
        Assert.True(watch.Elapsed.TotalSeconds < 8, $"it took {watch.Elapsed.TotalSeconds:F1} s");
    }
}

/// <summary>As above, for the video connection check.</summary>
public class RtspUnreachableVideoCheckTests
{
    [Fact]
    public void The_video_check_says_the_port_does_not_answer()
    {
        int port;
        using (var recorder = new FakeRtspRecorder()) port = recorder.Port;

        var check = VideoConnectionCheck.Describe($"rtsp://utente:segreto@127.0.0.1:{port}/ch01.264", CancellationToken.None);

        Assert.Equal(VideoCheckOutcome.Unreachable, check.Outcome);
    }
}
