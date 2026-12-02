using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>
/// Le disposizioni scelte dall'utente: la pagina «Disposizioni» (personalizzata creata dalle
/// caselle dei posti, messa nella barra), «Altre ▾» con le disposizioni fuori dalla barra, un file
/// di configurazione di prima che parte con la barra di sempre. Scambi dei riquadri e ritorno dalla
/// vista singola si fanno solo con il mouse (trascinamento, menu del tasto destro, doppio clic):
/// li provano i test del modello.
/// </summary>
public sealed partial class LayoutsTests(ITestOutputHelper output)
{
    [GeneratedRegex(@"Disposizione (\w+): (\d+) riquadri, (\d+) tenuti")]
    private static partial Regex LayoutLine();

    private static readonly string[] Automatics = ["LayoutGridButton", "LayoutWideButton", "LayoutFocusButton", "LayoutFullscreenButton"];

    /// <summary>Aspetta la riga del registro della disposizione portata a video da quella riga in poi.</summary>
    private static string WaitForLayoutLine(AppSession app, int fromLine) =>
        Wait.ForValue(() => app.Log.MatchingSince(fromLine, LayoutLine()).LastOrDefault(), TimeSpan.FromSeconds(10))
        ?? throw new InvalidOperationException("nessuna riga «Disposizione …» nel registro");

    [UiFact]
    public void Una_personalizzata_creata_dalle_caselle_va_nella_barra_e_mostra_i_riquadri_nell_ordine_dei_posti()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        // Nuova: forma 2×2, telecamere al contrario scelte dalle caselle dei posti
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
        LayoutsPage.WaitForMessage(app, "Disposizione «Prova 2x2» salvata");
        var custom = LayoutsPage.Custom(app, "Prova 2x2");
        Assert.Equal("2x2", custom["shape"]?.GetValue<string>());
        Assert.Equal<int?>([4, 3, 2, 1], LayoutsPage.Channels(custom));
        var key = "custom:" + custom["id"]!.GetValue<string>();
        Assert.Null(LayoutsPage.Bar(app));

        // Nella barra, in fondo
        app.Find("LayoutInBar:" + key).Toggle();
        Wait.For(() => LayoutsPage.Bar(app) is { } bar && bar.Contains(key), TimeSpan.FromSeconds(5), () => "la personalizzata non è nella barra del file");
        Assert.Equal(["grid", "wide", "focus", "fullscreen", key], LayoutsPage.Bar(app));
        Assert.True(app.Find("LayoutInBar:" + key).IsOn());

        // Nel dal vivo ha il suo pulsante; sceglierla tiene i quattro flussi aperti e mette i riquadri nei posti
        LayoutsPage.BackToLive(app, 4);
        Assert.Equal([.. Automatics, "LayoutButton:" + key], LayoutsPage.ShownLeftToRight(app, [.. Automatics, "LayoutButton:" + key]));
        Assert.Null(app.TryFind("LayoutMoreButton"));
        int plays = recorder.Rtsp.VideoPlays.Count;
        int fromLine = app.Log.LineCount;
        app.Find("LayoutButton:" + key).Select();
        Assert.Contains("Disposizione Personalizzata: 4 riquadri, 4 tenuti", WaitForLayoutLine(app, fromLine), StringComparison.Ordinal);
        app.WaitForStreams(4);
        Assert.Equal(plays, recorder.Rtsp.VideoPlays.Count);
        Assert.True(app.Find("LayoutButton:" + key).IsSelected());
        Assert.False(app.Find("LayoutGridButton").IsSelected());
        Assert.False(app.IsShown("FocusCameraCombo"));
        Wait.For(() => LayoutsPage.TilesInReadingOrder(app).SequenceEqual(["Finta 4", "Finta 3", "Finta 2", "Finta 1"]), TimeSpan.FromSeconds(5),
            () => $"riquadri: {string.Join(", ", LayoutsPage.TilesInReadingOrder(app))}");
        Wait.For(() => LayoutsPage.Current(app) == key, TimeSpan.FromSeconds(5), () => "la personalizzata non è la disposizione salvata");

