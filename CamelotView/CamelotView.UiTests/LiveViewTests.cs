using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>La vista dal vivo: cambio di disposizione, riconnessione, blocco della disposizione, movimento.</summary>
public sealed partial class LiveViewTests(ITestOutputHelper output)
{
    [GeneratedRegex(@"Disposizione (\w+): (\d+) riquadri, (\d+) tenuti")]
    private static partial Regex LayoutLine();

    [GeneratedRegex(@"\[CameraService\] StartStream CH(\d+) \(")]
    private static partial Regex StreamStartLine();

    private sealed record LayoutChange(string Layout, int Tiles, int Kept, int Opened, int TornDown);

    /// <summary>
    /// Sceglie una disposizione dalla barra e legge dal registro cosa è successo: riquadri, riquadri
    /// tenuti con il flusso aperto, flussi aperti (registro e finto registratore devono concordare).
    /// </summary>
    private static LayoutChange SwitchLayout(AppSession app, FakeRecorder recorder, string radioId, int expectedTiles)
    {
        int fromLine = app.Log.LineCount;
        int plays = recorder.Rtsp.VideoPlays.Count;
        int teardowns = recorder.Rtsp.Count("TEARDOWN ricevuti");

        app.Find(radioId).Select();
        var line = Wait.ForValue(() => app.Log.MatchingSince(fromLine, LayoutLine()).LastOrDefault(), TimeSpan.FromSeconds(10));
        Assert.True(line != null, $"Dopo {radioId}: nessuna riga «Disposizione …» nel registro");
        var m = LayoutLine().Match(line);
        app.WaitForStreams(expectedTiles);
        // I flussi chiusi ricevono il TEARDOWN in background: si lascia un attimo al finto registratore
        Thread.Sleep(1500);

        var opened = app.Log.MatchingSince(fromLine, StreamStartLine()).Count;
        Assert.Equal(opened, recorder.Rtsp.VideoPlays.Count - plays);
        var change = new LayoutChange(m.Groups[1].Value, Int(m.Groups[2].Value), Int(m.Groups[3].Value), opened,
            recorder.Rtsp.Count("TEARDOWN ricevuti") - teardowns);
        app.Note($"{radioId}: {change}");
        Assert.True(app.Find(radioId).IsSelected(), $"{radioId} non risulta selezionato");
        return change;
    }

    private static int Int(string s) => int.Parse(s, CultureInfo.InvariantCulture);

    [UiFact]
    public void Cambiando_disposizione_i_flussi_delle_telecamere_che_restano_non_vengono_riaperti()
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

        // Telecamera principale cambiata dalla casella: stessa disposizione, nessun flusso riaperto
        int fromLine = app.Log.LineCount;
        focusCombo.ChooseComboItem("CH3: Finta 3");
        Wait.For(() => app.Log.MatchingSince(fromLine, LayoutLine()).Count > 0, TimeSpan.FromSeconds(10), () => "nessuna nuova disposizione nel registro");
        Assert.Empty(app.Log.MatchingSince(fromLine, StreamStartLine()));
        Wait.For(() => TestConfig.Read(app.ConfigPath)["layout"]?["focusCamera"]?.GetValue<int>() == 3, TimeSpan.FromSeconds(5),
            () => "la telecamera principale non è stata salvata nella configurazione");

        // Singola: a video resta solo la principale; gli altri tre flussi restano aperti da parte
        // per un minuto, quindi nessun TEARDOWN
        Assert.Equal(new LayoutChange("Fullscreen", 1, 1, 0, 0), SwitchLayout(app, recorder, "LayoutFullscreenButton", 1));
        Assert.Equal(["Finta 3"], app.TileNames());
        Assert.Equal("CH3: Finta 3", app.Find("FocusCameraCombo").SelectedText());

        // E ritorno alla griglia: i tre riquadri messi da parte tornano con il flusso già aperto
        Assert.Equal(new LayoutChange("Grid", 4, 4, 0, 0), SwitchLayout(app, recorder, "LayoutGridButton", 4));
        Assert.Equal(["Finta 1", "Finta 2", "Finta 3", "Finta 4"], app.TileNames());
        Assert.False(app.IsShown("FocusCameraSelector"));

