using System.Globalization;
using System.Text.RegularExpressions;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>Full screen and scheduled exit.</summary>
public sealed class WindowTests(ITestOutputHelper output)
{
    private const int VkEscape = 0x1B;
    private const int VkF11 = 0x7A;

    [UiFact]
    public void Full_screen_opens_from_the_button_and_from_F11_and_closes_with_Esc_and_F11_without_reopening_the_streams()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        app.Find("FullscreenWindowButton").Invoke();
        ExpectFullscreen(app, true);
        app.PressKey(VkEscape);
        ExpectFullscreen(app, false);

        app.PressKey(VkF11);
        ExpectFullscreen(app, true);
        app.PressKey(VkF11);
        ExpectFullscreen(app, false);

        app.WaitForStreams(4);
        Assert.Equal(4, recorder.Rtsp.VideoPlays.Count);
        Assert.Equal(2, app.Log.Matching(new Regex("Modalità tutto schermo attivata")).Count);
        Assert.Equal(2, app.Log.Matching(new Regex("Modalità tutto schermo disattivata")).Count);
        app.CloseAndVerify();
    }

    /// <summary>In full screen bars and commands disappear; only the tiles remain.</summary>
    private static void ExpectFullscreen(AppSession app, bool on)
    {
        Wait.For(() => app.IsShown("LayoutGridButton") != on && app.IsShown("ConnectionInfo") != on && app.IsShown("NavLive") != on,
            TimeSpan.FromSeconds(5), () => on ? "the bars stay on screen" : "the bars did not come back");
        Assert.Equal(4, app.TileNames().Count);
        app.Note(on ? "full screen" : "normal window");
    }

    [UiFact]
    public void The_scheduled_exit_warns_and_then_closes_the_program_with_all_the_TEARDOWNs()
    {
        using var recorder = new FakeRecorder();
        var config = TestConfig.For(recorder);
        // The next full minute, at least 40 s away: the program checks every 30 s, and at the first
        // check the time must still be in the future for the warning to appear
        var now = DateTime.Now;
        var target = now.Date.AddHours(now.Hour).AddMinutes(now.Minute + 1);
        if (target - now < TimeSpan.FromSeconds(40)) target = target.AddMinutes(1);
        var time = target.ToString("HH:mm", CultureInfo.InvariantCulture);
        config["scheduledExit"] = new System.Text.Json.Nodes.JsonObject { ["enabled"] = true, ["time"] = time, ["shutdownPc"] = false };
        Assert.False(config["scheduledExit"]?["shutdownPc"]?.GetValue<bool>());

        using var app = AppSession.Start(output, recorder, config);
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        app.Note($"scheduled exit at {time}");

        app.VerifyExitedByItself(target - DateTime.Now + TimeSpan.FromSeconds(45));
        Assert.Single(app.Log.Matching(new Regex($"Avviso: chiusura programmata alle {time}")));
        Assert.Single(app.Log.Matching(new Regex(@"Ora programmata .* raggiunta: chiusura pulita dell'applicazione \(spegni PC: False\)")));
        Assert.Empty(app.Log.Matching(new Regex("Spegnimento PC")));
        Assert.Equal(8, recorder.Rtsp.Count("TEARDOWN ricevuti"));
    }
}
