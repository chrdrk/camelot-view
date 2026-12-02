using CamelotView.Models;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// La disposizione del dal vivo: i modi di cambiarla (pulsante, doppio clic, ritorno dalla vista
/// singola) con i loro effetti diversi, il recupero all'avvio, e gli eventi dei controlli allineati
/// che non devono cambiare niente. Disposizioni con nome, blocco e scambi: LiveLayoutPresetsTests.
/// </summary>
public class LiveLayoutViewModelTests
{
    private int _saves;

    internal static AppConfig Config(string current = "grid", int focus = 1)
    {
        var config = new AppConfig
        {
            Cameras =
            [
                new CameraConfig { Channel = 1, Name = "Ingresso", Position = 0 },
                new CameraConfig { Channel = 2, Name = "Cortile", Position = 1 },
                new CameraConfig { Channel = 3, Name = "Garage", Position = 2 },
                new CameraConfig { Channel = 4, Name = "Retro", Position = 3 },
            ]
        };
        config.Layout.Current = current;
        config.Layout.FocusCamera = focus;
        return config;
    }

    private LiveLayoutViewModel Model(AppConfig config) => new(config, () => _saves++);

    // ------------------------------------------------------------------ avvio

    [Theory]
    [InlineData("grid", LayoutType.Grid)]
    [InlineData("3x3", LayoutType.Grid)]
    [InlineData("5x2", LayoutType.Wide)]
    [InlineData("WIDE", LayoutType.Wide)]
    [InlineData("focus", LayoutType.Focus)]
    [InlineData("fullscreen", LayoutType.Fullscreen)]
    [InlineData("sconosciuta", LayoutType.Grid)]
    public void All_avvio_la_disposizione_è_quella_salvata_anche_con_i_nomi_storici(string saved, LayoutType expected)
    {
        Assert.Equal(expected, Model(Config(saved)).Layout);
    }

