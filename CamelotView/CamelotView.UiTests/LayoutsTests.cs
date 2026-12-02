using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>
/// The layouts chosen by the user: the "Layouts" page (custom layout created from the
/// slot combo boxes, put in the bar), deleting a custom and a built-in layout and restoring the
/// built-in ones, "More ▾" with the layouts outside the bar, a configuration
/// file from before that starts with the usual bar. Tile swaps and going back from the
/// single view are done only with the mouse (drag, right-click menu, double click):
/// the view model tests cover them.
/// </summary>
public sealed partial class LayoutsTests(ITestOutputHelper output)
{
    [GeneratedRegex(@"Layout (\w+): (\d+) tiles, (\d+) kept")]
    private static partial Regex LayoutLine();

    private static readonly string[] Automatics = ["LayoutGridButton", "LayoutWideButton", "LayoutFocusButton", "LayoutFullscreenButton"];

    /// <summary>Waits for the log line of the layout brought on screen, from that line on.</summary>
    private static string WaitForLayoutLine(AppSession app, int fromLine) =>
        Wait.ForValue(() => app.Log.MatchingSince(fromLine, LayoutLine()).LastOrDefault(), TimeSpan.FromSeconds(10))
        ?? throw new InvalidOperationException("no «Layout …» line in the log");

    [UiFact]
    public void A_custom_layout_created_from_the_combo_boxes_goes_in_the_bar_and_shows_the_tiles_in_slot_order()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        // New: shape 2×2, cameras in reverse order chosen from the slot combo boxes
        LayoutsPage.Open(app);
        app.Find("NewLayoutButton").Invoke();
        app.Find("LayoutNameBox").SetValue("Prova 2x2");
        app.Find("Shape:2x2").Select();
        app.Find("SlotCamera1").ChooseComboItem("CH4: Finta 4");
        app.Find("SlotCamera2").ChooseComboItem("CH3: Finta 3");
        app.Find("SlotCamera3").ChooseComboItem("CH2: Finta 2");
        app.Find("SlotCamera4").ChooseComboItem("CH1: Finta 1");
        Assert.Equal(["CH4: Finta 4", "CH3: Finta 3", "CH2: Finta 2", "CH1: Finta 1"],
            Enumerable.Range(1, 4).Select(n => app.Find($"SlotCamera{n}").SelectedText()));

        app.Find("EditorSaveButton").Invoke();
        LayoutsPage.WaitForMessage(app, "Layout “Prova 2x2” saved");
        var custom = LayoutsPage.Custom(app, "Prova 2x2");
        Assert.Equal("2x2", custom["shape"]?.GetValue<string>());
        Assert.Equal<int?>([4, 3, 2, 1], LayoutsPage.Channels(custom));
        var key = "custom:" + custom["id"]!.GetValue<string>();
        Assert.Null(LayoutsPage.Bar(app));

        // In the bar, at the end
        app.Find("LayoutInBar:" + key).Toggle();
        Wait.For(() => LayoutsPage.Bar(app) is { } bar && bar.Contains(key), TimeSpan.FromSeconds(5), () => "the custom layout is not in the file's bar");
        Assert.Equal(["grid", "wide", "focus", "fullscreen", key], LayoutsPage.Bar(app));
        Assert.True(app.Find("LayoutInBar:" + key).IsOn());

        // In the live view it has its own button; choosing it keeps the four streams open and puts the tiles in the slots
        LayoutsPage.BackToLive(app, 4);
        Assert.Equal([.. Automatics, "LayoutButton:" + key], LayoutsPage.ShownLeftToRight(app, [.. Automatics, "LayoutButton:" + key]));
        Assert.Null(app.TryFind("LayoutMoreButton"));
        int plays = recorder.Rtsp.VideoPlays.Count;
        int fromLine = app.Log.LineCount;
        app.Find("LayoutButton:" + key).Select();
        Assert.Contains("Layout Custom: 4 tiles, 4 kept", WaitForLayoutLine(app, fromLine), StringComparison.Ordinal);
        app.WaitForStreams(4);
        Assert.Equal(plays, recorder.Rtsp.VideoPlays.Count);
        Assert.True(app.Find("LayoutButton:" + key).IsSelected());
        Assert.False(app.Find("LayoutGridButton").IsSelected());
        Assert.False(app.IsShown("FocusCameraCombo"));
        Wait.For(() => LayoutsPage.TilesInReadingOrder(app).SequenceEqual(["Finta 4", "Finta 3", "Finta 2", "Finta 1"]), TimeSpan.FromSeconds(5),
            () => $"tiles: {string.Join(", ", LayoutsPage.TilesInReadingOrder(app))}");
        Wait.For(() => LayoutsPage.Current(app) == key, TimeSpan.FromSeconds(5), () => "the custom layout is not the saved layout");

