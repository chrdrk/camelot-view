using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>Switching between views: leaving the live view the streams close, coming back they all restart.</summary>
public sealed class NavigationTests(ITestOutputHelper output)
{
    private const int VkF1 = 0x70;
    private const int VkF2 = 0x71;
    private const int VkF3 = 0x72;
    private const int VkF4 = 0x73;
    private const int VkF5 = 0x74;

    [UiFact]
    public void Live_Recordings_Device_Settings_and_back_with_the_buttons()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        GoTo(app, "NavRecordings", "TodayButton");
        // The other views do not need the streams: all the sessions (video and motion) closed with the TEARDOWN
        Wait.For(() => recorder.Rtsp.OpenSessions == 0, TimeSpan.FromSeconds(10), () => $"sessions still open: {recorder.Rtsp.OpenSessions}");
        Assert.Equal(0, recorder.Rtsp.SessionsWithoutTeardown);
        Assert.False(app.IsShown("LayoutGridButton"));

        GoTo(app, "NavDevice", "GlobalStatusText");
        Wait.For(() => app.Text("GlobalStatusText").StartsWith("Aggiornato", StringComparison.Ordinal), TimeSpan.FromSeconds(20),
            () => $"Device page: «{app.Text("GlobalStatusText")}»");

        GoTo(app, "NavSettings", "SaveButton");

        GoTo(app, "NavLayouts", "NewLayoutButton");

        GoTo(app, "NavLive", "LayoutGridButton");
        app.WaitForStreams(4);
        Assert.Equal(8, recorder.Rtsp.VideoPlays.Count);
        Assert.Equal(["Finta 1", "Finta 2", "Finta 3", "Finta 4"], app.TileNames());

        app.CloseAndVerify();
    }

    [UiFact]
    public void The_F1_F5_keys_change_view_even_with_the_window_in_the_background()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        PressAndExpect(app, VkF2, "NavRecordings");
        PressAndExpect(app, VkF4, "NavDevice");
        PressAndExpect(app, VkF3, "NavSettings");
        PressAndExpect(app, VkF5, "NavLayouts");
        PressAndExpect(app, VkF1, "NavLive");
        app.WaitForStreams(4);

        app.CloseAndVerify();
    }

    private static void GoTo(AppSession app, string navId, string controlOfTheView)
    {
        app.Find(navId).Select();
        Wait.For(() => app.IsShown(controlOfTheView), TimeSpan.FromSeconds(10), () => $"after {navId} the control «{controlOfTheView}» is not on screen");
        Assert.True(app.Find(navId).IsSelected());
        app.Note($"view {navId}");
    }

    private static void PressAndExpect(AppSession app, int key, string navId)
    {
        app.PressKey(key);
        Wait.For(() => app.Find(navId).IsSelected(), TimeSpan.FromSeconds(5), () => $"the key 0x{key:X2} did not lead to {navId}");
        app.Note($"key 0x{key:X2}: {navId}");
    }
}
