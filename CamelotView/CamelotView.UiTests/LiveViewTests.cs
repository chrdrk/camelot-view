using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>The live view: layout change, reconnection, layout lock, motion.</summary>
public sealed partial class LiveViewTests(ITestOutputHelper output)
{
    [GeneratedRegex(@"Disposizione (\w+): (\d+) riquadri, (\d+) tenuti")]
    private static partial Regex LayoutLine();

    [GeneratedRegex(@"\[CameraService\] StartStream CH(\d+) \(")]
    private static partial Regex StreamStartLine();

    private sealed record LayoutChange(string Layout, int Tiles, int Kept, int Opened, int TornDown);

    /// <summary>
    /// Chooses a layout from the bar and reads from the log what happened: tiles, tiles
    /// kept with the stream open, streams opened (log and fake recorder must agree).
    /// </summary>
    private static LayoutChange SwitchLayout(AppSession app, FakeRecorder recorder, string radioId, int expectedTiles)
    {
        int fromLine = app.Log.LineCount;
        int plays = recorder.Rtsp.VideoPlays.Count;
        int teardowns = recorder.Rtsp.Count("TEARDOWN ricevuti");

        app.Find(radioId).Select();
        var line = Wait.ForValue(() => app.Log.MatchingSince(fromLine, LayoutLine()).LastOrDefault(), TimeSpan.FromSeconds(10));
        Assert.True(line != null, $"After {radioId}: no «Disposizione …» line in the log");
        var m = LayoutLine().Match(line);
        app.WaitForStreams(expectedTiles);
        // The closed streams receive the TEARDOWN in the background: the fake recorder is given a moment
        Thread.Sleep(1500);

        var opened = app.Log.MatchingSince(fromLine, StreamStartLine()).Count;
        Assert.Equal(opened, recorder.Rtsp.VideoPlays.Count - plays);
        var change = new LayoutChange(m.Groups[1].Value, Int(m.Groups[2].Value), Int(m.Groups[3].Value), opened,
            recorder.Rtsp.Count("TEARDOWN ricevuti") - teardowns);
        app.Note($"{radioId}: {change}");
        Assert.True(app.Find(radioId).IsSelected(), $"{radioId} is not selected");
        return change;
    }

    private static int Int(string s) => int.Parse(s, CultureInfo.InvariantCulture);

    [UiFact]
    public void Changing_layout_the_streams_of_the_cameras_that_remain_are_not_reopened()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        Assert.True(app.Find("LayoutGridButton").IsSelected());
        Assert.False(app.IsShown("FocusCameraSelector"));

        Assert.Equal(new LayoutChange("Wide", 4, 4, 0, 0), SwitchLayout(app, recorder, "LayoutWideButton", 4));
        Assert.False(app.IsShown("FocusCameraCombo"));

        Assert.Equal(new LayoutChange("Focus", 4, 4, 0, 0), SwitchLayout(app, recorder, "LayoutFocusButton", 4));
        var focusCombo = app.Find("FocusCameraCombo");
        Assert.True(focusCombo.IsShown());
        Assert.Equal("CH1: Finta 1", focusCombo.SelectedText());

        // Main camera changed from the combo box: same layout, no stream reopened
        int fromLine = app.Log.LineCount;
        focusCombo.ChooseComboItem("CH3: Finta 3");
        Wait.For(() => app.Log.MatchingSince(fromLine, LayoutLine()).Count > 0, TimeSpan.FromSeconds(10), () => "no new layout in the log");
        Assert.Empty(app.Log.MatchingSince(fromLine, StreamStartLine()));
        Wait.For(() => TestConfig.Read(app.ConfigPath)["layout"]?["focusCamera"]?.GetValue<int>() == 3, TimeSpan.FromSeconds(5),
            () => "the main camera was not saved in the configuration");

        // Single: only the main camera stays on screen; the other three streams stay open, set aside
        // for a minute, so no TEARDOWN
        Assert.Equal(new LayoutChange("Fullscreen", 1, 1, 0, 0), SwitchLayout(app, recorder, "LayoutFullscreenButton", 1));
        Assert.Equal(["Finta 3"], app.TileNames());
        Assert.Equal("CH3: Finta 3", app.Find("FocusCameraCombo").SelectedText());

        // And back to the grid: the three tiles set aside come back with the stream already open
        Assert.Equal(new LayoutChange("Grid", 4, 4, 0, 0), SwitchLayout(app, recorder, "LayoutGridButton", 4));
        Assert.Equal(["Finta 1", "Finta 2", "Finta 3", "Finta 4"], app.TileNames());
        Assert.False(app.IsShown("FocusCameraSelector"));

