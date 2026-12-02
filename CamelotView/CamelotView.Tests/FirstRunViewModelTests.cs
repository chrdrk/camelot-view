using System.IO;
using System.Text.Json;
using CamelotView.Models;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// La configurazione iniziale senza finestra: il modello con la sessione vera verso il finto
/// registratore (<see cref="FakeNvrWeb"/>: 4 canali, telecamere sull'1 «Ingresso» e sul 2
/// «Cortile»), verifica del video e ricerca in rete finte. Le prove girano su un thread solo,
/// come sull'interfaccia (<see cref="UiThread"/>).
/// </summary>
public class FirstRunViewModelTests
{
    private const string Video = "Video del canale: finto.";

    /// <summary>Le dipendenze finte: ricordano le chiamate.</summary>
    private sealed class Fakes
    {
        public FakeNvrWeb Recorder { get; } = new();
        public List<AppConfig> Opened { get; } = [];
        public List<(AppConfig Target, int Channel)> VideoChecks { get; } = [];
        public Exception? VideoFailure { get; set; }
        public Func<DiscoveryProgress, CancellationToken, Task> Scan { get; set; } = (_, _) => Task.CompletedTask;

        public FirstRunEffects Effects() => new(
            config => { Opened.Add(config); return Recorder.Open(config); },
            (target, channel, _) =>
            {
                VideoChecks.Add((target, channel));
                return VideoFailure != null ? Task.FromException<string>(VideoFailure) : Task.FromResult(Video);
            },
            (progress, token) => Scan(progress, token));
    }

    /// <summary>Una configurazione come quella di serie: indirizzo vuoto, porte 554 e 80, quattro telecamere.</summary>
    private static AppConfig Config()
    {
        var config = new AppConfig();
        for (int i = 1; i <= 4; i++)
            config.Cameras.Add(new CameraConfig { Channel = i, Name = $"Camera {i}", Position = i - 1 });
        return config;
    }

    private static (Fakes Fakes, FirstRunViewModel Model, AppConfig Config) Open(AppConfig? config = null)
    {
        config ??= Config();
        var fakes = new Fakes();
        return (fakes, new FirstRunViewModel(config, fakes.Effects()), config);
    }

    /// <summary>I campi di un registratore di prova raggiungibile.</summary>
    private static void FillRecorder(FirstRunViewModel model)
    {
        model.Ip = " 192.0.2.10 ";
        model.User = " admin ";
        model.Password = "prova";
    }

    /// <summary>«Salva e inizia»: true se ha chiesto la chiusura con salvataggio.</summary>
    private static bool Start(FirstRunViewModel model)
    {
        var closed = new List<bool>();
        model.CloseRequested += (_, e) => closed.Add(e.Saved);
        model.StartCommand.Execute(null);
        return closed.SequenceEqual([true]);
    }

    private static (int Channel, string Name, string RecorderName, int Position, bool Enabled)[] Cameras(AppConfig config) =>
        [.. config.Cameras.Select(c => (c.Channel, c.Name, c.RecorderName, c.Position, c.Enabled))];

    // ------------------------------------------------------------------ Apertura e marca / modello

    [Fact]
    public void All_apertura_i_campi_vengono_dalla_configurazione_e_il_modello_è_il_primo()
    {
        var config = Config();
        config.Nvr.Username = "operatore";
        config.Nvr.Password = "segreta";
        config.Nvr.HttpPort = 8080;
        var (_, model, _) = Open(config);

        Assert.Equal(("", "554", "8080", "operatore", "segreta", "4"),
            (model.Ip, model.RtspPort, model.HttpPort, model.User, model.Password, model.CameraCount));
        Assert.Same(model.Presets[0], model.SelectedPreset);
        Assert.Equal(model.Presets[0].Notes, model.PresetNotes);
        Assert.False(model.HasScanned);
        Assert.Equal("", model.TestResult.Text);
    }

    [Fact]
    public void All_apertura_la_porta_salvata_resta_anche_se_diversa_da_quella_del_modello()
    {
        // Il primo modello non deve sostituirla con la sua (554)
        var config = Config();
        config.Nvr.Port = 8554;
        var (_, model, _) = Open(config);

        Assert.Equal("8554", model.RtspPort);

        // Non è la porta di un modello: cambiando modello resta
        model.SelectedPreset = model.Presets.Single(p => p.DefaultRtspPort == 88);
        Assert.Equal("8554", model.RtspPort);
    }

