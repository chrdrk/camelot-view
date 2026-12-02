using System.Text.RegularExpressions;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>Start-up with four cameras on the fake recorder, and exit.</summary>
public sealed class StartupTests(ITestOutputHelper output)
{
    [UiFact]
    public void At_startup_the_streams_start_the_video_arrives_and_on_exit_every_session_gets_the_TEARDOWN()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();

        app.WaitForStreams(4);
        Assert.Equal(["Finta 1", "Finta 2", "Finta 3", "Finta 4"], app.TileNames());
        Assert.Contains("NVR 127.0.0.1", app.Text("ConnectionInfo"), StringComparison.Ordinal);

        // With the RTSP answers but no video the counter stays n/n for about 12 s and then drops:
        // still 4/4 after 13 s means that the video arrives and is decoded
        Thread.Sleep(TimeSpan.FromSeconds(13));
        Assert.Equal((4, 4), app.StreamCount());
        Assert.DoesNotContain(app.FindAll("DisconnectedMessage"), e => e.IsShown());

        // One main video stream per camera, plus one metadata (motion) session each
        Assert.Equal([1, 2, 3, 4], recorder.Rtsp.VideoPlays.Select(p => p.Channel).Order());
        Assert.All(recorder.Rtsp.VideoPlays, p => Assert.False(p.Sub));
        Assert.Equal(8, recorder.Rtsp.OpenSessions);

        app.CloseAndVerify();
        Assert.Equal(8, recorder.Rtsp.Count("TEARDOWN ricevuti"));
    }

    /// <summary>
    /// At the first start the stream resolutions are not yet in the configuration: the program
    /// measures them by itself, about twenty seconds after start-up, with a player that shows nothing.
    /// That player must not open a window of its own on the desktop.
    /// </summary>
    [UiFact]
    public void The_resolution_measurement_at_first_start_succeeds_and_opens_no_windows_on_the_desktop()
    {
        using var recorder = new FakeRecorder();
        var config = TestConfig.For(recorder);
        foreach (var camera in config["cameras"]!.AsArray()) camera!.AsObject().Remove("detectedStreams");
        using var app = AppSession.Start(output, recorder, config);
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        var measured = new Regex(@"\[StreamEnumeration\] CH\d+ risoluzioni: main 640x360, sub 320x180");
        var stray = new HashSet<string>();
        Wait.For(() =>
        {
            stray.UnionWith(app.StrayVideoWindows());
            return app.Log.Matching(measured).Count == 4;
        }, TimeSpan.FromSeconds(90), () => $"measured {app.Log.Matching(measured).Count} cameras out of 4");

        Assert.Empty(stray);
        Assert.Equal((4, 4), app.StreamCount());
        app.CloseAndVerify();
    }
}
