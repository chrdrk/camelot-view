using System.Text.Json.Nodes;

namespace CamelotView.UiTests;

/// <summary>
/// I gesti sulla pagina «Disposizioni» e sulla barra delle disposizioni del dal vivo, per nome dei
/// controlli: apertura e ritorno, galleria «Altre», ordine dei riquadri a video, personalizzate
/// lette dal file di configurazione.
/// </summary>
public static class LayoutsPage
{
    /// <summary>Apre la pagina dalla barra laterale e aspetta che sia a video.</summary>
    public static void Open(AppSession app)
    {
        app.Find("NavLayouts").Select();
        Wait.For(() => app.IsShown("NewLayoutButton"), TimeSpan.FromSeconds(10), () => "la pagina «Disposizioni» non è a video");
        app.Note("pagina Disposizioni");
    }

    /// <summary>Torna al dal vivo dalla barra laterale e aspetta i flussi.</summary>
    public static void BackToLive(AppSession app, int streams)
    {
        app.Find("NavLive").Select();
        Wait.For(() => app.IsShown("ReconnectAllButton"), TimeSpan.FromSeconds(10), () => "il dal vivo non è a video");
        app.WaitForStreams(streams);
    }

    /// <summary>Aspetta la scritta d'esito della pagina.</summary>
    public static void WaitForMessage(AppSession app, string text) =>
        Wait.For(() => app.Text("LayoutsMessageText") == text, TimeSpan.FromSeconds(5),
            () => $"esito della pagina: «{app.Text("LayoutsMessageText")}», atteso «{text}»");

    /// <summary>Sceglie dalla galleria «Altre ▾» la disposizione con quella chiave.</summary>
    public static void ChooseOther(AppSession app, string key)
    {
        app.Find("LayoutMoreButton").Invoke();
        app.Find("LayoutOther:" + key).Invoke();
        Wait.For(() => app.TryFind("LayoutOther:" + key) == null, TimeSpan.FromSeconds(5), () => "la galleria «Altre» non si è chiusa");
    }

    /// <summary>
    /// I nomi delle telecamere a video in ordine di lettura: per righe dall'alto, in ogni riga da
    /// sinistra. Le barre dei riquadri di una riga stanno alla stessa altezza.
    /// </summary>
    public static List<string> TilesInReadingOrder(AppSession app) =>
        app.FindAll("CameraNameText").Where(e => e.IsShown())
            .Select(e => (e.Current.Name, Rect: e.Current.BoundingRectangle))
            .OrderBy(t => Math.Round(t.Rect.Top / 20)).ThenBy(t => t.Rect.Left)
            .Select(t => t.Name).ToList();

    /// <summary>Quelli fra i controlli indicati che sono a video, da sinistra a destra.</summary>
    public static List<string> ShownLeftToRight(AppSession app, params string[] ids) =>
        ids.Select(id => (Id: id, Element: app.TryFind(id))).Where(x => x.Element.IsShown())
            .OrderBy(x => x.Element!.Current.BoundingRectangle.Left).Select(x => x.Id).ToList();

    /// <summary>La personalizzata con quel nome nel file di configurazione.</summary>
    public static JsonObject Custom(AppSession app, string name) =>
        TestConfig.Read(app.ConfigPath)["customLayouts"]?.AsArray()
            .OfType<JsonObject>().FirstOrDefault(l => l["name"]?.GetValue<string>() == name)
        ?? throw new InvalidOperationException($"Nel file di configurazione non c'è la personalizzata «{name}»");

    /// <summary>Le telecamere dei posti di una personalizzata scritta nel file (null = posto vuoto).</summary>
    public static List<int?> Channels(JsonObject layout) =>
        [.. layout["channels"]!.AsArray().Select(c => c?.GetValue<int>())];

    /// <summary>Le chiavi della barra scritte nel file, o null se non c'è il campo.</summary>
    public static List<string>? Bar(AppSession app) =>
        TestConfig.Read(app.ConfigPath)["layoutBar"]?.AsArray().Select(k => k!.GetValue<string>()).ToList();

    /// <summary>La disposizione a video scritta nel file.</summary>
    public static string? Current(AppSession app) => TestConfig.Read(app.ConfigPath)["layout"]?["current"]?.GetValue<string>();
}
