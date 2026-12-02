using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using CamelotView.UiTests.Fakes;

namespace CamelotView.UiTests;

/// <summary>
/// La vista Registrazioni vista dalle prove: ricerca, elenco degli intervalli, righe della
/// giornata e controlli della riproduzione, tutti per identificativo (x:Name) e con i comandi di
/// UI Automation. Le due barre disegnate a mano (giornata e posizione) sono cursori con il valore
/// in secondi: impostarlo fa ciò che fa il clic. La posizione per misurare il ritmo si legge dal
/// testo accanto alla barra, che ha la risoluzione del secondo come la barra.
/// </summary>
public sealed partial class RecordingsPage(AppSession app, FakeRecorder recorder)
{
    public const string SearchDone = "Ricerca completata";
    public const string NoResults = "Nessun risultato";
    public const string Unavailable = "Registrazioni non disponibili";

    /// <summary>Apre la vista e aspetta che il dal vivo abbia chiuso le sue sessioni.</summary>
    public void Open()
    {
        app.Find("NavRecordings").Select();
        Wait.For(() => app.IsShown("SearchButton"), TimeSpan.FromSeconds(10), () => "la vista Registrazioni non è comparsa");
        Wait.For(() => recorder.Rtsp.OpenSessions == 0, TimeSpan.FromSeconds(10), () => $"sessioni del dal vivo ancora aperte: {recorder.Rtsp.OpenSessions}");
        app.Note("vista Registrazioni");
    }

    /// <summary>Preme «Cerca» e aspetta l'esito; restituisce il testo di stato della ricerca.</summary>
    public string Search()
    {
        var before = recorder.Model.Recordings.Queries.Count;
        app.Find("SearchButton").Invoke();
        Wait.For(() => app.Find("SearchButton").IsEnabled() && IsFinished(app.Text("SearchStatusText")), TimeSpan.FromSeconds(20),
            () => $"la ricerca non è finita: «{app.Text("SearchStatusText")}»");
        var status = app.Text("SearchStatusText");
        app.Note($"ricerca: «{status}» · «{app.Text("SummaryText")}» · richieste al registratore {recorder.Model.Recordings.Queries.Count - before}");
        return status;
    }

    private static bool IsFinished(string status) =>
        status is SearchDone or NoResults or Unavailable || status.StartsWith("Errore", StringComparison.Ordinal);

    // ------------------------------------------------------------------ elenco e giornata

    /// <summary>Le righe dell'elenco degli intervalli: telecamera, inizio, fine, durata, tipo.</summary>
    public List<string[]> SegmentRows()
    {
        var grid = (GridPattern)app.Find("SegmentsGrid").GetCurrentPattern(GridPattern.Pattern);
        int rows = grid.Current.RowCount, columns = grid.Current.ColumnCount;
        return Enumerable.Range(0, rows)
            .Select(r => Enumerable.Range(0, columns).Select(c => grid.GetItem(r, c).Value()).ToArray())
            .ToList();
    }