    [Fact]
    public void Cambiando_modello_la_porta_cambia_solo_se_era_quella_proposta()
    {
        var (_, model, _) = Open();
        var foscam = model.Presets.Single(p => p.DefaultRtspPort == 88);
        var hikvision = model.Presets[1];

        model.SelectedPreset = foscam;
        Assert.Equal(("88", foscam.Notes), (model.RtspPort, model.PresetNotes));

        model.SelectedPreset = hikvision;
        Assert.Equal("554", model.RtspPort);

        // Scritta a mano: resta
        model.RtspPort = "8554";
        model.SelectedPreset = foscam;
        Assert.Equal("8554", model.RtspPort);

        // Non valida: resta com'è
        model.RtspPort = "x";
        model.SelectedPreset = hikvision;
        Assert.Equal("x", model.RtspPort);

        // Una selezione vuota non cancella il modello scelto
        model.SelectedPreset = null;
        Assert.Equal(hikvision.Notes, model.PresetNotes);
    }

    // ------------------------------------------------------------------ Prova di connessione

    [Fact]
    public void Prova_senza_indirizzo_lo_dice_e_non_apre_connessioni() => UiThread.Run(async () =>
    {
        var (fakes, model, _) = Open();
        model.Ip = "   ";

        await model.TestConnectionCommand.ExecuteAsync(null);

        Assert.Equal(("Inserire un indirizzo IP", true), (model.TestResult.Text, model.TestResult.IsError));
        Assert.Equal(0, fakes.Recorder.SessionsOpened);
        Assert.Empty(fakes.VideoChecks);
    });

    [Fact]
    public void Prova_riuscita_con_un_solo_accesso_dice_quanti_canali_su_quanti_e_compila_il_numero() => UiThread.Run(async () =>
    {
        var (fakes, model, _) = Open();
        FillRecorder(model);
        var login = fakes.Recorder.HoldNext("frmUserLogin");

        var run = model.TestConnectionCommand.ExecuteAsync(null);
        await login.Reached.Task;
        Assert.Equal(("Test in corso...", false, false), (model.TestResult.Text, model.TestResult.IsError, model.TestResult.IsSuccess));
        Assert.False(model.TestConnectionCommand.CanExecute(null));
        login.Release.SetResult();
        await run;

        var result = model.TestResult;
        Assert.True(result.IsSuccess);
        Assert.StartsWith("Connesso (", result.Text, StringComparison.Ordinal);
        Assert.EndsWith(" — verranno configurati 2 canali (su 4)" + Environment.NewLine + Video, result.Text, StringComparison.Ordinal);
        Assert.Equal("2", model.CameraCount);
        Assert.True(model.TestConnectionCommand.CanExecute(null));

        Assert.Equal((1, 1), (fakes.Recorder.SessionsOpened, fakes.Recorder.SessionsClosed));
        Assert.Single(fakes.Recorder.Calls, c => c == "frmUserLogin");
        var (target, channel) = Assert.Single(fakes.VideoChecks);
        Assert.Equal(1, channel);
        Assert.Equal(("192.0.2.10", 554, 80, "admin", "prova"),
            (target.Nvr.Ip, target.Nvr.Port, target.Nvr.HttpPort, target.Nvr.Username, target.Nvr.Password));
        Assert.Equal(model.Presets[0].MainTemplate, target.RtspUrlTemplate);
    });

    [Fact]
    public void Prova_con_tutti_i_canali_usati_non_dice_su_quanti() => UiThread.Run(async () =>
    {
        var (fakes, model, _) = Open();
        FillRecorder(model);
        fakes.Recorder.Answer("frmNetDevCFG", null);            // non si sa quali canali sono usati: tutti

        await model.TestConnectionCommand.ExecuteAsync(null);

        Assert.EndsWith(" — verranno configurati 4 canali" + Environment.NewLine + Video, model.TestResult.Text, StringComparison.Ordinal);
        Assert.Equal("4", model.CameraCount);
    });