        // And back to the grid, still without reopening the streams
        fromLine = app.Log.LineCount;
        app.Find("LayoutGridButton").Select();
        Assert.Contains("Layout Grid: 4 tiles, 4 kept", WaitForLayoutLine(app, fromLine), StringComparison.Ordinal);
        Wait.For(() => LayoutsPage.TilesInReadingOrder(app).SequenceEqual(["Finta 1", "Finta 2", "Finta 3", "Finta 4"]), TimeSpan.FromSeconds(5),
            () => $"tiles: {string.Join(", ", LayoutsPage.TilesInReadingOrder(app))}");
        Assert.Equal(plays, recorder.Rtsp.VideoPlays.Count);

        app.CloseAndVerify();
    }

    [UiFact]
    public void More_brings_on_screen_a_custom_layout_outside_the_bar()
    {
        using var recorder = new FakeRecorder();
        var config = TestConfig.For(recorder);
        config["customLayouts"] = new JsonArray(new JsonObject
        {
            ["id"] = "k1",
            ["name"] = "Fuori barra",
            ["shape"] = "1+5",
            ["channels"] = new JsonArray(3, 1),
        });
        config["layoutBar"] = new JsonArray("grid", "focus");
        using var app = AppSession.Start(output, recorder, config);
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        // In the bar only the two chosen ones, in order; the rest under "More"
        Assert.Equal(["LayoutGridButton", "LayoutFocusButton", "LayoutMoreButton"],
            LayoutsPage.ShownLeftToRight(app, [.. Automatics, "LayoutMoreButton"]));
        Assert.Equal("More ▾", app.Find("LayoutMoreButton").Name());

        int fromLine = app.Log.LineCount;
        int teardowns = recorder.Rtsp.Count("TEARDOWN received");
        LayoutsPage.ChooseOther(app, "custom:k1");
        Assert.Contains("Layout Custom: 2 tiles, 2 kept", WaitForLayoutLine(app, fromLine), StringComparison.Ordinal);
        app.WaitForStreams(2);
        Wait.For(() => app.Find("LayoutMoreButton").Name() == "More: Fuori barra ▾", TimeSpan.FromSeconds(5),
            () => $"«More» button: «{app.Find("LayoutMoreButton").Name()}»");
        Assert.False(app.Find("LayoutGridButton").IsSelected());
        Assert.Equal(["Finta 3", "Finta 1"], LayoutsPage.TilesInReadingOrder(app));
        // The two streams that left are closed with the TEARDOWN (they are set aside only when entering the single view)
        Wait.For(() => recorder.Rtsp.Count("TEARDOWN received") - teardowns >= 2, TimeSpan.FromSeconds(10),
            () => "the streams that left the layout were not closed");
        Wait.For(() => LayoutsPage.Current(app) == "custom:k1", TimeSpan.FromSeconds(5), () => "the custom layout is not the saved layout");

        app.CloseAndVerify();
    }

    [UiFact]
    public void Any_layout_is_deleted_from_the_page_and_the_built_in_ones_come_back_with_restore()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        // A custom layout, saved and then deleted with "Delete" after the confirmation
        LayoutsPage.Open(app);
        Assert.False(app.Find("RestoreLayoutsButton").IsEnabled());
        app.Find("NewLayoutButton").Invoke();
        app.Find("LayoutNameBox").SetValue("Da eliminare");
        app.Find("Shape:2x2").Select();
        app.Find("EditorSaveButton").Invoke();
        LayoutsPage.WaitForMessage(app, "Layout “Da eliminare” saved");
        var key = "custom:" + LayoutsPage.Custom(app, "Da eliminare")["id"]!.GetValue<string>();
        Assert.True(app.Find("LayoutItem:" + key).IsSelected());

        app.Find("DeleteLayoutButton").Invoke();
        Assert.Contains("Da eliminare", app.AnswerMessageBox("6"), StringComparison.Ordinal);
        LayoutsPage.WaitForMessage(app, "Layout “Da eliminare” deleted");
        Assert.Empty(TestConfig.Read(app.ConfigPath)["customLayouts"]!.AsArray());
        Assert.Null(app.TryFind("LayoutItem:" + key));

        // A built-in one: the question says how to bring it back, and "Restore" becomes available
        app.Find("LayoutItem:wide").Select();
        app.Find("DeleteLayoutButton").Invoke();
        Assert.Contains("Restore built-in layouts", app.AnswerMessageBox("6"), StringComparison.Ordinal);
        LayoutsPage.WaitForMessage(app, "Layout “Two rows” deleted");
        Assert.Equal(["wide"], LayoutsPage.Removed(app));
        Assert.Null(app.TryFind("LayoutItem:wide"));
        Assert.True(app.Find("RestoreLayoutsButton").IsEnabled());

        // The live view bar has lost it, and it is not under "More" either
        LayoutsPage.BackToLive(app, 4);
        Assert.Equal(["LayoutGridButton", "LayoutFocusButton", "LayoutFullscreenButton"], LayoutsPage.ShownLeftToRight(app, Automatics));
        Assert.Null(app.TryFind("LayoutMoreButton"));
        Assert.True(app.Find("LayoutGridButton").IsSelected());

        // Restored, it is back in the list, in the file and in the bar (never chosen: the built-in ones are in it)
        LayoutsPage.Open(app);
        app.Find("RestoreLayoutsButton").Invoke();
        LayoutsPage.WaitForMessage(app, "1 built-in layout restored");
        Assert.Null(LayoutsPage.Removed(app));
        Assert.NotNull(app.TryFind("LayoutItem:wide"));
        Assert.False(app.Find("RestoreLayoutsButton").IsEnabled());

        LayoutsPage.BackToLive(app, 4);
        Assert.Equal(Automatics, LayoutsPage.ShownLeftToRight(app, Automatics));

        app.CloseAndVerify();
    }

    [UiFact]
    public void A_configuration_file_from_before_starts_with_the_usual_bar()
    {
        using var recorder = new FakeRecorder();
        var config = TestConfig.For(recorder, layout: "wide");
        config["layoutPresets"] = new JsonArray(new JsonObject
        {
            ["name"] = "Notte",
            ["layoutType"] = "focus",
            ["focusCamera"] = 2,
            ["positions"] = new JsonObject { ["1"] = 0, ["2"] = 1, ["3"] = 2, ["4"] = 3 },
            ["hiddenChannels"] = new JsonArray(),
        });
        Assert.Null(config["layoutBar"]);
        Assert.Null(config["customLayouts"]);
        var preset = config["layoutPresets"]!.DeepClone();
        using var app = AppSession.Start(output, recorder, config);
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        Assert.Equal([.. Automatics, "LayoutMoreButton"], LayoutsPage.ShownLeftToRight(app, [.. Automatics, "LayoutMoreButton"]));
        Assert.True(app.Find("LayoutWideButton").IsSelected());
        Assert.Equal(["Grid", "Two rows", "Main + others", "Single"], Automatics.Select(id => app.Find(id).Name()));

        // The named layout from before is applied from "More" as it was before from the combo box
        LayoutsPage.ChooseOther(app, "preset:Notte");
        Wait.For(() => app.Text("StatusText") == "Layout “Notte” applied", TimeSpan.FromSeconds(5), () => $"status: «{app.Text("StatusText")}»");
        app.WaitForStreams(4);
        Assert.True(app.IsShown("FocusCameraCombo"));
        Assert.Equal("CH2: Finta 2", app.Find("FocusCameraCombo").SelectedText());

        app.CloseAndVerify();

        // The rewritten file has no bar (the usual one applies) and the named layout is intact
        var after = TestConfig.Read(app.ConfigPath);
        Assert.Null(after["layoutBar"]);
        Assert.Empty(after["customLayouts"]!.AsArray());
        Assert.True(JsonNode.DeepEquals(preset, after["layoutPresets"]), $"named layouts changed: {after["layoutPresets"]}");
    }
}