    /// <summary>Seleziona una riga dell'elenco e aspetta che «Riproduci» si attivi.</summary>
    public void SelectSegment(int row)
    {
        var rows = app.Find("SegmentsGrid").FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.DataItem));
        Assert.True(rows.Count > row, $"l'elenco ha {rows.Count} righe, chiesta la {row}");
        rows[row].Select();
        Wait.For(() => app.Find("PlayButton").IsEnabled(), TimeSpan.FromSeconds(5), () => "«Riproduci» non si è attivato dopo la selezione");
    }

    /// <summary>Le caselle delle righe della giornata, una per telecamera cercata, in ordine.</summary>
    public List<AutomationElement> TimelineChecks() => app.Find("TimelineList").FindAllOfType(ControlType.CheckBox);

    /// <summary>Le barre della giornata, una per telecamera cercata, in ordine (cursori con il valore in secondi dalla mezzanotte).</summary>
    public List<AutomationElement> TimelineBars() => app.Find("TimelineList").FindAllOfType(ControlType.Slider);

    /// <summary>
    /// Sceglie un'ora sulla barra della giornata di una riga, come il clic in quel punto, e aspetta
    /// che il registratore stia mandando il video di <paramref name="expectedPlaybacks"/> riproduzioni nuove.
    /// </summary>
    public void ChooseTime(int row, TimeSpan time, int expectedPlaybacks = 1)
    {
        int before = recorder.Rtsp.Playbacks.Count;
        var bars = TimelineBars();
        Assert.True(bars.Count > row, $"le righe della giornata sono {bars.Count}, chiesta la {row}");
        Range(bars[row]).SetValue(time.TotalSeconds);
        WaitForPlaybacks(before, expectedPlaybacks);
        app.Note($"dalla barra della giornata {row} alle {time}: «{app.Text("PlaybackTitleText")}»");
    }

    private static RangeValuePattern Range(AutomationElement e) => (RangeValuePattern)e.GetCurrentPattern(RangeValuePattern.Pattern);

    /// <summary>Il valore della barra della giornata di una riga: l'ultima ora scelta, in secondi.</summary>
    public double ChosenTime(int row) => Range(TimelineBars()[row]).Current.Value;

    /// <summary>La barra della posizione: valore e fondo in secondi dall'inizio dell'intervallo.</summary>
    public (double Value, double Maximum) PositionBar()
    {
        var range = Range(app.Find("PositionBar")).Current;
        return (range.Value, range.Maximum);
    }

    /// <summary>Salta a un punto con la barra della posizione, come il clic; aspetta che la barra accetti comandi.</summary>
    public void SeekTo(double seconds)
    {
        var bar = app.Find("PositionBar");
        Wait.For(() => bar.IsEnabled(), TimeSpan.FromSeconds(10), () => "la barra della posizione resta disattivata");
        Range(bar).SetValue(seconds);
        app.Note($"salto a {seconds:F0} s");
    }

    /// <summary>Le caselle delle telecamere nel pannello di ricerca, in ordine.</summary>
    public List<AutomationElement> ChannelChecks() => app.Find("ChannelList").FindAllOfType(ControlType.CheckBox);

    /// <summary>Cerca solo le telecamere date (posizioni nell'elenco, da 0).</summary>
    public void ChooseChannels(params int[] positions)
    {
        var checks = ChannelChecks();
        for (int i = 0; i < checks.Count; i++) checks[i].SetChecked(positions.Contains(i));
    }

    // ------------------------------------------------------------------ esportazioni

    /// <summary>
    /// Preme «Esporta CSV» e aspetta l'esito; restituisce il file scritto nella cartella della prova
    /// (con <c>--output-dir</c> il programma non chiede dove salvare).
    /// </summary>
    public string ExportCsv()
    {
        app.Find("ExportButton").Invoke();
        Wait.For(() => app.Text("SearchStatusText").StartsWith("Esportato: ", StringComparison.Ordinal), TimeSpan.FromSeconds(10),
            () => $"l'esportazione dell'elenco non è finita: «{app.Text("SearchStatusText")}»");
        var name = app.Text("SearchStatusText")["Esportato: ".Length..];
        app.Note($"elenco esportato: {name}");
        return Path.Combine(app.OutputFolder, name);
    }

    /// <summary>Seleziona una riga e preme «Esporta clip»; aspetta che l'esportazione sia partita.</summary>
    public void StartClipExport(int row)
    {
        SelectSegment(row);
        app.Find("ExportClipButton").Invoke();
        Wait.For(() => app.IsShown("ClipCancelButton") || IsClipFinished(app.Text("ClipExportStatusText")), TimeSpan.FromSeconds(15),
            () => $"l'esportazione non è partita: «{app.Text("ClipExportStatusText")}» · «{app.Text("SearchStatusText")}»");
        app.Note($"esportazione: «{app.Text("ClipExportStatusText")}»");
    }

    /// <summary>Aspetta la fine dell'esportazione della clip e ne restituisce l'esito a video.</summary>
    public string WaitForClipExport(int seconds = 30)
    {
        Wait.For(() => IsClipFinished(app.Text("ClipExportStatusText")), TimeSpan.FromSeconds(seconds),
            () => $"l'esportazione non è finita: «{app.Text("ClipExportStatusText")}»");
        var status = app.Text("ClipExportStatusText");
        app.Note($"esportazione finita: «{status}»");
        return status;
    }

    private static bool IsClipFinished(string status) =>
        !status.StartsWith("Esportazione ", StringComparison.Ordinal) && !status.StartsWith("Connessione", StringComparison.Ordinal)
        && !status.StartsWith("Annullamento", StringComparison.Ordinal) && status.Length > 0
        || status.StartsWith("Esportazione annullata", StringComparison.Ordinal) || status.StartsWith("Esportazione fallita", StringComparison.Ordinal);

    // ------------------------------------------------------------------ riproduzione

    /// <summary>Seleziona una riga e preme «Riproduci»; aspetta che il registratore abbia la sessione in riproduzione.</summary>
    public void PlaySegment(int row, int expectedPlaybacks = 1)
    {
        int before = recorder.Rtsp.Playbacks.Count;
        SelectSegment(row);
        app.Find("PlayButton").Invoke();
        WaitForPlaybacks(before, expectedPlaybacks);
        app.Note($"riproduzione: «{app.Text("PlaybackTitleText")}»");
    }

    /// <summary>Aspetta il pannello di riproduzione e il video di <paramref name="expected"/> riproduzioni nate dopo le prime <paramref name="before"/>.</summary>
    public void WaitForPlaybacks(int before, int expected)
    {
        Wait.For(() => app.IsShown("PlaybackTitleText"), TimeSpan.FromSeconds(10), () => "il pannello di riproduzione non è comparso");
        Wait.For(() => recorder.Rtsp.Playbacks.Skip(before).Count(p => p.FramesSent > 0) >= expected, TimeSpan.FromSeconds(15),
            () => $"il registratore non sta mandando video: {string.Join(" | ", recorder.Rtsp.Playbacks.Skip(before))}");
    }

    public string Status => app.Text("PlaybackStatusText");

    public void WaitForStatus(string expected, int seconds = 15) =>
        Wait.For(() => Status == expected, TimeSpan.FromSeconds(seconds), () => $"stato della riproduzione «{Status}», atteso «{expected}»");

    [GeneratedRegex(@"^(\d+):(\d\d):(\d\d) / ")]
    private static partial Regex PositionPattern();

    /// <summary>La posizione in secondi letta dal testo accanto alla barra («hh:mm:ss / hh:mm:ss · ora»).</summary>
    public int Position()
    {
        var text = app.Text("PositionText");
        var m = PositionPattern().Match(text);
        Assert.True(m.Success, $"posizione illeggibile: «{text}»");
        return Int(m.Groups[1].Value) * 3600 + Int(m.Groups[2].Value) * 60 + Int(m.Groups[3].Value);
    }

    private static int Int(string s) => int.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>
    /// Secondi di registrazione per secondo d'orologio, misurati per la durata data. La posizione
    /// a video ha la risoluzione del secondo e si aggiorna ogni mezzo secondo: si aspetta che
    /// cambi, si misura da lì e fino al suo cambio successivo alla fine.
    /// </summary>
    public double MeasureRate(TimeSpan span)
    {
        int start = WaitForPositionChange();
        var clock = Stopwatch.StartNew();
        Thread.Sleep(span);
        int end = WaitForPositionChange();
        double rate = (end - start) / clock.Elapsed.TotalSeconds;
        app.Note($"posizione da {start} s a {end} s in {clock.Elapsed.TotalSeconds:F1} s: x{rate:F2}");
        return rate;
    }

    private int WaitForPositionChange()
    {
        int first = Position();
        int now = first;
        Wait.For(() => (now = Position()) != first, TimeSpan.FromSeconds(5), () => $"la posizione resta ferma a {first} s («{Status}»)");
        return now;
    }

    /// <summary>
    /// Sceglie una velocità (1, 2, 4, 8) e aspetta che sia in corso: lo stato a video è quello
    /// dato o, se manca, quello della riproduzione fluida a quella velocità.
    /// </summary>
    public void SetSpeed(int rate, string? expectedStatus = null)
    {
        app.Find($"Speed{rate}").Select();
        WaitForStatus(expectedStatus ?? (rate == 1 ? "In riproduzione" : $"Riproduzione x{rate}"));
        Wait.For(() => app.Find("Speed1").IsEnabled(), TimeSpan.FromSeconds(10), () => "i pulsanti della velocità restano disattivati");
        app.Note($"velocità x{rate}");
    }

    /// <summary>Preme «Ferma» e aspetta che il pannello sparisca e il registratore non abbia più riproduzioni.</summary>
    public void Stop()
    {
        app.Find("StopPlaybackButton").Invoke();
        Wait.For(() => !app.IsShown("PlaybackTitleText"), TimeSpan.FromSeconds(10), () => "il pannello di riproduzione è ancora a video");
        WaitForNoPlayback();
    }

    /// <summary>
    /// Aspetta che ogni riproduzione sia chiusa e, per quelle veloci, che il client abbia chiuso
    /// anche il collegamento dopo il TEARDOWN (lo stato finale dice se ha letto fino in fondo).
    /// </summary>
    public void WaitForNoPlayback() =>
        Wait.For(() => recorder.Rtsp.ActivePlaybacks == 0 && recorder.Rtsp.Playbacks.All(IsFinal), TimeSpan.FromSeconds(10),
            () => $"riproduzioni ancora aperte sul registratore: {string.Join(" | ", recorder.Rtsp.Playbacks)}");

    /// <summary>Come <see cref="WaitForNoPlayback"/>, lasciando aperte le ultime <paramref name="stillPlaying"/> (quelle in corso).</summary>
    public void WaitForNoPlaybackExcept(int stillPlaying) =>
        Wait.For(() => recorder.Rtsp.ActivePlaybacks == stillPlaying && recorder.Rtsp.Playbacks.SkipLast(stillPlaying).All(IsFinal), TimeSpan.FromSeconds(10),
            () => $"riproduzioni precedenti ancora aperte sul registratore: {string.Join(" | ", recorder.Rtsp.Playbacks)}");

    private static bool IsFinal(FakePlayback p) => p.End != FakePlaybackEnd.Open && !(p.Fast && p.End == FakePlaybackEnd.Teardown);
}
