using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// La ricerca della vista Registrazioni, senza finestra: controlli prima di partire, risultati,
/// riepilogo, «nessuna registrazione» distinto da «registratore non interrogabile», ricerche
/// superate, spunte delle telecamere da riprodurre insieme. Il servizio è quello vero, su un
/// finto registratore al posto della rete.
/// </summary>
public class RecordingSearchViewModelTests
{
    private static readonly DateTime Today = new(2025, 1, 2);

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2025, 1, 2, 12, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    /// <summary>Canale 1: un'ora continua e un minuto di movimento; canale 2: un'ora continua.</summary>
    private const string TwoChannels = """
        {"data": {"search_result": [
            {"ch": 0, "data": [[1, 3600, 7200, 255], [2, 36000, 36060, 255]]},
            {"ch": 1, "data": [[1, 3600, 7200, 255]]}
        ]}}
        """;

    private static AppConfig Config(int cameras = 2, string ip = "192.0.2.10")
    {
        var config = FakeNvrWeb.Config(ip);
        config.Cameras = Enumerable.Range(1, cameras).Select(i => new CameraConfig { Channel = i, Name = $"Telecamera {i}", Position = i }).ToList();
        return config;
    }

    /// <summary>Il modello come lo crea la vista: una sessione sola per tutta la visita.</summary>
    private static RecordingSearchViewModel Model(FakeNvrWeb web, AppConfig config)
    {
        NvrApiService? session = null;
        var model = new RecordingSearchViewModel(() => session ??= web.Open(config), new FixedClock());
        model.LoadChannels(config);
        return model;
    }

    [Fact]
    public void Prima_di_partire_controlla_registratore_telecamere_e_giorno_senza_chiamare_il_registratore()
    {
        UiThread.Run(async () =>
        {
            var web = new FakeNvrWeb();
            var model = Model(web, Config());

            Assert.Equal(SearchOutcome.Invalid, await model.SearchAsync("", Today, RecordingType.All));
            Assert.StartsWith("Registratore non configurato", model.Status.Text, StringComparison.Ordinal);
            Assert.True(model.Status.IsError);

            Assert.Equal(SearchOutcome.Invalid, await model.SearchAsync("192.0.2.10", Today.AddDays(1), RecordingType.All));
            Assert.Equal("Il giorno scelto è nel futuro", model.Status.Text);

            model.SelectAll(false);
            Assert.Equal(SearchOutcome.Invalid, await model.SearchAsync("192.0.2.10", Today, RecordingType.All));
            Assert.Equal("Seleziona almeno una telecamera", model.Status.Text);

            Assert.Empty(web.Calls);
            Assert.Equal(RecordingSearchViewModel.InitialSummary, model.Summary);
        });
    }

    [Fact]
    public void I_risultati_riempiono_elenco_righe_della_giornata_e_riepilogo_con_un_solo_accesso()
    {
        UiThread.Run(async () =>
        {
            var web = new FakeNvrWeb();
            web.Answer("frmFlashVideoQuery", TwoChannels);
            var model = Model(web, Config(cameras: 3));

            Assert.Equal(SearchOutcome.Found, await model.SearchAsync("192.0.2.10", Today, RecordingType.All));

            Assert.Equal(3, model.Segments.Count);
            Assert.Equal([1, 2, 3], model.Timelines.Select(r => r.Channel));          // una riga per telecamera cercata, anche se vuota
            Assert.Equal([2, 1, 0], model.Timelines.Select(r => r.Segments.Count));
            Assert.Equal("Telecamera 1", model.Timelines[0].Name);
            Assert.EndsWith(": 3 intervalli, 2 h 01 min registrati, 1 con movimento", model.Summary, StringComparison.Ordinal);
            Assert.Equal(("Ricerca completata", false), (model.Status.Text, model.Status.IsError));
            Assert.Equal((false, true, true), (model.ShowTimelineEmpty, model.ShowTimelineHint, model.ShowMultiHint));
            Assert.True(model.CanExport);
            Assert.False(model.IsSearching);
            Assert.Equal(DateOnly.FromDateTime(Today), model.ResultDay);

            // Una seconda ricerca riusa l'accesso: il registratore non ha logout
            await model.SearchAsync("192.0.2.10", Today, RecordingType.Motion);
            Assert.Equal(1, web.SessionsOpened);
            Assert.Equal(1, web.Calls.Count(c => c == "frmUserLogin"));
        });
    }