        app.CloseAndVerify();
    }

    [UiFact]
    public void Reconnect_all_closes_and_reopens_every_stream_inside_its_tiles()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        int fromLine = app.Log.LineCount;
        int teardowns = recorder.Rtsp.Count("TEARDOWN ricevuti");
        app.Find("ReconnectAllButton").Invoke();
        Wait.For(() => recorder.Rtsp.VideoPlays.Count == 8, TimeSpan.FromSeconds(15), () => $"streams reopened: {recorder.Rtsp.VideoPlays.Count - 4} out of 4");
        app.WaitForStreams(4);
        var line = app.Log.MatchingSince(fromLine, LayoutLine()).LastOrDefault() ?? "";
        Assert.Contains("4 riquadri, 0 tenuti", line, StringComparison.Ordinal);
        Wait.For(() => recorder.Rtsp.Count("TEARDOWN ricevuti") - teardowns >= 4, TimeSpan.FromSeconds(5),
            () => "the streams closed by the reconnection did not receive the TEARDOWN");
        Assert.Equal([1, 2, 3, 4], recorder.Rtsp.VideoPlays.Skip(4).Select(p => p.Channel).Order());
        // Every stream in its tile: no LibVLC window alone on the desktop
        Thread.Sleep(1000);
        app.Note($"windows after the reconnection: {app.DescribeWindows()}");
        Assert.Empty(app.StrayVideoWindows());
        app.CloseAndVerify();
    }

    [UiFact]
    public void The_layout_lock_changes_the_button_and_is_saved_without_touching_the_streams()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        // Lock: in the test configuration the layout is locked, the button offers to unlock it
        var lockButton = app.Find("LockLayoutButton");
        Assert.False(lockButton.IsOn());
        Assert.Contains("Sblocca", lockButton.Name(), StringComparison.Ordinal);

        lockButton.Toggle();
        Wait.For(() => app.Find("LockLayoutButton").Name().Contains("Blocca", StringComparison.Ordinal) && !app.Find("LockLayoutButton").Name().Contains("Sblocca", StringComparison.Ordinal),
            TimeSpan.FromSeconds(5), () => $"lock button: «{app.Find("LockLayoutButton").Name()}»");
        Wait.For(() => LayoutLocked(app) == false, TimeSpan.FromSeconds(5), () => "the unlock was not saved");

        app.Find("LockLayoutButton").Toggle();
        Wait.For(() => app.Find("LockLayoutButton").Name().Contains("Sblocca", StringComparison.Ordinal), TimeSpan.FromSeconds(5), () => "the button did not go back to «Sblocca»");
        Wait.For(() => LayoutLocked(app) == true, TimeSpan.FromSeconds(5), () => "the lock was not saved");

        // The lock does not touch the streams
        Assert.Equal(4, recorder.Rtsp.VideoPlays.Count);
        Assert.Equal((4, 4), app.StreamCount());
        app.CloseAndVerify();
    }

    private static bool? LayoutLocked(AppSession app) =>
        TestConfig.Read(app.ConfigPath)["layout"]?["locked"]?.GetValue<bool>();

    [UiFact]
    public void A_motion_appears_in_the_status_bar_and_ends_after_the_cooldown()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        Wait.For(() => app.Log.Matching(new Regex("sessione metadata attiva")).Count >= 4, TimeSpan.FromSeconds(15),
            () => "the motion sessions did not start on all the channels");

        recorder.Rtsp.SetMotion(2, true);
        Wait.For(() => app.Text("MotionStatusText").StartsWith("⚠ Movimento: Finta 2", StringComparison.Ordinal), TimeSpan.FromSeconds(6),
            () => $"motion status bar: «{app.Text("MotionStatusText")}»");
        app.Note($"motion: {app.Text("MotionStatusText")}");

        // The devices never say "end": the program decides it after 4 s without events
        Thread.Sleep(2500);
        recorder.Rtsp.SetMotion(2, false);
        var stopped = DateTime.UtcNow;
        Wait.For(() => app.Text("MotionStatusText").StartsWith("Ultimo movimento: Finta 2", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            () => $"motion status bar: «{app.Text("MotionStatusText")}»");
        var after = DateTime.UtcNow - stopped;
        app.Note($"end of motion after {after.TotalSeconds:F1} s: {app.Text("MotionStatusText")}");
        Assert.InRange(after.TotalSeconds, 2.0, 8.0);
        Assert.Single(app.Log.Matching(new Regex(@"CH2: motion=ON")));
        Assert.Single(app.Log.Matching(new Regex(@"CH2: motion=OFF")));

        app.CloseAndVerify();
    }

    /// <summary>
    /// The named layouts after the move to the "Layouts" page: they are
    /// saved from there, in the live view they are recalled from "More ▾" and a manual change clears the
    /// selection, they are deleted from the page with the confirmation.
    /// </summary>
    [UiFact]
    public void Named_layouts_are_saved_applied_and_deleted()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder, layout: "wide"));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        Assert.Null(app.TryFind("LayoutMoreButton"));       // no layout outside the bar

        // Save from the page: the empty name is refused and the window stays open
        LayoutsPage.Open(app);
        app.Find("SavePhotoButton").Invoke();
        app.Find("InputBox").SetValue("");
        app.Find("OkButton").Invoke();
        Wait.For(() => app.IsShown("ErrorText"), TimeSpan.FromSeconds(5), () => "no error for the empty name");
        Assert.Equal("Inserisci un nome.", app.Text("ErrorText"));

        app.Find("InputBox").SetValue("Prova UI");
        app.Find("OkButton").Invoke();
        Wait.For(() => app.TryFind("InputBox") == null, TimeSpan.FromSeconds(5), () => "the name window did not close");
        LayoutsPage.WaitForMessage(app, "Disposizione «Prova UI» salvata");
        var saved = Assert.Single(Presets(app));
        Assert.Equal(("Prova UI", "wide"), (saved?["name"]?.GetValue<string>(), saved?["layoutType"]?.GetValue<string>()));
        Assert.True(app.Find("LayoutItem:preset:Prova UI").IsSelected());

        // In the live view it is selected, outside the bar: "More" shows it
        LayoutsPage.BackToLive(app, 4);
        Wait.For(() => app.Find("LayoutMoreButton").Name() == "Altre: Prova UI ▾", TimeSpan.FromSeconds(5),
            () => $"«More» button: «{app.Find("LayoutMoreButton").Name()}»");
        Assert.False(app.Find("LayoutWideButton").IsSelected());

        // A manual change clears the selection; recalled from "More" it restores its layout
        app.Find("LayoutGridButton").Select();
        Wait.For(() => app.Find("LayoutMoreButton").Name() == "Altre ▾", TimeSpan.FromSeconds(5), () => "the named layout stays selected");
        LayoutsPage.ChooseOther(app, "preset:Prova UI");
        Wait.For(() => app.Text("StatusText") == "Disposizione «Prova UI» applicata", TimeSpan.FromSeconds(5), () => $"status: «{app.Text("StatusText")}»");
        Wait.For(() => app.Find("LayoutMoreButton").Name() == "Altre: Prova UI ▾", TimeSpan.FromSeconds(5), () => "the named layout is not selected");
        Assert.Equal("wide", TestConfig.Read(app.ConfigPath)["layout"]?["current"]?.GetValue<string>());
        app.WaitForStreams(4);

        // Delete from the page: with "No" it stays, with "Yes" it disappears from the file too
        LayoutsPage.Open(app);
        app.Find("LayoutItem:preset:Prova UI").Select();
        Assert.False(app.Find("LayoutItem:grid").IsSelected());
        app.Find("DeleteLayoutButton").Invoke();
        var question = app.AnswerMessageBox("7");
        Assert.Contains("Prova UI", question, StringComparison.Ordinal);
        Assert.Single(Presets(app));

        app.Find("DeleteLayoutButton").Invoke();
        app.AnswerMessageBox("6");
        Wait.For(() => Presets(app).Count == 0, TimeSpan.FromSeconds(5), () => "the layout is still in the configuration");
        LayoutsPage.WaitForMessage(app, "Disposizione «Prova UI» eliminata");
        Assert.Null(app.TryFind("LayoutItem:preset:Prova UI"));

        // Back in the live view there is nothing outside the bar any more
        LayoutsPage.BackToLive(app, 4);
        Assert.Null(app.TryFind("LayoutMoreButton"));
        app.CloseAndVerify();
    }

    private static List<JsonNode?> Presets(AppSession app) =>
        [.. TestConfig.Read(app.ConfigPath)["layoutPresets"]?.AsArray() ?? []];
}