    [Fact]
    public void Prova_con_le_porte_non_valide_usa_quelle_di_serie() => UiThread.Run(async () =>
    {
        var (fakes, model, _) = Open();
        FillRecorder(model);
        model.RtspPort = "x";
        model.HttpPort = "70000";

        await model.TestConnectionCommand.ExecuteAsync(null);

        Assert.Equal(80, Assert.Single(fakes.Opened).Nvr.HttpPort);
        var (target, _) = Assert.Single(fakes.VideoChecks);
        Assert.Equal((554, 80), (target.Nvr.Port, target.Nvr.HttpPort));
    });

    [Fact]
    public void Prova_con_l_accesso_rifiutato_dice_perché_e_prova_lo_stesso_il_video() => UiThread.Run(async () =>
    {
        var (fakes, model, _) = Open();
        FillRecorder(model);
        fakes.Recorder.Answer("frmUserLogin", null);            // come i registratori senza questa interfaccia

        await model.TestConnectionCommand.ExecuteAsync(null);

        Assert.True(model.TestResult.IsError);
        Assert.StartsWith("Questo registratore non ha l'interfaccia web", model.TestResult.Text, StringComparison.Ordinal);
        Assert.EndsWith(Environment.NewLine + Video, model.TestResult.Text, StringComparison.Ordinal);
        Assert.Equal("4", model.CameraCount);
        Assert.Equal((1, 1), (fakes.Recorder.SessionsOpened, fakes.Recorder.SessionsClosed));
    });

    [Fact]
    public void Una_prova_fallita_dopo_una_riuscita_non_lascia_l_elenco_vecchio() => UiThread.Run(async () =>
    {
        var (fakes, model, config) = Open();
        FillRecorder(model);
        await model.TestConnectionCommand.ExecuteAsync(null);
        Assert.Equal("2", model.CameraCount);

        // Altro indirizzo, che non ha l'interfaccia web: la prova fallisce senza eccezioni
        model.Ip = "192.0.2.20";
        fakes.Recorder.Answer("frmUserLogin", null);
        await model.TestConnectionCommand.ExecuteAsync(null);
        Assert.True(model.TestResult.IsError);
        Assert.Equal(1, fakes.VideoChecks[^1].Channel);         // il video si prova sul canale 1, non sul primo letto prima

        Assert.True(Start(model));
        Assert.Equal([(1, "Camera 1", "", 0, true), (2, "Camera 2", "", 1, true)], Cameras(config));
    });

    [Fact]
    public void Un_errore_di_rete_durante_la_prova_finisce_nell_esito_e_dimentica_i_canali() => UiThread.Run(async () =>
    {
        var (fakes, model, config) = Open();
        FillRecorder(model);
        fakes.VideoFailure = new IOException("collegamento caduto");

        await model.TestConnectionCommand.ExecuteAsync(null);

        Assert.Equal(("Errore: collegamento caduto", true), (model.TestResult.Text, model.TestResult.IsError));
        Assert.Equal(1, fakes.Recorder.SessionsClosed);
        Assert.True(model.TestConnectionCommand.CanExecute(null));

        // Il numero compilato dalla prova resta, l'elenco letto no: si salvano telecamere numerate
        Assert.True(Start(model));
        Assert.Equal(["Camera 1", "Camera 2"], config.Cameras.Select(c => c.Name));
    });

    // ------------------------------------------------------------------ Quali telecamere vengono salvate

    [Fact]
    public void Dopo_una_prova_riuscita_si_salvano_le_telecamere_del_registratore_con_i_loro_nomi() => UiThread.Run(async () =>
    {
        var (_, model, config) = Open();
        FillRecorder(model);
        await model.TestConnectionCommand.ExecuteAsync(null);

        Assert.True(Start(model));

        Assert.Equal([(1, "Ingresso", "Ingresso", 0, true), (2, "Cortile", "Cortile", 1, true)], Cameras(config));
        Assert.Equal(1, config.Layout.FocusCamera);
    });

    [Fact]
    public void Con_un_numero_non_valido_dopo_la_prova_vale_l_elenco_del_registratore() => UiThread.Run(async () =>
    {
        var (_, model, config) = Open();
        FillRecorder(model);
        await model.TestConnectionCommand.ExecuteAsync(null);
        model.CameraCount = "tante";

        Assert.True(Start(model));

        Assert.Equal(["Ingresso", "Cortile"], config.Cameras.Select(c => c.Name));
    });

