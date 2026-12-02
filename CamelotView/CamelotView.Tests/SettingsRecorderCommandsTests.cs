using System.ComponentModel;
using System.IO;
using System.Text.Json;
using CamelotView.Models;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// I comandi delle Impostazioni che parlano con il registratore («Test connessione»,
/// «Diagnostica NVR», «Aggiorna dal registratore») e gli «IP diretti», con il modello vero e la
/// sessione vera verso il finto registratore (<see cref="FakeNvrWeb"/>: telecamere sui canali 1
/// «Ingresso» e 2 «Cortile», canali 3 e 4 liberi). Le prove girano su un thread solo, come
/// sull'interfaccia (<see cref="UiThread"/>).
/// </summary>
public class SettingsRecorderCommandsTests
{
    /// <summary>Il riallineamento atteso dall'elenco di prova (CH1 «Camera 1», CH3 «Vecchia» senza IP diretto).</summary>
    private const string ExpectedPlan =
        "Aggiunte: CH2 «Cortile». Tolte, perché sul registratore non hanno più una telecamera: CH3. Nomi aggiornati: CH1 «Ingresso».";

    /// <summary>La configurazione di prova con il canale 3 senza IP diretto: sul registratore è libero, va tolto.</summary>
    private static AppConfig Config()
    {
        var config = FakeSettingsEffects.Config();
        config.Cameras[1].Name = "Vecchia";
        config.Cameras[1].RecorderName = string.Empty;
        config.Cameras[1].DirectIp = string.Empty;
        return config;
    }

    private static (FakeSettingsEffects Effects, SettingsViewModel Model) Open(AppConfig config)
    {
        var effects = new FakeSettingsEffects();
        var model = effects.Model();
        model.Load(config);
        return (effects, model);
    }

    private static int[] Channels(SettingsViewModel model) => [.. model.CameraList.Items.Select(c => c.Channel)];

    private static bool AnyCommandEnabled(SettingsViewModel m) =>
        m.Recorder.TestConnectionCommand.CanExecute(null) || m.Recorder.RunDiagnosticsCommand.CanExecute(null) ||
        m.Recorder.SyncFromRecorderCommand.CanExecute(null);

    [Fact]
    public void Test_connessione_riuscito_con_un_solo_accesso_riallinea_l_elenco_e_prova_il_video() => UiThread.Run(async () =>
    {
        var config = Config();
        var before = JsonSerializer.Serialize(config);
        var (effects, model) = Open(config);

        await model.Recorder.TestConnectionCommand.ExecuteAsync(null);

        var result = model.Recorder.TestResult;
        Assert.True(result.IsSuccess);
        Assert.False(result.IsError);
        Assert.StartsWith("Connesso (", result.Text, StringComparison.Ordinal);
        Assert.Contains(" — 4 canali, 2 con telecamera. " + ExpectedPlan + " Vale da «Salva».", result.Text, StringComparison.Ordinal);
        Assert.EndsWith(Environment.NewLine + "Video del canale 1: finto.", result.Text, StringComparison.Ordinal);

        Assert.Equal((1, 1), (effects.Recorder.SessionsOpened, effects.Recorder.SessionsClosed));
        Assert.Single(effects.Recorder.Calls, c => c == "frmUserLogin");

        var (target, channel) = Assert.Single(effects.VideoChecks);
        Assert.Equal(1, channel);
        Assert.Equal(("192.0.2.10", 554, "admin", "prova"), (target.Nvr.Ip, target.Nvr.Port, target.Nvr.Username, target.Nvr.Password));

        Assert.Equal([1, 2], Channels(model));
        Assert.Equal(["Ingresso", "Cortile"], model.CameraList.Items.Select(c => c.Name));
        Assert.Equal("2", model.CameraList.ChannelCount);
        Assert.Equal(before, JsonSerializer.Serialize(config));        // vale da Salva
        Assert.True(AnyCommandEnabled(model));
    });