    [Fact]
    public void Un_giorno_senza_registrazioni_dice_nessuna_registrazione()
    {
        UiThread.Run(async () =>
        {
            var web = new FakeNvrWeb();
            web.Answer("frmFlashVideoQuery", """{"data": {"search_result": []}}""");
            var model = Model(web, Config());

            Assert.Equal(SearchOutcome.Empty, await model.SearchAsync("192.0.2.10", Today, RecordingType.All));

            Assert.StartsWith("Nessuna registrazione il ", model.Summary, StringComparison.Ordinal);
            Assert.Equal(("Nessun risultato", false), (model.Status.Text, model.Status.IsError));
            Assert.Empty(model.Segments);
            Assert.Equal(2, model.Timelines.Count);
            Assert.Equal((false, false, false), (model.ShowTimelineEmpty, model.ShowTimelineHint, model.ShowMultiHint));
            Assert.False(model.CanExport);
        });
    }

    [Fact]
    public void Un_registratore_che_non_si_lascia_interrogare_non_diventa_nessuna_registrazione()
    {
        UiThread.Run(async () =>
        {
            var web = new FakeNvrWeb();
            web.Answer("frmUserLogin", null);                   // interfaccia web assente
            var model = Model(web, Config());

            Assert.Equal(SearchOutcome.Unavailable, await model.SearchAsync("192.0.2.10", Today, RecordingType.All));

            Assert.Equal(("Registrazioni non disponibili", true), (model.Status.Text, model.Status.IsError));
            Assert.DoesNotContain("Nessuna registrazione", model.Summary, StringComparison.Ordinal);
            Assert.NotEqual(RecordingSearchViewModel.InitialSummary, model.Summary);
            Assert.False(model.ShowTimelineEmpty);
            Assert.DoesNotContain("frmFlashVideoQuery", web.Calls);
            Assert.False(model.IsSearching);
        });
    }

    [Fact]
    public void Una_ricerca_superata_da_un_altra_non_tocca_i_risultati_e_non_riattiva_Cerca()
    {
        UiThread.Run(async () =>
        {
            var web = new FakeNvrWeb();
            web.Answer("frmFlashVideoQuery", TwoChannels);
            var model = Model(web, Config());
            var hold = web.HoldNext("frmFlashVideoQuery", honorCancellation: false);

            var first = model.SearchAsync("192.0.2.10", Today, RecordingType.All);
            await hold.Reached.Task;
            Assert.True(model.IsSearching);
            Assert.Equal("Ricerca in corso su 2 telecamere…", model.Status.Text);

            web.Answer("frmFlashVideoQuery", """{"data": {"search_result": [{"ch": 1, "data": [[1, 0, 60, 255]]}]}}""");
            var second = model.SearchAsync("192.0.2.10", Today, RecordingType.All);
            hold.Release.SetResult();

            Assert.Equal(SearchOutcome.Found, await second);
            Assert.Equal(SearchOutcome.Cancelled, await first);
            var only = Assert.Single(model.Segments);
            Assert.Equal(2, only.Channel);
            Assert.False(model.IsSearching);
        });
    }