        app.CloseAndVerify();
    }

    [UiFact]
    public void Riconnetti_tutto_chiude_e_riapre_ogni_flusso_dentro_i_suoi_riquadri()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        int fromLine = app.Log.LineCount;
        int teardowns = recorder.Rtsp.Count("TEARDOWN ricevuti");
        app.Find("ReconnectAllButton").Invoke();
        Wait.For(() => recorder.Rtsp.VideoPlays.Count == 8, TimeSpan.FromSeconds(15), () => $"flussi riaperti: {recorder.Rtsp.VideoPlays.Count - 4} su 4");
        app.WaitForStreams(4);
        var line = app.Log.MatchingSince(fromLine, LayoutLine()).LastOrDefault() ?? "";
        Assert.Contains("4 riquadri, 0 tenuti", line, StringComparison.Ordinal);
        Wait.For(() => recorder.Rtsp.Count("TEARDOWN ricevuti") - teardowns >= 4, TimeSpan.FromSeconds(5),
            () => "i flussi chiusi dalla riconnessione non hanno ricevuto il TEARDOWN");
        Assert.Equal([1, 2, 3, 4], recorder.Rtsp.VideoPlays.Skip(4).Select(p => p.Channel).Order());
        // Ogni flusso nel suo riquadro: nessuna finestra di LibVLC da sola sul desktop
        Thread.Sleep(1000);
        app.Note($"finestre dopo la riconnessione: {app.DescribeWindows()}");
        Assert.Empty(app.StrayVideoWindows());
        app.CloseAndVerify();
    }

    [UiFact]
    public void Il_blocco_della_disposizione_cambia_il_pulsante_e_si_salva_senza_toccare_i_flussi()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        // Blocco: nella configurazione di prova la disposizione è bloccata, il pulsante offre di sbloccarla
        var lockButton = app.Find("LockLayoutButton");
        Assert.False(lockButton.IsOn());
        Assert.Contains("Sblocca", lockButton.Name(), StringComparison.Ordinal);

        lockButton.Toggle();
        Wait.For(() => app.Find("LockLayoutButton").Name().Contains("Blocca", StringComparison.Ordinal) && !app.Find("LockLayoutButton").Name().Contains("Sblocca", StringComparison.Ordinal),
            TimeSpan.FromSeconds(5), () => $"pulsante di blocco: «{app.Find("LockLayoutButton").Name()}»");
        Wait.For(() => LayoutLocked(app) == false, TimeSpan.FromSeconds(5), () => "lo sblocco non è stato salvato");

        app.Find("LockLayoutButton").Toggle();
        Wait.For(() => app.Find("LockLayoutButton").Name().Contains("Sblocca", StringComparison.Ordinal), TimeSpan.FromSeconds(5), () => "il pulsante non è tornato a «Sblocca»");
        Wait.For(() => LayoutLocked(app) == true, TimeSpan.FromSeconds(5), () => "il blocco non è stato salvato");

        // Il blocco non tocca i flussi
        Assert.Equal(4, recorder.Rtsp.VideoPlays.Count);
        Assert.Equal((4, 4), app.StreamCount());
        app.CloseAndVerify();
    }

    private static bool? LayoutLocked(AppSession app) =>
        TestConfig.Read(app.ConfigPath)["layout"]?["locked"]?.GetValue<bool>();

    [UiFact]
    public void Un_movimento_compare_nella_barra_di_stato_e_finisce_dopo_il_tempo_di_attesa()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        Wait.For(() => app.Log.Matching(new Regex("sessione metadata attiva")).Count >= 4, TimeSpan.FromSeconds(15),
            () => "le sessioni del movimento non sono partite su tutti i canali");

        recorder.Rtsp.SetMotion(2, true);
        Wait.For(() => app.Text("MotionStatusText").StartsWith("⚠ Movimento: Finta 2", StringComparison.Ordinal), TimeSpan.FromSeconds(6),
            () => $"barra di stato del movimento: «{app.Text("MotionStatusText")}»");
        app.Note($"movimento: {app.Text("MotionStatusText")}");

        // I dispositivi non dicono mai «fine»: il programma la decide dopo 4 s senza eventi
        Thread.Sleep(2500);
        recorder.Rtsp.SetMotion(2, false);
        var stopped = DateTime.UtcNow;
        Wait.For(() => app.Text("MotionStatusText").StartsWith("Ultimo movimento: Finta 2", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            () => $"barra di stato del movimento: «{app.Text("MotionStatusText")}»");
        var after = DateTime.UtcNow - stopped;
        app.Note($"fine del movimento dopo {after.TotalSeconds:F1} s: {app.Text("MotionStatusText")}");
        Assert.InRange(after.TotalSeconds, 2.0, 8.0);
        Assert.Single(app.Log.Matching(new Regex(@"CH2: motion=ON")));
        Assert.Single(app.Log.Matching(new Regex(@"CH2: motion=OFF")));

        app.CloseAndVerify();
    }

    /// <summary>
    /// Le disposizioni con nome (fotografie) dopo il passaggio alla pagina «Disposizioni»: si salvano
    /// da lì, nel dal vivo si richiamano da «Altre ▾» e un cambio a mano toglie la selezione, si
    /// eliminano dalla pagina con la conferma.
    /// </summary>
    [UiFact]
    public void Le_disposizioni_con_nome_si_salvano_si_applicano_e_si_eliminano()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder, layout: "wide"));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        Assert.Null(app.TryFind("LayoutMoreButton"));       // nessuna disposizione fuori dalla barra

        // Salva dalla pagina: il nome vuoto viene rifiutato e la finestra resta aperta
        LayoutsPage.Open(app);
        app.Find("SavePhotoButton").Invoke();
        app.Find("InputBox").SetValue("");
        app.Find("OkButton").Invoke();
        Wait.For(() => app.IsShown("ErrorText"), TimeSpan.FromSeconds(5), () => "nessun errore per il nome vuoto");
        Assert.Equal("Inserisci un nome.", app.Text("ErrorText"));

        app.Find("InputBox").SetValue("Prova UI");
        app.Find("OkButton").Invoke();
        Wait.For(() => app.TryFind("InputBox") == null, TimeSpan.FromSeconds(5), () => "la finestra del nome non si è chiusa");
        LayoutsPage.WaitForMessage(app, "Disposizione «Prova UI» salvata");
        var saved = Assert.Single(Presets(app));
        Assert.Equal(("Prova UI", "wide"), (saved?["name"]?.GetValue<string>(), saved?["layoutType"]?.GetValue<string>()));
        Assert.True(app.Find("LayoutItem:preset:Prova UI").IsSelected());

        // Nel dal vivo è selezionata, fuori dalla barra: la mostra «Altre»
        LayoutsPage.BackToLive(app, 4);
        Wait.For(() => app.Find("LayoutMoreButton").Name() == "Altre: Prova UI ▾", TimeSpan.FromSeconds(5),
            () => $"pulsante «Altre»: «{app.Find("LayoutMoreButton").Name()}»");
        Assert.False(app.Find("LayoutWideButton").IsSelected());

        // Un cambio a mano toglie la selezione; richiamata da «Altre» rimette la sua disposizione
        app.Find("LayoutGridButton").Select();
        Wait.For(() => app.Find("LayoutMoreButton").Name() == "Altre ▾", TimeSpan.FromSeconds(5), () => "la disposizione con nome resta selezionata");
        LayoutsPage.ChooseOther(app, "preset:Prova UI");
        Wait.For(() => app.Text("StatusText") == "Disposizione «Prova UI» applicata", TimeSpan.FromSeconds(5), () => $"stato: «{app.Text("StatusText")}»");
        Wait.For(() => app.Find("LayoutMoreButton").Name() == "Altre: Prova UI ▾", TimeSpan.FromSeconds(5), () => "la disposizione con nome non risulta selezionata");
        Assert.Equal("wide", TestConfig.Read(app.ConfigPath)["layout"]?["current"]?.GetValue<string>());
        app.WaitForStreams(4);

        // Elimina dalla pagina: con «No» resta, con «Sì» sparisce anche dal file
        LayoutsPage.Open(app);
        app.Find("LayoutItem:preset:Prova UI").Select();
        Assert.False(app.Find("LayoutItem:grid").IsSelected());
        app.Find("DeleteLayoutButton").Invoke();
        var question = app.AnswerMessageBox("7");
        Assert.Contains("Prova UI", question, StringComparison.Ordinal);
        Assert.Single(Presets(app));

        app.Find("DeleteLayoutButton").Invoke();
        app.AnswerMessageBox("6");
        Wait.For(() => Presets(app).Count == 0, TimeSpan.FromSeconds(5), () => "la disposizione è ancora nella configurazione");
        LayoutsPage.WaitForMessage(app, "Disposizione «Prova UI» eliminata");
        Assert.Null(app.TryFind("LayoutItem:preset:Prova UI"));

        // Tornando al dal vivo non c'è più niente fuori dalla barra
        LayoutsPage.BackToLive(app, 4);
        Assert.Null(app.TryFind("LayoutMoreButton"));
        app.CloseAndVerify();
    }

    private static List<JsonNode?> Presets(AppSession app) =>
        [.. TestConfig.Read(app.ConfigPath)["layoutPresets"]?.AsArray() ?? []];
}
