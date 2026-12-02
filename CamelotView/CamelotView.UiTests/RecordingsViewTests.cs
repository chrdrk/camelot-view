using System.Globalization;
using System.IO;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>
/// La vista Registrazioni contro il finto registratore: ricerca (interfaccia web), riproduzione
/// (RTSP, a tempo reale e nel formato veloce), salti e avvii dalle due barre, esportazioni e
/// istantanee. Il pilota avvia il programma con <c>--output-dir</c> nella cartella della prova:
/// i file vanno lì, senza «Salva con nome» e senza appunti.
/// </summary>
public sealed class RecordingsViewTests(ITestOutputHelper output)
{
    private static readonly DateOnly Today = FakeRecordingCatalog.Today;

    private static string Day(DateOnly day) => day.ToString("dd/MM", CultureInfo.InvariantCulture);

    [UiFact]
    public void La_ricerca_mostra_riepilogo_elenco_e_righe_della_giornata_con_un_solo_accesso_per_visita()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        Assert.Equal("Scegli giorno e telecamere, poi premi Cerca", app.Text("SummaryText"));
        Assert.Equal(4, page.ChannelChecks().Count);

        // Oggi, tutte le telecamere: per ognuna un'ora continua e un minuto di movimento
        Assert.Equal(RecordingsPage.SearchDone, page.Search());
        var summary = app.Text("SummaryText");
        Assert.Contains("8 intervalli, 4 h 04 min registrati, 4 con movimento", summary, StringComparison.Ordinal);
        var rows = page.SegmentRows();
        Assert.Equal(8, rows.Count);
        Assert.Equal(["Finta 1", "01:00:00", "02:00:00", "01:00:00"], rows[0][..4]);
        Assert.Equal(["Finta 1", "10:00:00", "10:01:00", "00:01:00"], rows[1][..4]);
        Assert.Equal(["Finta 4", "10:00:00"], rows[7][..2]);
        Assert.NotEqual(rows[0][4], rows[1][4]);                    // tipi diversi: continua e movimento
        Assert.Equal(4, page.TimelineChecks().Count);               // una riga della giornata per telecamera
        Assert.True(app.IsShown("TimelineHintText"));
        Assert.False(app.IsShown("TimelineEmptyText"));
        Assert.True(app.Find("ExportButton").IsEnabled());
        var query = Assert.Single(recorder.Model.Recordings.Queries);
        Assert.Equal(Today, query.Day);
        Assert.Equal([1, 2, 3, 4], query.Channels);

        // Solo la seconda telecamera
        page.ChooseChannels(1);
        Assert.Equal(RecordingsPage.SearchDone, page.Search());
        Assert.Equal(2, page.SegmentRows().Count);
        Assert.Single(page.TimelineChecks());
        Assert.Equal([2], recorder.Model.Recordings.Queries.Last().Channels);

        // Il giorno prima non ha registrazioni: la riga della giornata c'è, vuota, e l'elenco è vuoto
        app.Find("PrevDayButton").Invoke();
        Assert.Equal(RecordingsPage.NoResults, page.Search());
        Assert.StartsWith("Nessuna registrazione il ", app.Text("SummaryText"), StringComparison.Ordinal);
        Assert.Empty(page.SegmentRows());
        Assert.False(app.IsShown("TimelineHintText"));
        Assert.False(app.Find("ExportButton").IsEnabled());
        Assert.Equal(Today.AddDays(-1), recorder.Model.Recordings.Queries.Last().Day);

        // Il giorno dopo oggi non si può scegliere; «Oggi» riporta a oggi
        app.Find("TodayButton").Invoke();
        app.Find("NextDayButton").Invoke();
        Assert.Equal(RecordingsPage.SearchDone, page.Search());
        Assert.Equal(Today, recorder.Model.Recordings.Queries.Last().Day);