    [Fact]
    public void Le_spunte_per_riprodurre_insieme_hanno_un_massimo_e_restano_fra_una_ricerca_e_l_altra()
    {
        UiThread.Run(async () =>
        {
            var web = new FakeNvrWeb();
            web.Answer("frmFlashVideoQuery", TwoChannels);
            var model = Model(web, Config(cameras: 5));
            await model.SearchAsync("192.0.2.10", Today, RecordingType.All);
            Assert.StartsWith("Per riprodurre più telecamere insieme spuntane da 2 a 4", model.MultiHint.Text, StringComparison.Ordinal);

            foreach (var row in model.Timelines.Take(2)) Tick(model, row);
            Assert.Equal("2 telecamere spuntate: clicca sulla barra di una di loro per riprodurle insieme", model.MultiHint.Text);

            foreach (var row in model.Timelines.Skip(2)) Tick(model, row);
            Assert.Equal([true, true, true, true, false], model.Timelines.Select(r => r.IsMultiSelected));
            Assert.True(model.MultiHint.IsError);
            Assert.StartsWith("Si possono riprodurre insieme al massimo 4 telecamere", model.MultiHint.Text, StringComparison.Ordinal);

            // Tolta una spunta, una ricerca nuova ritrova le altre tre
            model.Timelines[1].IsMultiSelected = false;
            model.TogetherChanged(model.Timelines[1]);
            await model.SearchAsync("192.0.2.10", Today, RecordingType.All);
            Assert.Equal([true, false, true, true, false], model.Timelines.Select(r => r.IsMultiSelected));
            Assert.False(model.MultiHint.IsError);
        });
    }

    /// <summary>Come il clic sulla casella: il collegamento ai dati cambia la spunta, poi arriva l'evento.</summary>
    private static void Tick(RecordingSearchViewModel model, TimelineRow row)
    {
        row.IsMultiSelected = true;
        model.TogetherChanged(row);
    }

    [Fact]
    public void Insieme_solo_se_la_telecamera_scelta_è_spuntata_e_le_altre_hanno_registrazioni_nell_intervallo()
    {
        UiThread.Run(async () =>
        {
            var web = new FakeNvrWeb();
            web.Answer("frmFlashVideoQuery", TwoChannels);
            var model = Model(web, Config(cameras: 3));
            await model.SearchAsync("192.0.2.10", Today, RecordingType.All);
            var start = Today.AddHours(1);
            var stop = Today.AddHours(2);

            // Una sola spuntata: da sola
            Tick(model, model.Timelines[0]);
            Assert.Null(model.PlanTogether(1, "Telecamera 1", start, stop, deviceSupportsTogether: true));

            // Spuntate 1 e 3, scelta la 2 che non è spuntata: da sola
            Tick(model, model.Timelines[2]);
            Assert.Null(model.PlanTogether(2, "Telecamera 2", start, stop, deviceSupportsTogether: true));

            // Scelta la 1: la 3 non ha registrazioni, quindi da sola, e lo si dice
            Assert.Null(model.PlanTogether(1, "Telecamera 1", start, stop, deviceSupportsTogether: true));
            Assert.StartsWith("Le altre telecamere spuntate non hanno registrazioni", model.Status.Text, StringComparison.Ordinal);

            // Spuntata anche la 2: insieme la 1 e la 2, con la nota sulla 3
            Tick(model, model.Timelines[1]);
            var plan = model.PlanTogether(1, "Telecamera 1", start, stop, deviceSupportsTogether: true);
            Assert.NotNull(plan);
            Assert.Equal(new[] { (1, "Telecamera 1"), (2, "Telecamera 2") }, plan.Channels);
            Assert.Equal(" · 1 spuntate senza registrazione in questo intervallo", plan.Note);

            // Un dispositivo senza la riproduzione veloce del secondario non lo permette
            Assert.Null(model.PlanTogether(1, "Telecamera 1", start, stop, deviceSupportsTogether: false));
            Assert.True(model.Status.IsError);
        });
    }

    [Fact]
    public void Il_giorno_non_va_oltre_oggi_e_le_scelte_delle_telecamere_restano_alla_riapertura()
    {
        var web = new FakeNvrWeb();
        var config = Config(cameras: 3);
        var model = Model(web, config);

        Assert.Equal(Today.AddDays(-1), model.Shift(Today, -1));
        Assert.Null(model.Shift(Today, +1));
        Assert.Equal(Today, model.Shift(null, 0));

        model.Channels[1].IsSelected = false;
        config.Cameras.Add(new CameraConfig { Channel = 4, Name = "Nuova", Position = 4 });
        model.LoadChannels(config);
        Assert.Equal([true, false, true, true], model.Channels.Select(c => c.IsSelected));
    }
}