    [Fact]
    public void Test_connessione_usa_i_campi_non_salvati_con_le_porte_di_serie_se_non_valide() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        model.NvrIp = " 192.0.2.30 ";
        model.NvrRtspPort = "x";
        model.NvrHttpPort = "0";
        model.NvrUser = " ospite ";
        model.NvrPassword = "altra";

        await model.Recorder.TestConnectionCommand.ExecuteAsync(null);

        var (target, _) = Assert.Single(effects.VideoChecks);
        Assert.Equal(("192.0.2.30", 554, 80, "ospite", "altra"),
            (target.Nvr.Ip, target.Nvr.Port, target.Nvr.HttpPort, target.Nvr.Username, target.Nvr.Password));
    });

    [Fact]
    public void Senza_indirizzo_i_comandi_non_aprono_connessioni() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        model.NvrIp = "  ";

        await model.Recorder.TestConnectionCommand.ExecuteAsync(null);
        Assert.Equal(("Inserisci l'indirizzo IP", true), (model.Recorder.TestResult.Text, model.Recorder.TestResult.IsError));

        model.Recorder.TestResult.Clear();
        await model.Recorder.RunDiagnosticsCommand.ExecuteAsync(null);
        Assert.Equal(("Inserisci l'indirizzo IP", true), (model.Recorder.TestResult.Text, model.Recorder.TestResult.IsError));

        await model.Recorder.SyncFromRecorderCommand.ExecuteAsync(null);
        Assert.Equal("Manca l'indirizzo del registratore (scheda NVR).", model.CameraList.Info);

        Assert.Equal(0, effects.Recorder.SessionsOpened);
        Assert.Empty(effects.VideoChecks);
        Assert.True(AnyCommandEnabled(model));
    });

    [Fact]
    public void Test_connessione_con_l_accesso_rifiutato_dice_perché_e_prova_lo_stesso_il_video() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        effects.Recorder.Answer("frmUserLogin", null);          // come i registratori senza questa interfaccia

        await model.Recorder.TestConnectionCommand.ExecuteAsync(null);

        var result = model.Recorder.TestResult;
        Assert.True(result.IsError);
        Assert.StartsWith("Questo registratore non ha l'interfaccia web", result.Text, StringComparison.Ordinal);
        Assert.EndsWith(Environment.NewLine + "Video del canale 1: finto.", result.Text, StringComparison.Ordinal);
        Assert.Equal([1, 3], Channels(model));                   // elenco non toccato
        Assert.Equal((1, 1), (effects.Recorder.SessionsOpened, effects.Recorder.SessionsClosed));
    });

    [Fact]
    public void Un_errore_di_rete_durante_il_test_finisce_nell_esito_e_la_sessione_si_chiude() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        effects.VideoFailure = new IOException("collegamento caduto");

        await model.Recorder.TestConnectionCommand.ExecuteAsync(null);

        Assert.Equal(("Errore: collegamento caduto", true), (model.Recorder.TestResult.Text, model.Recorder.TestResult.IsError));
        Assert.Equal(1, effects.Recorder.SessionsClosed);
        Assert.True(AnyCommandEnabled(model));
    });

    [Fact]
    public void Un_comando_alla_volta_mentre_uno_è_in_corso_tutti_e_tre_sono_disattivati() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        var login = effects.Recorder.HoldNext("frmUserLogin");

        var run = model.Recorder.TestConnectionCommand.ExecuteAsync(null);
        await login.Reached.Task;

        Assert.True(model.Recorder.IsBusy);
        Assert.False(AnyCommandEnabled(model));
        Assert.Equal(("Test in corso...", false, false),
            (model.Recorder.TestResult.Text, model.Recorder.TestResult.IsError, model.Recorder.TestResult.IsSuccess));

        login.Release.SetResult();
        await run;
        Assert.False(model.Recorder.IsBusy);
        Assert.True(model.Recorder.TestConnectionCommand.CanExecute(null));
        Assert.True(model.Recorder.RunDiagnosticsCommand.CanExecute(null));
        Assert.True(model.Recorder.SyncFromRecorderCommand.CanExecute(null));
    });

    [Fact]
    public void Riaprendo_le_Impostazioni_durante_un_test_l_elenco_appena_caricato_non_viene_toccato() => UiThread.Run(async () =>
    {
        var config = Config();
        var (effects, model) = Open(config);
        var channels = effects.Recorder.HoldNext("frmGetPreviewInfo");

        var run = model.Recorder.TestConnectionCommand.ExecuteAsync(null);
        await channels.Reached.Task;
        model.Load(config);                                     // «Annulla» e riapertura
        channels.Release.SetResult();
        await run;

        Assert.Equal([1, 3], Channels(model));
        Assert.Equal("2", model.CameraList.ChannelCount);
        Assert.Equal("", model.Recorder.TestResult.Text);
        Assert.Empty(effects.VideoChecks);
        Assert.Equal(1, effects.Recorder.SessionsClosed);
        Assert.False(model.Recorder.IsBusy);
    });

    [Fact]
    public void Diagnostica_salva_il_rapporto_lo_apre_e_chiude_la_sessione() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        var login = effects.Recorder.HoldNext("frmUserLogin");

        var run = model.Recorder.RunDiagnosticsCommand.ExecuteAsync(null);
        await login.Reached.Task;
        Assert.Equal("Diagnostica in corso (solo letture)...", model.Recorder.TestResult.Text);
        Assert.False(AnyCommandEnabled(model));
        login.Release.SetResult();
        await run;

        var report = Assert.Single(effects.SavedReports);
        Assert.StartsWith("=== Diagnostica NVR http://192.0.2.10:80", report, StringComparison.Ordinal);
        Assert.Equal(("Report salvato: diagnostica-nvr-1.txt", true), (model.Recorder.TestResult.Text, model.Recorder.TestResult.IsSuccess));
        Assert.Equal([effects.ReportPath], effects.Opened);
        Assert.Equal((1, 1), (effects.Recorder.SessionsOpened, effects.Recorder.SessionsClosed));
        Assert.Single(effects.Recorder.Calls, c => c == "frmUserLogin");
        Assert.Equal([1, 3], Channels(model));                   // la diagnostica non riallinea l'elenco
    });

    [Fact]
    public void Diagnostica_con_il_rapporto_non_scritto_mostra_l_errore() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        effects.SaveFailure = new IOException("disco pieno");

        await model.Recorder.RunDiagnosticsCommand.ExecuteAsync(null);

        Assert.Equal(("Errore: disco pieno", true), (model.Recorder.TestResult.Text, model.Recorder.TestResult.IsError));
        Assert.Empty(effects.Opened);
        Assert.Equal(1, effects.Recorder.SessionsClosed);
        Assert.True(AnyCommandEnabled(model));
    });

    [Fact]
    public void Diagnostica_con_il_rapporto_che_non_si_apre_resta_riuscita() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        effects.OpenFailure = new Win32Exception(1155);          // nessun programma associato

        await model.Recorder.RunDiagnosticsCommand.ExecuteAsync(null);

        Assert.Equal(("Report salvato: diagnostica-nvr-1.txt", true), (model.Recorder.TestResult.Text, model.Recorder.TestResult.IsSuccess));
    });

    [Fact]
    public void Aggiorna_dal_registratore_aggiunge_toglie_e_rinomina_e_vale_da_Salva() => UiThread.Run(async () =>
    {
        var config = Config();
        var before = JsonSerializer.Serialize(config);
        var (effects, model) = Open(config);
        var closed = new List<SettingsCloseEventArgs>();
        model.CloseRequested += (_, e) => closed.Add(e);

        var login = effects.Recorder.HoldNext("frmUserLogin");
        var run = model.Recorder.SyncFromRecorderCommand.ExecuteAsync(null);
        await login.Reached.Task;
        Assert.Equal("Lettura dell'elenco dal registratore...", model.CameraList.Info);
        Assert.False(AnyCommandEnabled(model));
        login.Release.SetResult();
        await run;

        Assert.Equal(ExpectedPlan + " Vale da «Salva».", model.CameraList.Info);
        Assert.Equal([1, 2], Channels(model));
        Assert.Equal("2", model.CameraList.ChannelCount);
        Assert.Equal((1, 1), (effects.Recorder.SessionsOpened, effects.Recorder.SessionsClosed));
        Assert.Single(effects.Recorder.Calls, c => c == "frmUserLogin");
        Assert.Equal(before, JsonSerializer.Serialize(config));

        model.SaveCommand.Execute(null);
        Assert.True(Assert.Single(closed).NvrChanged);              // canali cambiati
        Assert.True(model.SaveTo(config));
        Assert.Equal([(1, "Ingresso", "Ingresso", 0), (2, "Cortile", "Cortile", 1)],
            config.Cameras.Select(c => (c.Channel, c.Name, c.RecorderName, c.Position)));
    });

    [Fact]
    public void Aggiorna_dal_registratore_due_volte_dice_che_l_elenco_corrisponde() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());

        await model.Recorder.SyncFromRecorderCommand.ExecuteAsync(null);
        await model.Recorder.SyncFromRecorderCommand.ExecuteAsync(null);

        Assert.Equal("L'elenco corrisponde a quello del registratore.", model.CameraList.Info);
        Assert.Equal((2, 2), (effects.Recorder.SessionsOpened, effects.Recorder.SessionsClosed));
    });

    [Fact]
    public void Aggiorna_dal_registratore_con_l_accesso_rifiutato_dice_perché() => UiThread.Run(async () =>
    {
        var (effects, model) = Open(Config());
        effects.Recorder.Answer("frmUserLogin", null);

        await model.Recorder.SyncFromRecorderCommand.ExecuteAsync(null);

        Assert.StartsWith("Questo registratore non ha l'interfaccia web", model.CameraList.Info, StringComparison.Ordinal);
        Assert.Equal([1, 3], Channels(model));
        Assert.Equal(1, effects.Recorder.SessionsClosed);
    });

    [Fact]
    public void IP_diretti_si_compilano_solo_dopo_una_lettura_e_si_svuotano_tutti() => UiThread.Run(async () =>
    {
        var config = FakeSettingsEffects.Config();      // CH3 con IP diretto: resta anche se il canale è libero
        var (_, model) = Open(config);

        model.CameraList.FillDirectIpsCommand.Execute(null);
        Assert.Equal("Indirizzi non ancora letti: esegui «Test connessione» nella scheda NVR, poi torna qui.", model.CameraList.Info);
        Assert.Equal(["", "192.0.2.13"], model.CameraList.Items.Select(c => c.DirectIp));

        await model.Recorder.SyncFromRecorderCommand.ExecuteAsync(null);
        Assert.Equal([1, 2, 3], Channels(model));
        model.CameraList.FillDirectIpsCommand.Execute(null);
        Assert.Equal("2 telecamere compilate con gli indirizzi dell'NVR. Vale da «Salva».", model.CameraList.Info);
        Assert.Equal(["192.0.2.11", "192.0.2.12", "192.0.2.13"], model.CameraList.Items.Select(c => c.DirectIp));

        model.CameraList.ClearDirectIpsCommand.Execute(null);
        Assert.Equal("Tutti i canali tornano all'NVR. Vale da «Salva».", model.CameraList.Info);
        Assert.All(model.CameraList.Items, c => Assert.Equal("", c.DirectIp));

        // Riaprendo, gli indirizzi letti si dimenticano
        model.Load(config);
        model.CameraList.FillDirectIpsCommand.Execute(null);
        Assert.StartsWith("Indirizzi non ancora letti", model.CameraList.Info, StringComparison.Ordinal);
        Assert.Equal("192.0.2.13", config.Cameras[1].DirectIp);
    });

    [Fact]
    public void Un_IP_diretto_non_valido_si_corregge_con_Tutti_via_NVR()
    {
        var (_, model) = Open(Config());
        model.CameraList.Items[0].DirectIp = "rtsp://192.0.2.11";
        model.SaveCommand.Execute(null);
        Assert.NotEqual("", model.CameraList.Error);

        model.CameraList.ClearDirectIpsCommand.Execute(null);
        Assert.Equal("", model.CameraList.Error);
    }
}
