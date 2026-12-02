using System.Text.Json.Nodes;

namespace CamelotView.UiTests;

/// <summary>
/// The gestures on the "Layouts" page and on the layout bar of the live view, by control
/// name: opening and going back, the "More" gallery, order of the tiles on screen, custom layouts
/// read from the configuration file.
/// </summary>
public static class LayoutsPage
{
    /// <summary>Opens the page from the sidebar and waits until it is on screen.</summary>
    public static void Open(AppSession app)
    {
        app.Find("NavLayouts").Select();
        Wait.For(() => app.IsShown("NewLayoutButton"), TimeSpan.FromSeconds(10), () => "the Layouts page is not on screen");
        app.Note("Layouts page");
    }

    /// <summary>Goes back to the live view from the sidebar and waits for the streams.</summary>
    public static void BackToLive(AppSession app, int streams)
    {
        app.Find("NavLive").Select();
        Wait.For(() => app.IsShown("ReconnectAllButton"), TimeSpan.FromSeconds(10), () => "the live view is not on screen");
        app.WaitForStreams(streams);
    }

    /// <summary>Waits for the page's outcome text.</summary>
    public static void WaitForMessage(AppSession app, string text) =>
        Wait.For(() => app.Text("LayoutsMessageText") == text, TimeSpan.FromSeconds(5),
            () => $"page outcome: «{app.Text("LayoutsMessageText")}», expected «{text}»");

    /// <summary>Chooses from the "More ▾" gallery the layout with that key.</summary>
    public static void ChooseOther(AppSession app, string key)
    {
        app.Find("LayoutMoreButton").Invoke();
        app.Find("LayoutOther:" + key).Invoke();
        Wait.For(() => app.TryFind("LayoutOther:" + key) == null, TimeSpan.FromSeconds(5), () => "the «More» gallery did not close");
    }

    /// <summary>
    /// The names of the cameras on screen in reading order: by rows from the top, in each row from
    /// the left. The bars of the tiles of one row sit at the same height.
    /// </summary>
    public static List<string> TilesInReadingOrder(AppSession app) =>
        app.FindAll("CameraNameText").Where(e => e.IsShown())
            .Select(e => (e.Current.Name, Rect: e.Current.BoundingRectangle))
            .OrderBy(t => Math.Round(t.Rect.Top / 20)).ThenBy(t => t.Rect.Left)
            .Select(t => t.Name).ToList();

    /// <summary>Those among the given controls that are on screen, from left to right.</summary>
    public static List<string> ShownLeftToRight(AppSession app, params string[] ids) =>
        ids.Select(id => (Id: id, Element: app.TryFind(id))).Where(x => x.Element.IsShown())
            .OrderBy(x => x.Element!.Current.BoundingRectangle.Left).Select(x => x.Id).ToList();

    /// <summary>The custom layout with that name in the configuration file.</summary>
    public static JsonObject Custom(AppSession app, string name) =>
        TestConfig.Read(app.ConfigPath)["customLayouts"]?.AsArray()
            .OfType<JsonObject>().FirstOrDefault(l => l["name"]?.GetValue<string>() == name)
        ?? throw new InvalidOperationException($"The configuration file has no custom layout «{name}»");

    /// <summary>The cameras of the slots of a custom layout written in the file (null = empty slot).</summary>
    public static List<int?> Channels(JsonObject layout) =>
        [.. layout["channels"]!.AsArray().Select(c => c?.GetValue<int>())];

    /// <summary>The bar keys written in the file, or null if the field is not there.</summary>
    public static List<string>? Bar(AppSession app) =>
        TestConfig.Read(app.ConfigPath)["layoutBar"]?.AsArray().Select(k => k!.GetValue<string>()).ToList();

    /// <summary>The deleted built-in layouts written in the file, or null if the field is not there.</summary>
    public static List<string>? Removed(AppSession app) =>
        TestConfig.Read(app.ConfigPath)["removedLayouts"]?.AsArray().Select(k => k!.GetValue<string>()).ToList();

    /// <summary>The layout on screen written in the file.</summary>
    public static string? Current(AppSession app) => TestConfig.Read(app.ConfigPath)["layout"]?["current"]?.GetValue<string>();
}