        // Tutte le ricerche della visita con un solo accesso; una visita nuova ne fa un altro
        Assert.Equal(1, recorder.Web.Logins);
        app.Find("NavLive").Select();
        app.WaitForStreams(4);
        page.Open();
        page.Search();
        Assert.Equal(2, recorder.Web.Logins);
        app.CloseAndVerify();
    }

    [UiFact]
    public void Con_un_registratore_senza_interfaccia_web_la_ricerca_dice_perche_non_ci_sono_registrazioni()
    {
        using var recorder = new FakeRecorder();
        recorder.Web.Mode = FakeWebMode.NotSupported;
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();

        Assert.Equal(RecordingsPage.Unavailable, page.Search());
        var summary = app.Text("SummaryText");
        Assert.Contains("interfaccia web", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("Nessuna registrazione", summary, StringComparison.Ordinal);
        Assert.Empty(page.SegmentRows());
        Assert.False(app.IsShown("TimelineEmptyText"));
        Assert.Equal(0, recorder.Web.Logins);
        Assert.Empty(recorder.Model.Recordings.Queries);

        app.CloseAndVerify();
    }

    [UiFact]
    public void Un_intervallo_dall_elenco_si_riproduce_va_in_pausa_riprende_e_con_Ferma_chiude_la_sessione()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();

        // L'ora continua di «Finta 1», a tempo reale
        page.PlaySegment(0);
        Assert.Equal($"Finta 1 · {Day(Today)} 01:00:00 → 02:00:00", app.Text("PlaybackTitleText"));
        page.WaitForStatus("In riproduzione");
        var playback = Assert.Single(recorder.Rtsp.Playbacks);
        Assert.Equal((1, false, false), (playback.Channel, playback.Fast, playback.SubStream));
        Assert.Equal((Today.ToDateTime(new TimeOnly(1, 0)), Today.ToDateTime(new TimeOnly(2, 0))), (playback.Request.Start, playback.Request.Stop));
        Assert.InRange(page.MeasureRate(TimeSpan.FromSeconds(3)), 0.6, 1.4);

        // Pausa: la posizione si ferma e il registratore smette di mandare
        app.Find("PlayPauseButton").Invoke();
        page.WaitForStatus("In pausa");
        Wait.For(() => playback.Pauses == 1, TimeSpan.FromSeconds(5), () => $"il registratore non ha ricevuto PAUSE: {playback}");
        int paused = page.Position();
        long frames = playback.FramesSent;
        Thread.Sleep(2500);
        Assert.Equal(paused, page.Position());
        Assert.InRange(playback.FramesSent - frames, 0, 2);

        // Ripresa: dallo stesso punto, sulla stessa sessione
        app.Find("PlayPauseButton").Invoke();
        page.WaitForStatus("In riproduzione");
        Assert.InRange(page.MeasureRate(TimeSpan.FromSeconds(3)), 0.6, 1.4);
        Assert.Single(recorder.Rtsp.Playbacks);
        Assert.Equal(2, playback.PlayRanges.Count);
        app.Note($"secondo PLAY: {playback}");

        page.Stop();
        Assert.Equal(FakePlaybackEnd.Teardown, playback.End);
        Assert.Equal(0, recorder.Rtsp.SessionsWithoutTeardown);
        app.CloseAndVerify();
    }

    [UiFact]
    public void Le_velocita_x2_x4_x8_seguono_il_ritmo_chiesto_con_una_sola_sessione_e_x1_torna_al_tempo_reale()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        page.PlaySegment(0);
        page.WaitForStatus("In riproduzione");
        recorder.Rtsp.ResetPeakPlaybacks();

        // x2: si passa al formato veloce, da dove si era arrivati
        int before = page.Position();
        page.SetSpeed(2);
        AssertRate(page.MeasureRate(TimeSpan.FromSeconds(5)), 2);
        page.SetSpeed(4);
        AssertRate(page.MeasureRate(TimeSpan.FromSeconds(5)), 4);
        page.SetSpeed(8);
        AssertRate(page.MeasureRate(TimeSpan.FromSeconds(5)), 8);
        // Il cambio fra velocità veloci non apre sessioni: il ritmo lo dà chi legge
        var afterFast = recorder.Rtsp.Playbacks;
        Assert.Equal([false, true], afterFast.Select(p => p.Fast));
        Assert.Equal(1, recorder.Rtsp.ActivePlaybacks);

        // x1: di nuovo a tempo reale, dal punto raggiunto
        int reached = page.Position();
        page.SetSpeed(1);
        AssertRate(page.MeasureRate(TimeSpan.FromSeconds(4)), 1);
        page.WaitForNoPlaybackExcept(1);
        var all = recorder.Rtsp.Playbacks;
        Assert.Equal([false, true, false], all.Select(p => p.Fast));
        Assert.Equal(1, recorder.Rtsp.PeakPlaybacks);
        var fast = all[1];
        Assert.Equal(FakePlaybackEnd.TeardownAndDrained, fast.End);
        Assert.True(fast.FramesSent > 0, $"la sessione veloce non ha mandato niente: {fast}");
        Assert.Equal([null], fast.PlayRanges);                      // formato veloce: PLAY senza Range (PROTOCOLLO.md)
        // Le sessioni nuove partono dal punto raggiunto: a x1 a meno di qualche secondo; da x8
        // fra la posizione letta a video e l'ultimo fotogramma ricevuto (la posizione corre
        // otto volte l'orologio fra la lettura e il cambio, e la sessione veloce legge in anticipo)
        var origin = all[0].Request.Start;
        Assert.InRange((fast.Request.Start - origin).TotalSeconds, before - 1, before + 3);
        Assert.InRange((all[2].Request.Start - origin).TotalSeconds, reached - 2, (fast.LastFrameTime!.Value - origin).TotalSeconds + 1);

        page.Stop();
        app.CloseAndVerify();
    }

    private static void AssertRate(double measured, int expected) =>
        Assert.True(measured >= expected * 0.7 && measured <= expected * 1.3, $"velocità misurata x{measured:F2}, attesa x{expected}");

    [UiFact]
    public void Senza_formato_veloce_x4_diventa_una_scansione_a_salti_sulla_stessa_sessione_a_tempo_reale()
    {
        using var recorder = new FakeRecorder();
        recorder.Rtsp.FastFormat = false;
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        page.PlaySegment(0);
        page.WaitForStatus("In riproduzione");
        recorder.Rtsp.ResetPeakPlaybacks();

        // x4: il formato veloce è rifiutato, si riapre il tempo reale dal punto raggiunto e
        // l'app avanza a salti (2 s riprodotti, 6 saltati) con PLAY Range sulla stessa sessione
        page.SetSpeed(4, "Scansione rapida x4");
        Wait.For(() => recorder.Rtsp.Playbacks is [_, { FramesSent: > 0 }], TimeSpan.FromSeconds(10),
            () => $"attese due riproduzioni a tempo reale: {string.Join(" | ", recorder.Rtsp.Playbacks)}");
        var scan = recorder.Rtsp.Playbacks[1];
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double rate = page.MeasureRate(TimeSpan.FromSeconds(8));
        Assert.InRange(rate, 2.5, 5.5);
        Assert.Equal(1, recorder.Rtsp.Count("404"));                 // un solo tentativo sul formato veloce
        var jumps = scan.PlayRanges.Skip(1).ToList();
        app.Note($"salti: {scan}");
        Assert.True(jumps.Count >= 2 && jumps.All(j => j.HasValue), $"attesi almeno due PLAY con Range: {scan}");
        Assert.True(jumps.Zip(jumps.Skip(1)).All(p => p.Second > p.First), $"i salti non vanno avanti: {scan}");
        // Il registratore ha davvero mandato video di più avanti di quanto ne passi a tempo reale
        double sent = (scan.LastFrameTime!.Value - scan.Request.Start).TotalSeconds;
        Assert.True(sent > 2 * clock.Elapsed.TotalSeconds, $"mandati {sent:F1} s di registrazione in {clock.Elapsed.TotalSeconds:F1} s: {scan}");

        // x1: la stessa sessione prosegue senza più salti
        page.SetSpeed(1);
        Thread.Sleep(1000);
        int plays = scan.PlayRanges.Count;
        AssertRate(page.MeasureRate(TimeSpan.FromSeconds(4)), 1);
        Assert.Equal(plays, scan.PlayRanges.Count);
        Assert.Equal(2, recorder.Rtsp.Playbacks.Count);
        Assert.Equal(1, recorder.Rtsp.PeakPlaybacks);
        Assert.Equal(FakePlaybackEnd.Teardown, recorder.Rtsp.Playbacks[0].End);

        page.Stop();
        Assert.Equal(FakePlaybackEnd.Teardown, scan.End);
        app.CloseAndVerify();
    }

    [UiFact]
    public void Due_telecamere_spuntate_si_riproducono_insieme_e_Ferma_chiude_entrambe_le_sessioni()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();

        var checks = page.TimelineChecks();
        checks[0].SetChecked(true);
        checks[1].SetChecked(true);
        app.Note($"aiuto sotto le righe: «{app.Text("MultiHintText")}»");
        recorder.Rtsp.ResetPeakPlaybacks();

        // «Riproduci» sull'ora continua di «Finta 1», spuntata insieme a «Finta 2»
        page.PlaySegment(0, expectedPlaybacks: 2);
        Assert.Equal($"2 telecamere · {Day(Today)} 01:00:00 → 02:00:00", app.Text("PlaybackTitleText"));
        page.WaitForStatus("In riproduzione");
        Assert.Equal("Finta 1 · alta qualità", app.Find("MultiTitle0").Name());
        Assert.Equal("Finta 2 · alta qualità", app.Find("MultiTitle1").Name());
        var playbacks = recorder.Rtsp.Playbacks;
        Assert.Equal([1, 2], playbacks.Select(p => p.Channel).Order());
        Assert.All(playbacks, p => Assert.True(p.Fast && !p.SubStream && p.PlayRanges is [null], $"attesa la riproduzione veloce del flusso principale, PLAY senza Range: {p}"));
        Assert.InRange(page.MeasureRate(TimeSpan.FromSeconds(4)), 0.6, 1.4);

        // x4 sulle stesse sessioni: il ritmo lo dà chi legge, niente sessioni nuove
        page.SetSpeed(4);
        AssertRate(page.MeasureRate(TimeSpan.FromSeconds(5)), 4);
        Assert.Equal(2, recorder.Rtsp.Playbacks.Count);

        page.Stop();
        Assert.All(recorder.Rtsp.Playbacks, p => Assert.Equal(FakePlaybackEnd.TeardownAndDrained, p.End));
        Assert.Equal(2, recorder.Rtsp.PeakPlaybacks);
        app.CloseAndVerify();
    }

    // ------------------------------------------------------------------ barre: salto e avvio

    [UiFact]
    public void Il_salto_dalla_barra_a_tempo_reale_riposiziona_la_stessa_sessione_avanti_e_indietro()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        page.PlaySegment(0);
        page.WaitForStatus("In riproduzione");
        var playback = Assert.Single(recorder.Rtsp.Playbacks);
        var (value, maximum) = page.PositionBar();
        Assert.Equal(3600, maximum);
        Assert.InRange(value, 0, 10);

        // Avanti: PLAY con Range sulla stessa sessione, la posizione riparte da lì a tempo reale
        page.SeekTo(1800);
        Wait.For(() => page.Position() >= 1800, TimeSpan.FromSeconds(5), () => $"la posizione non è arrivata a 1800 s: {page.Position()} s");
        Wait.For(() => playback.PlayRanges.Count >= 2, TimeSpan.FromSeconds(5), () => $"il registratore non ha ricevuto il salto: {playback}");
        Assert.InRange(playback.PlayRanges[^1]!.Value, 1798, 1802);
        Assert.InRange(page.MeasureRate(TimeSpan.FromSeconds(3)), 0.6, 1.4);
        Assert.InRange(page.PositionBar().Value, 1800, 1815);

        // Indietro, sulla stessa sessione
        page.SeekTo(600);
        Wait.For(() => page.Position() is >= 600 and < 700, TimeSpan.FromSeconds(5), () => $"la posizione non è tornata a 600 s: {page.Position()} s");
        Wait.For(() => playback.PlayRanges.Count >= 3, TimeSpan.FromSeconds(5), () => $"il registratore non ha ricevuto il salto: {playback}");
        Assert.InRange(playback.PlayRanges[^1]!.Value, 598, 602);
        Assert.Single(recorder.Rtsp.Playbacks);
        Assert.Equal("In riproduzione", page.Status);

        page.Stop();
        Assert.Equal(FakePlaybackEnd.Teardown, playback.End);
        app.CloseAndVerify();
    }

    [UiFact]
    public void Il_salto_in_riproduzione_veloce_apre_una_sessione_nuova_dal_punto_chiesto_alla_stessa_velocita()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        page.PlaySegment(0);
        page.SetSpeed(4);
        Wait.For(() => recorder.Rtsp.Playbacks is [_, { FramesSent: > 0 }], TimeSpan.FromSeconds(10), () => "la sessione veloce non manda");
        recorder.Rtsp.ResetPeakPlaybacks();

        page.SeekTo(2400);
        Wait.For(() => recorder.Rtsp.Playbacks is [_, _, { FramesSent: > 0 }], TimeSpan.FromSeconds(10),
            () => $"nessuna sessione nuova dal punto chiesto: {string.Join(" | ", recorder.Rtsp.Playbacks)}");
        page.WaitForStatus("Riproduzione x4");
        page.WaitForNoPlaybackExcept(1);
        var all = recorder.Rtsp.Playbacks;
        var origin = all[0].Request.Start;
        var jump = all[2];
        Assert.True(jump.Fast, $"il salto in veloce deve restare nel formato veloce: {jump}");
        Assert.InRange((jump.Request.Start - origin).TotalSeconds, 2399, 2401);
        Assert.Equal(all[0].Request.Stop, jump.Request.Stop);
        Assert.Equal(FakePlaybackEnd.TeardownAndDrained, all[1].End);
        Assert.Equal(1, recorder.Rtsp.PeakPlaybacks);
        Assert.InRange(page.Position(), 2400, 2600);
        AssertRate(page.MeasureRate(TimeSpan.FromSeconds(4)), 4);

        page.Stop();
        app.CloseAndVerify();
    }

    [UiFact]
    public void Il_salto_con_due_telecamere_riparte_da_quel_punto_su_entrambe()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        var checks = page.TimelineChecks();
        checks[0].SetChecked(true);
        checks[1].SetChecked(true);
        page.PlaySegment(0, expectedPlaybacks: 2);
        page.WaitForStatus("In riproduzione");
        recorder.Rtsp.ResetPeakPlaybacks();

        page.SeekTo(1200);
        Wait.For(() => recorder.Rtsp.Playbacks.Count == 4 && recorder.Rtsp.Playbacks.Skip(2).All(p => p.FramesSent > 0), TimeSpan.FromSeconds(15),
            () => $"attese due sessioni nuove dal punto chiesto: {string.Join(" | ", recorder.Rtsp.Playbacks)}");
        page.WaitForStatus("In riproduzione");
        page.WaitForNoPlaybackExcept(2);
        var all = recorder.Rtsp.Playbacks;
        var origin = all[0].Request.Start;
        Assert.Equal([1, 2], all.Skip(2).Select(p => p.Channel).Order());
        Assert.All(all.Skip(2), p => Assert.InRange((p.Request.Start - origin).TotalSeconds, 1199, 1201));
        Assert.All(all.Take(2), p => Assert.Equal(FakePlaybackEnd.TeardownAndDrained, p.End));
        app.Note($"riproduzioni contemporanee al massimo durante il salto: {recorder.Rtsp.PeakPlaybacks}");
        Assert.InRange(recorder.Rtsp.PeakPlaybacks, 2, 3);
        Wait.For(() => page.Position() >= 1200, TimeSpan.FromSeconds(5), () => $"la posizione comune non è arrivata a 1200 s: {page.Position()} s");
        Assert.InRange(page.MeasureRate(TimeSpan.FromSeconds(4)), 0.6, 1.4);

        page.Stop();
        Assert.All(recorder.Rtsp.Playbacks, p => Assert.Equal(FakePlaybackEnd.TeardownAndDrained, p.End));
        app.CloseAndVerify();
    }

    [UiFact]
    public void Un_ora_scelta_sulla_barra_della_giornata_avvia_la_riproduzione_da_lì_fino_a_fine_giornata()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        var bars = page.TimelineBars();
        Assert.Equal(["Giornata di Finta 1", "Giornata di Finta 2", "Giornata di Finta 3", "Giornata di Finta 4"], bars.Select(b => b.Name()));
        app.Note($"aiuto della barra: «{bars[0].Current.HelpText}»");
        Assert.StartsWith("2 intervalli registrati: 01:00:00 → 02:00:00", bars[0].Current.HelpText, StringComparison.Ordinal);

        // Dentro l'ora continua di «Finta 1»: da quell'ora a fine giornata, a tempo reale
        page.ChooseTime(0, new TimeSpan(1, 30, 0));
        Assert.Equal($"Finta 1 · {Day(Today)} 01:30:00 → 23:59:59", app.Text("PlaybackTitleText"));
        page.WaitForStatus("In riproduzione");
        var first = Assert.Single(recorder.Rtsp.Playbacks);
        Assert.Equal((1, false), (first.Channel, first.Fast));
        Assert.Equal((Today.ToDateTime(new TimeOnly(1, 30)), Today.ToDateTime(new TimeOnly(23, 59, 59))), (first.Request.Start, first.Request.Stop));
        Assert.Equal(5400, page.ChosenTime(0));

        // Un'ora senza registrazione su «Finta 2»: si parte dall'intervallo successivo (il movimento delle 10:00)
        page.ChooseTime(1, new TimeSpan(5, 0, 0));
        Assert.Equal($"Finta 2 · {Day(Today)} 10:00:00 → 23:59:59", app.Text("PlaybackTitleText"));
        page.WaitForStatus("In riproduzione");
        page.WaitForNoPlaybackExcept(1);
        var second = recorder.Rtsp.Playbacks[^1];
        Assert.Equal(2, second.Channel);
        Assert.Equal(Today.ToDateTime(new TimeOnly(10, 0)), second.Request.Start);
        Assert.Equal(FakePlaybackEnd.Teardown, first.End);

        page.Stop();
        app.CloseAndVerify();
    }

    [UiFact]
    public void Con_più_telecamere_spuntate_l_ora_scelta_sulla_barra_le_avvia_insieme_da_lì()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        var checks = page.TimelineChecks();
        checks[0].SetChecked(true);
        checks[2].SetChecked(true);
        recorder.Rtsp.ResetPeakPlaybacks();

        // Sulla barra di «Finta 3»: parte lei e con lei «Finta 1», dalla stessa ora
        page.ChooseTime(2, new TimeSpan(1, 15, 0), expectedPlaybacks: 2);
        Assert.Equal($"2 telecamere · {Day(Today)} 01:15:00 → 23:59:59", app.Text("PlaybackTitleText"));
        page.WaitForStatus("In riproduzione");
        Assert.Equal("Finta 3 · alta qualità", app.Find("MultiTitle0").Name());
        Assert.Equal("Finta 1 · alta qualità", app.Find("MultiTitle1").Name());
        var playbacks = recorder.Rtsp.Playbacks;
        Assert.Equal([1, 3], playbacks.Select(p => p.Channel).Order());
        Assert.All(playbacks, p => Assert.True(p.Fast && !p.SubStream && p.Request.Start == Today.ToDateTime(new TimeOnly(1, 15)),
            $"attesa la riproduzione veloce del flusso principale dalle 01:15: {p}"));
        Assert.Equal(2, recorder.Rtsp.PeakPlaybacks);
        Assert.InRange(page.MeasureRate(TimeSpan.FromSeconds(4)), 0.6, 1.4);

        page.Stop();
        Assert.All(recorder.Rtsp.Playbacks, p => Assert.Equal(FakePlaybackEnd.TeardownAndDrained, p.End));
        app.CloseAndVerify();
    }

    // ------------------------------------------------------------------ esportazioni e istantanee (cartella della prova)

    [UiFact]
    public void L_elenco_si_esporta_in_CSV_nella_cartella_data_senza_chiedere_dove()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();

        var file = page.ExportCsv();
        Assert.Equal($"registrazioni-{Today:yyyyMMdd}.csv", Path.GetFileName(file));
        Assert.Null(app.MessageBox());
        var lines = File.ReadAllLines(file);
        Assert.Equal(9, lines.Length);
        Assert.Equal("Data;Canale;Telecamera;Inizio;Fine;Durata;Tipo", lines[0]);
        Assert.StartsWith($"{Today:yyyy-MM-dd};1;Finta 1;01:00:00;02:00:00;01:00:00;", lines[1], StringComparison.Ordinal);
        Assert.StartsWith($"{Today:yyyy-MM-dd};4;Finta 4;10:00:00;10:01:00;00:01:00;", lines[8], StringComparison.Ordinal);
        Assert.Equal([0xEF, 0xBB, 0xBF], File.ReadAllBytes(file)[..3]);         // con il segno UTF-8: Excel legge gli accenti
        app.CloseAndVerify();
    }

    [UiFact]
    public void Una_clip_breve_si_esporta_nel_formato_veloce_nella_cartella_data()
    {
        using var recorder = new FakeRecorder();
        recorder.Model.Recordings.Set(Today, 1, FakeSegment.At(FakeSegment.Continuous, "03:00:00", "03:00:06"));
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();

        page.StartClipExport(0);
        var status = page.WaitForClipExport();
        var name = $"Finta 1_{Today:yyyyMMdd}_030000.mp4";
        Assert.StartsWith($"Clip salvata: {name} (", status, StringComparison.Ordinal);
        Assert.Null(app.MessageBox());
        var file = new FileInfo(Path.Combine(app.OutputFolder, name));
        Assert.True(file.Exists && file.Length > 0, $"clip assente o vuota: {file.FullName}");
        var export = Assert.Single(recorder.Rtsp.Playbacks);
        Assert.True(export.Fast && export.FramesSent > 0, $"attesa l'esportazione dal formato veloce: {export}");
        Assert.Equal((Today.ToDateTime(new TimeOnly(3, 0)), Today.ToDateTime(new TimeOnly(3, 0, 6))), (export.Request.Start, export.Request.Stop));
        Assert.True(app.Find("PlayButton").IsEnabled(), "a esportazione finita «Riproduci» torna disponibile");
        app.CloseAndVerify();
    }

    [UiFact]
    public void Senza_formato_veloce_la_clip_si_esporta_a_tempo_reale()
    {
        using var recorder = new FakeRecorder();
        recorder.Rtsp.FastFormat = false;
        recorder.Model.Recordings.Set(Today, 1, FakeSegment.At(FakeSegment.Continuous, "03:00:00", "03:00:06"));
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();

        var clock = System.Diagnostics.Stopwatch.StartNew();
        page.StartClipExport(0);
        var status = page.WaitForClipExport();
        app.Note($"esportazione a tempo reale in {clock.Elapsed.TotalSeconds:F1} s");
        var name = $"Finta 1_{Today:yyyyMMdd}_030000.mp4";
        Assert.StartsWith($"Clip salvata: {name} (", status, StringComparison.Ordinal);
        var file = new FileInfo(Path.Combine(app.OutputFolder, name));
        Assert.True(file.Exists && file.Length > 0, $"clip assente o vuota: {file.FullName}");
        Assert.Equal(1, recorder.Rtsp.Count("404"));                        // un solo tentativo sul formato veloce
        var export = Assert.Single(recorder.Rtsp.Playbacks);
        Assert.True(!export.Fast && export.FramesSent > 0, $"attesa l'esportazione a tempo reale: {export}");
        Assert.True(clock.Elapsed.TotalSeconds >= 6, "a tempo reale la clip di 6 s non può arrivare prima di 6 s");
        Wait.For(() => export.End == FakePlaybackEnd.Teardown, TimeSpan.FromSeconds(5), () => $"sessione dell'esportazione non chiusa: {export}");
        app.CloseAndVerify();
    }

    [UiFact]
    public void Un_esportazione_annullata_chiude_la_sessione_e_tiene_la_parte_scaricata()
    {
        using var recorder = new FakeRecorder();
        recorder.Rtsp.FastFormat = false;
        recorder.Model.Recordings.Set(Today, 1, FakeSegment.At(FakeSegment.Continuous, "03:00:00", "03:05:00"));
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();

        page.StartClipExport(0);
        Wait.For(() => recorder.Rtsp.Playbacks is [{ FramesSent: > 50 }], TimeSpan.FromSeconds(15),
            () => $"il registratore non sta mandando: {string.Join(" | ", recorder.Rtsp.Playbacks)}");
        Assert.False(app.Find("PlayButton").IsEnabled(), "durante l'esportazione non si riproduce: il registratore regge poche sessioni");
        app.Find("ClipCancelButton").Invoke();
        var status = page.WaitForClipExport();
        var name = $"Finta 1_{Today:yyyyMMdd}_030000.mp4";
        Assert.StartsWith("Annullata: salvati 00:00:0", status, StringComparison.Ordinal);
        Assert.Contains(name, status, StringComparison.Ordinal);
        Assert.True(new FileInfo(Path.Combine(app.OutputFolder, name)).Length > 0, "la parte scaricata non è nel file");
        var export = Assert.Single(recorder.Rtsp.Playbacks);
        Wait.For(() => export.End == FakePlaybackEnd.Teardown, TimeSpan.FromSeconds(5), () => $"sessione dell'esportazione non chiusa: {export}");
        Assert.False(app.IsShown("ClipCancelButton"));
        app.CloseAndVerify();
    }

    [UiFact]
    public void L_istantanea_durante_la_riproduzione_finisce_nella_cartella_data_senza_appunti()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        page.PlaySegment(0);
        page.WaitForStatus("In riproduzione");
        page.MeasureRate(TimeSpan.FromSeconds(1));                      // qualche fotogramma a video

        app.Find("PlaybackSnapshotButton").Invoke();
        Wait.For(() => page.Status.StartsWith("Salvato ", StringComparison.Ordinal), TimeSpan.FromSeconds(10), () => $"istantanea non salvata: «{page.Status}»");
        var name = page.Status["Salvato ".Length..];
        Assert.Matches($@"^Finta 1_{Today:yyyyMMdd}_01\d{{4}}\.png$", name);   // niente «e copiato negli appunti»
        var file = new FileInfo(Path.Combine(app.OutputFolder, name));
        Assert.True(file.Exists && file.Length > 0, $"istantanea assente o vuota: {file.FullName}");

        page.Stop();
        app.CloseAndVerify();
    }

    [UiFact]
    public void Uscire_dalla_vista_durante_una_riproduzione_veloce_chiude_la_sessione_e_il_dal_vivo_riparte()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();
        page.PlaySegment(0);
        page.SetSpeed(4);

        app.Find("NavLive").Select();
        page.WaitForNoPlayback();
        var playbacks = recorder.Rtsp.Playbacks;
        Assert.Equal([FakePlaybackEnd.Teardown, FakePlaybackEnd.TeardownAndDrained], playbacks.Select(p => p.End));
        app.WaitForStreams(4);
        Assert.Equal(8, recorder.Rtsp.VideoPlays.Count);
        Assert.Equal(["Finta 1", "Finta 2", "Finta 3", "Finta 4"], app.TileNames());
        Assert.Empty(app.StrayVideoWindows());
        app.CloseAndVerify();
    }

    [UiFact]
    public void Un_evento_si_riproduce_con_anticipo_e_coda_e_chiudere_il_programma_in_veloce_manda_il_TEARDOWN()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        var page = new RecordingsPage(app, recorder);
        page.Open();
        page.Search();

        // Il minuto di movimento delle 10:00: 10 s di anticipo e 5 di coda
        page.PlaySegment(1);
        Assert.Equal($"Finta 1 · {Day(Today)} 09:59:50 → 10:01:05", app.Text("PlaybackTitleText"));
        var first = Assert.Single(recorder.Rtsp.Playbacks);
        Assert.Equal(Today.ToDateTime(new TimeOnly(9, 59, 50)), first.Request.Start);
        Assert.Equal(Today.ToDateTime(new TimeOnly(10, 1, 5)), first.Request.Stop);
        page.SetSpeed(2);

        // La chiusura del programma ferma la riproduzione come «Ferma»: TEARDOWN e lettura fino al silenzio
        app.CloseAndVerify();
        Assert.Equal([FakePlaybackEnd.Teardown, FakePlaybackEnd.TeardownAndDrained], recorder.Rtsp.Playbacks.Select(p => p.End));
    }
}