    [Fact]
    public void All_avvio_valgono_il_blocco_salvato_e_nessuna_disposizione_con_nome()
    {
        var config = Config();
        config.Layout.Locked = true;

        var model = Model(config);

        Assert.True(model.IsLocked);
        Assert.Equal("🔓 Sblocca", model.LockButtonText);
        Assert.Null(model.ActivePresetName);
        Assert.Equal("grid", model.ActiveKey);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void Chiuso_in_vista_singola_dal_doppio_clic_riparte_dalla_disposizione_di_prima_con_la_sua_principale()
    {
        // Il doppio clic non tocca Layout.Current: resta «focus», con il ricordo della vista singola
        var config = Config("focus", focus: 3);
        config.Layout.ReturnLayout = "focus";
        config.Layout.ReturnFocusCamera = 2;

        var model = Model(config);

        Assert.Equal(LayoutType.Focus, model.Layout);
        Assert.Equal(2, config.Layout.FocusCamera);
        Assert.Null(config.Layout.ReturnLayout);
        Assert.Null(config.Layout.ReturnFocusCamera);
    }

    [Fact]
    public void Il_recupero_non_restituisce_una_principale_che_non_esiste_più()
    {
        var config = Config("grid", focus: 3);
        config.Layout.ReturnLayout = "grid";
        config.Layout.ReturnFocusCamera = 9;

        Model(config);

        Assert.Equal(3, config.Layout.FocusCamera);
        Assert.Null(config.Layout.ReturnLayout);
    }

    [Fact]
    public void Chiuso_nella_vista_singola_scelta_dal_pulsante_riparte_lì_e_tiene_il_ricordo()
    {
        var config = Config("fullscreen", focus: 3);
        config.Layout.ReturnLayout = "wide";
        config.Layout.ReturnFocusCamera = 2;

        var model = Model(config);

        Assert.Equal(LayoutType.Fullscreen, model.Layout);
        Assert.True(model.HasReturnLayout);
        Assert.Equal(3, config.Layout.FocusCamera);
    }

    [Fact]
    public void La_principale_nascosta_ripiega_sulla_prima_visibile_in_ordine_di_posizione()
    {
        var config = Config(focus: 1);
        config.Cameras[0].Enabled = false;
        config.Cameras[2].Position = 0;
        config.Cameras[1].Position = 2;
        var model = Model(config);

        model.ReviewFocusCamera();

        Assert.Equal(3, model.FocusCamera);
        Assert.Equal([3, 2, 4], model.FocusChoices.Select(c => c.Channel));
        Assert.Equal("CH3: Garage", model.FocusChoices[0].Label);
    }

    // ------------------------------------------------------------------ 1. pulsante

    [Fact]
    public void Il_pulsante_cambia_disposizione_la_salva_per_il_riavvio_e_dimentica_il_ritorno()
    {
        var config = Config("focus");
        config.Layout.ReturnLayout = "grid";     // ricordo rimasto da una vista singola scelta dal pulsante
        config.Layout.ReturnFocusCamera = 2;
        var model = Model(config);
        _saves = 0;

        var outcome = model.ChooseLayout(LayoutType.Wide);

        Assert.Equal(LayoutOutcome.Redrawn(), outcome);
        Assert.Equal(LayoutType.Wide, model.Layout);
        Assert.Equal("wide", config.Layout.Current);
        Assert.False(model.HasReturnLayout);
        Assert.Null(config.Layout.ReturnFocusCamera);
        Assert.Equal(1, _saves);
    }

    [Fact]
    public void Il_pulsante_della_vista_singola_ricorda_da_dove_si_viene()
    {
        var config = Config("focus", focus: 2);
        var model = Model(config);

        model.ChooseLayout(LayoutType.Fullscreen);

        Assert.Equal("fullscreen", config.Layout.Current);
        Assert.Equal("focus", config.Layout.ReturnLayout);
        Assert.Equal(2, config.Layout.ReturnFocusCamera);
    }

    [Fact]
    public void Il_pulsante_deseleziona_la_disposizione_con_nome()
    {
        var config = Config();
        var model = Model(config);
        model.SavePreset("Giorno");

        model.ChooseLayout(LayoutType.Focus);

        Assert.Null(model.ActivePresetName);
        Assert.Equal("focus", model.ActiveKey);
    }

    [Fact]
    public void Il_pulsante_della_disposizione_già_a_video_non_cambia_niente()
    {
        var model = Model(Config("wide"));
        _saves = 0;

        Assert.Same(LayoutOutcome.Unchanged, model.ChooseLayout(LayoutType.Wide));
        Assert.Equal(0, _saves);
    }

    // ------------------------------------------------------------------ elenco «Telecamera»

    [Fact]
    public void Cambiare_la_principale_ridisegna_solo_dove_si_vede_e_deseleziona()
    {
        var config = Config("focus", focus: 1);
        var model = Model(config);
        model.SavePreset("Giorno");
        _saves = 0;

        Assert.Equal(LayoutOutcome.Redrawn(), model.ChooseFocusCamera(3));
        Assert.Equal(3, config.Layout.FocusCamera);
        Assert.Null(model.ActivePresetName);
        Assert.Equal(1, _saves);

        model.ChooseLayout(LayoutType.Grid);
        Assert.Equal(LayoutOutcome.StateOnly(), model.ChooseFocusCamera(2));
        Assert.Same(LayoutOutcome.Unchanged, model.ChooseFocusCamera(2));
    }

    [Fact]
    public void Cambiare_la_principale_in_vista_singola_tiene_il_ricordo()
    {
        var config = Config("grid", focus: 1);
        var model = Model(config);
        model.ToggleSingleView(2);

        model.ChooseFocusCamera(3);

        Assert.Equal("grid", config.Layout.ReturnLayout);
        Assert.Equal(1, config.Layout.ReturnFocusCamera);
    }

    // ------------------------------------------------------------------ 2. doppio clic e 4. ritorno

    [Fact]
    public void Il_doppio_clic_ingrandisce_ricorda_e_non_tocca_la_disposizione_da_riaprire()
    {
        var config = Config("focus", focus: 1);
        var model = Model(config);
        _saves = 0;

        var outcome = model.ToggleSingleView(3);

        Assert.Equal(LayoutOutcome.Redrawn(), outcome);
        Assert.Equal(LayoutType.Fullscreen, model.Layout);
        Assert.Equal(3, config.Layout.FocusCamera);
        Assert.Equal("focus", config.Layout.Current);
        Assert.Equal("focus", config.Layout.ReturnLayout);
        Assert.Equal(1, config.Layout.ReturnFocusCamera);
        Assert.Equal(1, _saves);
    }

    [Fact]
    public void Il_doppio_clic_deseleziona_la_disposizione_con_nome_ma_la_ricorda()
    {
        var config = Config("focus", focus: 1);
        var model = Model(config);
        model.SavePreset("Giorno");

        model.ToggleSingleView(3);

        Assert.Null(model.ActivePresetName);
    }

    [Fact]
    public void Il_secondo_doppio_clic_torna_alla_disposizione_di_prima_con_la_sua_principale()
    {
        var config = Config("wide", focus: 2);
        var model = Model(config);
        model.ToggleSingleView(4);
        _saves = 0;

        var outcome = model.ToggleSingleView(4);

        Assert.Equal(LayoutOutcome.Redrawn(), outcome);
        Assert.Equal(LayoutType.Wide, model.Layout);
        Assert.Equal("wide", config.Layout.Current);
        Assert.Equal(2, config.Layout.FocusCamera);
        Assert.False(model.HasReturnLayout);
        Assert.Equal(1, _saves);
    }

    [Fact]
    public void Tornando_si_riseleziona_la_disposizione_con_nome_se_a_video_c_è_ancora_quella()
    {
        var config = Config("focus", focus: 2);
        var model = Model(config);
        model.SavePreset("Giorno");
        model.ToggleSingleView(3);

        model.ToggleSingleView(3);

        Assert.Equal("Giorno", model.ActivePresetName);
        Assert.Equal("preset:Giorno", model.ActiveKey);
    }

    [Fact]
    public void Tornando_non_si_riseleziona_la_disposizione_con_nome_se_nel_frattempo_è_cambiato_qualcosa()
    {
        var config = Config("focus", focus: 2);
        var model = Model(config);
        model.SavePreset("Giorno");
        model.ToggleSingleView(3);
        config.Cameras[3].Enabled = false;      // nascosta dalle impostazioni durante la vista singola

        model.ToggleSingleView(3);

        Assert.Null(model.ActivePresetName);
    }

    [Fact]
    public void La_principale_di_prima_nascosta_nel_frattempo_non_torna()
    {
        var config = Config("focus", focus: 2);
        var model = Model(config);
        model.ToggleSingleView(3);
        config.Cameras[1].Enabled = false;

        model.ToggleSingleView(3);

        Assert.Equal(LayoutType.Focus, model.Layout);
        Assert.Equal(3, config.Layout.FocusCamera);     // resta quella ingrandita, che è visibile
    }

    [Fact]
    public void Senza_ricordo_dalla_vista_singola_si_torna_alla_griglia()
    {
        // Programma avviato già in vista singola, senza ricordo
        var config = Config("fullscreen", focus: 3);
        var model = Model(config);

        model.ToggleSingleView(3);

        Assert.Equal(LayoutType.Grid, model.Layout);
        Assert.Equal("grid", config.Layout.Current);
        Assert.Equal(3, config.Layout.FocusCamera);
    }

    [Fact]
    public void Dopo_una_disposizione_scelta_a_mano_il_doppio_clic_ingrandisce_invece_di_tornare()
    {
        var config = Config("grid", focus: 1);
        var model = Model(config);
        model.ToggleSingleView(2);
        model.ChooseLayout(LayoutType.Focus);

        model.ToggleSingleView(4);

        Assert.Equal(LayoutType.Fullscreen, model.Layout);
        Assert.Equal("focus", config.Layout.ReturnLayout);
    }

    [Fact]
    public void Un_secondo_ingresso_in_vista_singola_non_sovrascrive_il_ricordo()
    {
        var config = Config("wide", focus: 1);
        var model = Model(config);
        model.ToggleSingleView(2);

        model.ChooseLayout(LayoutType.Fullscreen);     // già lì: nessun effetto
        model.ChooseFocusCamera(3);

        Assert.Equal("wide", config.Layout.ReturnLayout);
        Assert.Equal(1, config.Layout.ReturnFocusCamera);
    }

    [Fact]
    public void Tornando_da_una_vista_singola_richiamata_per_nome_l_elenco_torna_sul_segnaposto()
    {
        // Difetto del codice di prima: la disposizione con nome restava selezionata anche se a video
        // c'era la griglia
        var config = Config("grid", focus: 1);
        var model = Model(config);
        model.ChooseLayout(LayoutType.Fullscreen);
        model.SavePreset("Una sola");
        model.ChooseLayout(LayoutType.Grid);
        model.ToggleSingleView(2);
        model.SelectPreset("Una sola");
        Assert.Equal(LayoutType.Fullscreen, model.Layout);

        model.ToggleSingleView(1);

        Assert.Equal(LayoutType.Grid, model.Layout);
        Assert.Null(model.ActivePresetName);
    }

    // ------------------------------------------------------------------ al posto delle guardie

    [Fact]
    public void Gli_eventi_dei_controlli_allineati_dopo_un_doppio_clic_non_cambiano_niente()
    {
        // Dopo il doppio clic la finestra seleziona «Singola», la telecamera e il segnaposto:
        // i loro eventi tornano qui e non devono ridisegnare né toccare il ricordo
        var config = Config("focus", focus: 1);
        var model = Model(config);
        model.SavePreset("Giorno");
        model.ToggleSingleView(3);
        _saves = 0;

        Assert.Same(LayoutOutcome.Unchanged, model.ChooseLayout(LayoutType.Fullscreen));
        Assert.Same(LayoutOutcome.Unchanged, model.ChooseFocusCamera(3));
        Assert.Same(LayoutOutcome.Unchanged, model.SelectPreset(null));
        Assert.Same(LayoutOutcome.Unchanged, model.SetLocked(model.IsLocked));
        Assert.Equal(0, _saves);
        Assert.Equal("focus", config.Layout.Current);
        Assert.Equal("focus", config.Layout.ReturnLayout);

        // e il ritorno trova ancora la disposizione con nome da riselezionare
        model.ToggleSingleView(3);
        Assert.Equal("Giorno", model.ActivePresetName);
    }

    [Fact]
    public void Gli_eventi_dei_controlli_allineati_dopo_una_disposizione_con_nome_non_la_deselezionano()
    {
        var config = Config("grid", focus: 1);
        var model = Model(config);
        model.ChooseLayout(LayoutType.Focus);
        model.ChooseFocusCamera(2);
        model.SavePreset("Sera");
        model.ChooseLayout(LayoutType.Wide);

        model.SelectPreset("Sera");

        // La barra seleziona il pulsante della disposizione con nome: il suo evento non cambia niente
        Assert.Same(LayoutOutcome.Unchanged, model.ChooseEntry(model.ActiveKey));
        Assert.Same(LayoutOutcome.Unchanged, model.ChooseFocusCamera(2));
        Assert.Same(LayoutOutcome.Unchanged, model.SelectPreset("Sera"));
        Assert.Equal("Sera", model.ActivePresetName);

        // Il pulsante dell'automatica che le sta sotto, scelto dall'utente, la deseleziona senza ridisegnare
        Assert.Equal(LayoutOutcome.StateOnly(), model.ChooseLayout(LayoutType.Focus));
        Assert.Null(model.ActivePresetName);
        Assert.Equal("focus", model.ActiveKey);
    }

    [Fact]
    public void Il_modello_avvisa_dei_cambi_per_i_collegamenti_futuri()
    {
        var model = Model(Config("grid"));
        var changed = new List<string?>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        model.ChooseLayout(LayoutType.Focus);
        model.SetLocked(true);
        model.SavePreset("Giorno");

        Assert.Contains(nameof(LiveLayoutViewModel.Layout), changed);
        Assert.Contains(nameof(LiveLayoutViewModel.HasMainCamera), changed);
        Assert.Contains(nameof(LiveLayoutViewModel.LockButtonText), changed);
        Assert.Contains(nameof(LiveLayoutViewModel.ActivePresetName), changed);
    }
}