        // E ritorno alla griglia, sempre senza riaprire i flussi
        fromLine = app.Log.LineCount;
        app.Find("LayoutGridButton").Select();
        Assert.Contains("Disposizione Grid: 4 riquadri, 4 tenuti", WaitForLayoutLine(app, fromLine), StringComparison.Ordinal);
        Wait.For(() => LayoutsPage.TilesInReadingOrder(app).SequenceEqual(["Finta 1", "Finta 2", "Finta 3", "Finta 4"]), TimeSpan.FromSeconds(5),
            () => $"riquadri: {string.Join(", ", LayoutsPage.TilesInReadingOrder(app))}");
        Assert.Equal(plays, recorder.Rtsp.VideoPlays.Count);

        app.CloseAndVerify();
    }

    [UiFact]
    public void Altre_porta_a_video_una_personalizzata_fuori_dalla_barra()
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

        // Nella barra solo le due scelte, nell'ordine; il resto in «Altre»
        Assert.Equal(["LayoutGridButton", "LayoutFocusButton", "LayoutMoreButton"],
            LayoutsPage.ShownLeftToRight(app, [.. Automatics, "LayoutMoreButton"]));
        Assert.Equal("Altre ▾", app.Find("LayoutMoreButton").Name());

        int fromLine = app.Log.LineCount;
        int teardowns = recorder.Rtsp.Count("TEARDOWN ricevuti");
        LayoutsPage.ChooseOther(app, "custom:k1");
        Assert.Contains("Disposizione Personalizzata: 2 riquadri, 2 tenuti", WaitForLayoutLine(app, fromLine), StringComparison.Ordinal);
        app.WaitForStreams(2);
        Wait.For(() => app.Find("LayoutMoreButton").Name() == "Altre: Fuori barra ▾", TimeSpan.FromSeconds(5),
            () => $"pulsante «Altre»: «{app.Find("LayoutMoreButton").Name()}»");
        Assert.False(app.Find("LayoutGridButton").IsSelected());
        Assert.Equal(["Finta 3", "Finta 1"], LayoutsPage.TilesInReadingOrder(app));
        // I due flussi usciti si chiudono con il TEARDOWN (si mettono da parte solo entrando nella vista singola)
        Wait.For(() => recorder.Rtsp.Count("TEARDOWN ricevuti") - teardowns >= 2, TimeSpan.FromSeconds(10),
            () => "i flussi usciti dalla disposizione non sono stati chiusi");
        Wait.For(() => LayoutsPage.Current(app) == "custom:k1", TimeSpan.FromSeconds(5), () => "la personalizzata non è la disposizione salvata");

        app.CloseAndVerify();
    }

    [UiFact]
    public void Un_file_di_configurazione_di_prima_parte_con_la_barra_di_sempre()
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
        Assert.Equal(["Griglia", "Due file", "Principale + altre", "Singola"], Automatics.Select(id => app.Find(id).Name()));

        // La disposizione con nome di prima si applica da «Altre» come prima dalla casella
        LayoutsPage.ChooseOther(app, "preset:Notte");
        Wait.For(() => app.Text("StatusText") == "Disposizione «Notte» applicata", TimeSpan.FromSeconds(5), () => $"stato: «{app.Text("StatusText")}»");
        app.WaitForStreams(4);
        Assert.True(app.IsShown("FocusCameraCombo"));
        Assert.Equal("CH2: Finta 2", app.Find("FocusCameraCombo").SelectedText());

        app.CloseAndVerify();

        // Il file riscritto non ha la barra (vale quella di sempre) e la disposizione con nome è intatta
        var after = TestConfig.Read(app.ConfigPath);
        Assert.Null(after["layoutBar"]);
        Assert.Empty(after["customLayouts"]!.AsArray());
        Assert.True(JsonNode.DeepEquals(preset, after["layoutPresets"]), $"disposizioni con nome cambiate: {after["layoutPresets"]}");
    }
}