    [Fact]
    public void Un_numero_cambiato_a_mano_dopo_la_prova_vince_sull_elenco() => UiThread.Run(async () =>
    {
        var (_, model, config) = Open();
        FillRecorder(model);
        await model.TestConnectionCommand.ExecuteAsync(null);
        model.CameraCount = " 3 ";

        Assert.True(Start(model));

        Assert.Equal([(1, "Camera 1", "", 0, true), (2, "Camera 2", "", 1, true), (3, "Camera 3", "", 2, true)], Cameras(config));
    });

    [Fact]
    public void Le_telecamere_del_registratore_si_salvano_anche_se_non_partono_dal_canale_1() => UiThread.Run(async () =>
    {
        var (fakes, model, config) = Open();
        FillRecorder(model);
        fakes.Recorder.Answer("frmNetDevCFG",
            """{"Result":0,"Data":{"NetChannelList":[{"IP":""},{"IP":"192.0.2.12"},{"IP":""},{"IP":"192.0.2.14"}]}}""");

        await model.TestConnectionCommand.ExecuteAsync(null);
        Assert.Equal(2, Assert.Single(fakes.VideoChecks).Channel);
        Assert.True(Start(model));

        // Il canale 4 non ha un nome sul registratore: resta quello di serie, senza ricordo
        Assert.Equal([(2, "Cortile", "Cortile", 0, true), (4, "Camera 4", "", 1, true)], Cameras(config));
        Assert.Equal(2, config.Layout.FocusCamera);
    });

    [Fact]
    public void Senza_prova_si_salva_il_numero_scritto_a_mano()
    {
        var (_, model, config) = Open();
        model.Ip = "192.0.2.10";
        model.CameraCount = "6";

        Assert.True(Start(model));

        Assert.Equal(Enumerable.Range(1, 6), config.Cameras.Select(c => c.Channel));
        Assert.All(config.Cameras, c => Assert.Equal(($"Camera {c.Channel}", "", true, c.Channel - 1), (c.Name, c.RecorderName, c.Enabled, c.Position)));
        Assert.Equal(1, config.Layout.FocusCamera);
    }

    [Theory]
    [InlineData("4")]          // uguale a quelle che ci sono
    [InlineData("0")]
    [InlineData("65")]
    [InlineData("")]
    [InlineData("quattro")]
    public void Senza_prova_un_numero_uguale_o_non_valido_lascia_l_elenco_com_è(string typed)
    {
        var config = Config();
        config.Cameras[2].Name = "Garage";
        config.Layout.FocusCamera = 3;
        var (_, model, _) = Open(config);
        model.Ip = "192.0.2.10";
        model.CameraCount = typed;

        Assert.True(Start(model));

        Assert.Equal(["Camera 1", "Camera 2", "Garage", "Camera 4"], config.Cameras.Select(c => c.Name));
        Assert.Equal(3, config.Layout.FocusCamera);
    }

    [Fact]
    public void Il_massimo_a_mano_è_64_telecamere()
    {
        var (_, model, config) = Open();
        model.Ip = "192.0.2.10";
        model.CameraCount = FirstRunViewModel.MaxCameras.ToString(System.Globalization.CultureInfo.InvariantCulture);

        Assert.True(Start(model));

        Assert.Equal(64, config.Cameras.Count);
    }

    // ------------------------------------------------------------------ Salvataggio e chiusura

    [Fact]
    public void Salva_e_inizia_scrive_indirizzo_porte_credenziali_e_modelli_di_indirizzo()
    {
        var config = Config();
        config.Nvr.HttpPort = 8080;
        var (_, model, _) = Open(config);
        FillRecorder(model);
        model.SelectedPreset = model.Presets[1];
        model.RtspPort = " 8554 ";

        Assert.True(Start(model));

        Assert.Equal(("192.0.2.10", 8554, 8080, "admin", "prova"),
            (config.Nvr.Ip, config.Nvr.Port, config.Nvr.HttpPort, config.Nvr.Username, config.Nvr.Password));
        Assert.Equal((model.Presets[1].MainTemplate, model.Presets[1].SubTemplate), (config.RtspUrlTemplate, config.RtspUrlTemplateSub));
    }

