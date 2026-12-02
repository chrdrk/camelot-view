using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// La pagina Dispositivo senza interfaccia: il modello con la sessione vera verso un finto
/// registratore (<see cref="FakeNvrWeb"/>). Le prove girano su un thread solo, come
/// sull'interfaccia (<see cref="UiThread"/>).
/// </summary>
public class DeviceViewModelTests
{
    /// <summary>Un orologio fermo: «Aggiornato alle 12:00:00».</summary>
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2025, 1, 2, 12, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override long GetTimestamp() => 0;
    }

    private static readonly string[] VisitCalls =
    [
        "frmUserLogin", "GetFactoryInfo", "frmDevicePara",
        "frmNetWorkCap", "frmNetSetting_multi", "frmNetDDNSPara", "frmEmailSetting",
        "frmDeviceTimeCtrl", "frmNetNtpPara", "frmGetTimeZoneCap", "frmDDSTPara",
        "frmUserManage", "frmGetHDInfo", "frmGetPreviewInfo", "frmNetDevCFG", "frmUserOnline",
        "frmVideoPlanPara", "frmVideoPlanPara", "frmMotionDetPara", "frmMotionDetPara",
    ];

    private static DeviceViewModel Model(FakeNvrWeb recorder) => new(recorder.Open, new FixedClock());

    /// <summary>Entra nella vista e restituisce il caricamento partito.</summary>
    private static Task Visit(DeviceViewModel model, string ip = "192.0.2.10")
    {
        model.Activate(FakeNvrWeb.Config(ip));
        return model.RefreshCommand.ExecutionTask ?? Task.CompletedTask;
    }

    private static StatusLine[] Cards(DeviceViewModel m) =>
        [m.DeviceStatus, m.NetworkStatus, m.DisksStatus, m.ChannelsStatus, m.PlansStatus, m.MotionStatus, m.UsersStatus, m.SessionsStatus];

    [Fact]
    public void Una_visita_legge_le_schede_nell_ordine_della_pagina_con_un_solo_accesso() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        using var model = Model(recorder);

        await Visit(model);

        Assert.Equal(VisitCalls, recorder.Calls);
        Assert.Equal(1, recorder.SessionsOpened);
        Assert.False(model.IsLoading);
        Assert.True(model.RefreshCommand.CanExecute(null));
        Assert.StartsWith("Aggiornato alle 12:00:00 (", model.GlobalStatus.Text, StringComparison.Ordinal);
        Assert.All(Cards(model), s => Assert.False(s.IsError));

        Assert.Equal("", model.DeviceStatus.Text);
        Assert.Contains(model.DeviceRows, r => r.Label == "Indirizzo" && r.Value == "192.0.2.10:80");
        Assert.Equal("", model.NetworkStatus.Text);
        Assert.Contains(model.NetworkRows, r => r.Label == "Gateway" && r.Value == "192.0.2.1");
        Assert.Equal("2 account", model.UsersStatus.Text);
        Assert.Equal(["Amministratore", "Utente normale"], model.UserRows.Select(u => u.Role));
        Assert.StartsWith("1 disco/i su 2 alloggiamenti — ", model.DisksStatus.Text, StringComparison.Ordinal);
        Assert.Equal(["Disco 1", "Disco 2"], model.DiskRows.Select(d => d.Title));
        Assert.Equal((1024L, 1024L), (model.DiskRows[0].UsedMb, model.DiskRows[0].FreeMb));
        Assert.Equal("nessun disco nello slot", model.DiskRows[1].Detail);

        Assert.Equal("2 telecamere su 4 canali", model.ChannelsStatus.Text);
        var first = model.ChannelRows[0];
        Assert.Equal((1, "Ingresso", "192.0.2.11", "554", "I8H", "—"), (first.Channel, first.Name, first.Ip, first.Port, first.Protocol, first.Mac));
        Assert.Equal(("—", "ONVIF"), (model.ChannelRows[1].Port, model.ChannelRows[1].Protocol));

        Assert.Equal("3 sessioni da 2 origini", model.SessionsStatus.Text);
        Assert.Equal(("192.0.2.50", 2, "2025-01-02 11:30:00"), (model.SessionRows[0].Origin, model.SessionRows[0].Count, model.SessionRows[0].LastLogin));
        Assert.Equal("Locale (davanti all'NVR)", model.SessionRows[1].Origin);

        Assert.Equal("2 canali", model.PlansStatus.Text);
        Assert.Equal(("Programmata", "Lun–Dom 00:00–23:59", "5 s / 30 s"), (model.PlanRows[0].Mode, model.PlanRows[0].Schedule, model.PlanRows[0].PrePost));
        Assert.Equal("2 canali", model.MotionStatus.Text);
        Assert.Equal(("attivo", "4"), (model.MotionRows[0].Enabled, model.MotionRows[0].Sensitivity));
    });

    [Fact]
    public void Aggiorna_rilegge_tutto_con_la_stessa_sessione_senza_righe_doppie() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        using var model = Model(recorder);
        await Visit(model);

        await model.RefreshCommand.ExecuteAsync(null);

        Assert.Single(recorder.Calls, c => c == "frmUserLogin");
        Assert.Equal(1, recorder.SessionsOpened);
        Assert.Equal(0, recorder.SessionsClosed);
        Assert.Equal(2, recorder.Calls.Count(c => c == "frmGetHDInfo"));
        Assert.Equal((2, 2, 2, 2), (model.ChannelRows.Count, model.DiskRows.Count, model.UserRows.Count, model.PlanRows.Count));
    });

    [Fact]
    public void All_uscita_la_sessione_viene_rilasciata_e_la_visita_dopo_fa_un_nuovo_accesso() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        using var model = Model(recorder);
        await Visit(model);

        model.Deactivate();
        Assert.Equal(1, recorder.SessionsClosed);

        await Visit(model);
        Assert.Equal(2, recorder.SessionsOpened);
        Assert.Equal(2, recorder.Calls.Count(c => c == "frmUserLogin"));
        Assert.Equal(2, model.ChannelRows.Count);
    });

    [Fact]
    public void Senza_registratore_configurato_non_si_apre_nessuna_connessione() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        using var model = Model(recorder);

        await Visit(model, ip: "");

        Assert.Equal(0, recorder.SessionsOpened);
        Assert.Empty(recorder.Calls);
        Assert.All(Cards(model), s => Assert.Equal(("NVR non configurato", true), (s.Text, s.IsError)));
        Assert.Equal(("NVR non configurato: aprire Impostazioni", true), (model.GlobalStatus.Text, model.GlobalStatus.IsError));
        Assert.False(model.IsLoading);
    });

    [Fact]
    public void Con_l_accesso_fallito_tutte_le_schede_sono_non_disponibili_e_il_motivo_sta_in_alto() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        recorder.Answer("frmUserLogin", null);      // come i registratori senza questa interfaccia
        using var model = Model(recorder);

        await Visit(model);

        Assert.Equal(["frmUserLogin"], recorder.Calls);
        Assert.All(Cards(model), s => Assert.Equal(("Non disponibile", true), (s.Text, s.IsError)));
        Assert.True(model.GlobalStatus.IsError);
        Assert.Contains("non ha l'interfaccia web", model.GlobalStatus.Text, StringComparison.Ordinal);
        Assert.False(model.IsLoading);
        Assert.True(model.RefreshCommand.CanExecute(null));
    });

    [Fact]
    public void Durante_il_caricamento_Aggiorna_è_disattivato_e_le_schede_dicono_cosa_leggono() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        var disks = recorder.HoldNext("frmGetHDInfo");
        using var model = Model(recorder);

        var load = Visit(model);
        await disks.Reached.Task;

        Assert.True(model.IsLoading);
        Assert.False(model.RefreshCommand.CanExecute(null));
        Assert.Equal("2 account", model.UsersStatus.Text);            // le schede già lette
        Assert.Equal("Caricamento…", model.DisksStatus.Text);         // e quelle che mancano
        Assert.Equal("Lettura da 192.0.2.10…", model.GlobalStatus.Text);

        var motion = recorder.HoldNext("frmMotionDetPara");
        disks.Release.SetResult();
        await motion.Reached.Task;
        Assert.Equal("2 canali", model.PlansStatus.Text);
        Assert.Equal("Canale 1 di 2…", model.MotionStatus.Text);

        motion.Release.SetResult();
        await load;
        Assert.True(model.RefreshCommand.CanExecute(null));
    });

    [Fact]
    public void Uscendo_durante_il_caricamento_non_si_scrive_più_niente() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        var disks = recorder.HoldNext("frmGetHDInfo");
        using var model = Model(recorder);
        var load = Visit(model);
        await disks.Reached.Task;

        model.Deactivate();
        await load;

        Assert.Equal("frmGetHDInfo", recorder.Calls[^1]);              // nessuna chiamata dopo
        Assert.Equal(1, recorder.SessionsClosed);
        Assert.Empty(model.DiskRows);
        Assert.Equal("Caricamento…", model.DisksStatus.Text);
        Assert.False(model.DisksStatus.IsError);
        Assert.Equal("Lettura da 192.0.2.10…", model.GlobalStatus.Text);
        Assert.False(model.IsLoading);
        Assert.True(model.RefreshCommand.CanExecute(null));
    });

    [Fact]
    public void Un_caricamento_superato_non_sblocca_Aggiorna_e_non_scrive_sopra_quello_nuovo() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        // La prima visita resta appesa su una richiesta che non si accorge dell'uscita
        var oldDisks = recorder.HoldNext("frmGetHDInfo", honorCancellation: false);
        using var model = Model(recorder);
        var oldLoad = Visit(model);
        await oldDisks.Reached.Task;
        model.Deactivate();

        var newDisks = recorder.HoldNext("frmGetHDInfo");
        var newLoad = Visit(model);
        await newDisks.Reached.Task;

        // Ora la richiesta vecchia risponde, e il caricamento vecchio finisce mentre il nuovo è a metà
        oldDisks.Release.SetResult();
        await oldLoad;

        Assert.Equal(["frmGetHDInfo"], recorder.CallsOf(1).SkipWhile(c => c != "frmGetHDInfo"));
        Assert.True(model.IsLoading);
        Assert.False(model.RefreshCommand.CanExecute(null));
        Assert.Empty(model.DiskRows);
        Assert.Equal("Caricamento…", model.DisksStatus.Text);
        Assert.Equal("Lettura da 192.0.2.10…", model.GlobalStatus.Text);

        newDisks.Release.SetResult();
        await newLoad;
        Assert.Equal(2, model.DiskRows.Count);
        Assert.False(model.IsLoading);
        Assert.StartsWith("Aggiornato alle", model.GlobalStatus.Text, StringComparison.Ordinal);
    });

    [Fact]
    public void Uno_stato_in_errore_torna_normale_dopo_un_aggiornamento_riuscito() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        recorder.Answer("frmUserManage", """{"Result":-1}""");
        using var model = Model(recorder);
        await Visit(model);
        Assert.Equal(("Elenco utenti non disponibile", true), (model.UsersStatus.Text, model.UsersStatus.IsError));

        recorder.Answer("frmUserManage", """{"Result":0,"Data":{"UserInfoList":[{"UserName":"admin","Priority":0}]}}""");
        await model.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(("1 account", false), (model.UsersStatus.Text, model.UsersStatus.IsError));
    });

    [Fact]
    public void Una_risposta_di_forma_inattesa_ferma_il_caricamento_con_l_errore_in_alto() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        recorder.Answer("frmUserOnline", """{"Result":0,"Data":{"LoginUserInfoList":[{"UserName":5}]}}""");
        using var model = Model(recorder);

        await Visit(model);

        Assert.True(model.GlobalStatus.IsError);
        Assert.StartsWith("Errore: ", model.GlobalStatus.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("frmVideoPlanPara", recorder.Calls);
        Assert.False(model.IsLoading);
        Assert.True(model.RefreshCommand.CanExecute(null));
    });
}