    [Fact]
    public void Salva_e_inizia_con_porte_non_valide_tiene_quelle_di_prima()
    {
        var config = Config();
        config.Nvr.HttpPort = 8080;
        var (_, model, _) = Open(config);
        model.Ip = "192.0.2.10";
        model.RtspPort = "0";
        model.HttpPort = "porta";

        Assert.True(Start(model));

        Assert.Equal((554, 8080), (config.Nvr.Port, config.Nvr.HttpPort));
    }

    [Fact]
    public void Salva_e_inizia_senza_indirizzo_avvisa_non_chiude_e_non_scrive_niente()
    {
        var (_, model, config) = Open();
        var before = JsonSerializer.Serialize(config);
        var missing = 0;
        model.AddressMissing += (_, _) => missing++;
        model.Ip = "  ";
        model.CameraCount = "6";

        Assert.False(Start(model));

        Assert.Equal(1, missing);
        Assert.Equal(before, JsonSerializer.Serialize(config));
    }

    [Fact]
    public void Configura_più_tardi_chiude_senza_salvare_e_non_tocca_la_configurazione()
    {
        var (_, model, config) = Open();
        var before = JsonSerializer.Serialize(config);
        FillRecorder(model);
        model.CameraCount = "6";
        var closed = new List<bool>();
        model.CloseRequested += (_, e) => closed.Add(e.Saved);

        model.SkipCommand.Execute(null);

        Assert.Equal([false], closed);
        Assert.Equal(before, JsonSerializer.Serialize(config));
    }

    // ------------------------------------------------------------------ Ricerca in rete

    [Fact]
    public void La_ricerca_porta_sul_thread_dell_interfaccia_gli_indirizzi_trovati_dai_thread_del_pool() => UiThread.Run(async () =>
    {
        var (fakes, model, _) = Open();
        var uiThread = Environment.CurrentManagedThreadId;
        var addedOn = new List<int>();
        model.Devices.CollectionChanged += (_, _) => addedOn.Add(Environment.CurrentManagedThreadId);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fakes.Scan = (progress, _) => Task.Run(async () =>
        {
            progress.Status.Report("Scansione 192.0.2.0/24...");
            progress.DeviceFound.Report("192.0.2.21");
            progress.Percent.Report(40);
            reached.SetResult();
            await release.Task;
            progress.DeviceFound.Report("192.0.2.22");
            progress.Status.Report("Scansione completata");
            progress.Percent.Report(100);
        });

        var scan = model.ScanCommand.ExecuteAsync(null);
        await reached.Task;
        await Task.Yield();                                     // le notizie in coda arrivano a questo thread
        Assert.True(model.IsScanning);
        Assert.True(model.HasScanned);
        Assert.False(model.ScanCommand.CanExecute(null));
        release.SetResult();
        await scan;

        Assert.Equal(["192.0.2.21", "192.0.2.22"], model.Devices);
        Assert.All(addedOn, id => Assert.Equal(uiThread, id));
        Assert.Equal(("Scansione completata", 100, false), (model.ScanStatus, model.ScanPercent, model.IsScanning));
        Assert.True(model.ScanCommand.CanExecute(null));

        model.SelectedDevice = "192.0.2.22";
        Assert.Equal("192.0.2.22", model.Ip);

        // Una nuova ricerca riparte da un elenco vuoto
        fakes.Scan = (_, _) => Task.CompletedTask;
        await model.ScanCommand.ExecuteAsync(null);
        Assert.Empty(model.Devices);
        Assert.Equal(0, model.ScanPercent);
    });

    [Fact]
    public void Chiudendo_la_finestra_la_ricerca_si_annulla_senza_errori() => UiThread.Run(async () =>
    {
        var (fakes, model, _) = Open();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken seen = default;
        fakes.Scan = async (_, token) =>
        {
            seen = token;
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
        };

        var scan = model.ScanCommand.ExecuteAsync(null);
        await started.Task;
        model.Dispose();
        await scan;

        Assert.True(seen.IsCancellationRequested);
        Assert.False(model.IsScanning);
    });
}
