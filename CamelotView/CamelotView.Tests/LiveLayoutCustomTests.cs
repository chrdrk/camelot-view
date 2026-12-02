using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// La disposizione del dal vivo, terza parte: le personalizzate (scelta, avvio, scambi salvati
/// nella personalizzata, vista singola e ritorno, fotografie), la barra e le scorciatoie, il
/// ritorno dalla pagina «Disposizioni».
/// </summary>
public class LiveLayoutCustomTests
{
    private int _saves;

    private static AppConfig Config(string current = "grid") => WithCustom(LiveLayoutViewModelTests.Config(current));

    /// <summary>Le quattro telecamere di prova e una personalizzata 1 grande + 5 con CH3 grande, CH1 e CH2 piccole.</summary>
    internal static AppConfig WithCustom(AppConfig config)
    {
        config.CustomLayouts.Add(new CustomLayout { Id = "k1", Name = "Cortile grande", Shape = "1+5", Channels = [3, 1, 2] });
        return config;
    }

    private LiveLayoutViewModel Model(AppConfig config) => new(config, () => _saves++);

    // ------------------------------------------------------------------ scelta e avvio

    [Fact]
    public void Una_personalizzata_scelta_dalla_barra_va_a_video_con_i_suoi_posti_e_si_riapre_all_avvio()
    {
        var config = Config();
        var model = Model(config);

        var outcome = model.ChooseEntry("custom:k1");

        Assert.Equal(LayoutOutcome.Redrawn(), outcome);
        Assert.Equal("k1", model.ActiveCustomId);
        Assert.Equal("custom:k1", model.ActiveKey);
        Assert.Equal("custom:k1", config.Layout.Current);
        Assert.Equal([3, 1, 2, null, null, null], model.BuildDefinition().Cells.Select(c => c.CameraChannel));
        Assert.Equal("Cortile grande", model.BuildDefinition().Name);
        Assert.False(model.HasMainCamera);
        Assert.False(model.IsSingleView);
        Assert.Equal("Personalizzata", model.LogName);
        Assert.Equal(1, _saves);

        var restarted = Model(config);
        Assert.Equal("k1", restarted.ActiveCustomId);
        Assert.Equal("custom:k1", restarted.ActiveKey);
    }

    [Fact]
    public void La_personalizzata_già_a_video_non_cambia_niente()
    {
        var model = Model(Config("custom:k1"));
        _saves = 0;

        Assert.Same(LayoutOutcome.Unchanged, model.ChooseEntry("custom:k1"));
        Assert.Same(LayoutOutcome.Unchanged, model.ChooseCustom("k1"));
        Assert.Same(LayoutOutcome.Unchanged, model.ChooseCustom("sparita"));
        Assert.Same(LayoutOutcome.Unchanged, model.ChooseEntry("custom:sparita"));
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void All_avvio_una_personalizzata_che_non_c_è_più_lascia_la_griglia()
    {
        var model = Model(Config("custom:sparita"));

        Assert.Null(model.ActiveCustomId);
        Assert.Equal(LayoutType.Grid, model.Layout);
        Assert.Equal(4, model.BuildDefinition().Cells.Count);
    }

    [Fact]
    public void Da_una_personalizzata_un_automatica_torna_a_video()
    {
        var config = Config("custom:k1");
        var model = Model(config);

        Assert.Equal(LayoutOutcome.Redrawn(), model.ChooseEntry("grid"));

        Assert.Null(model.ActiveCustomId);
        Assert.Equal("grid", config.Layout.Current);
        Assert.Equal("grid", model.ActiveKey);
        Assert.Equal("Grid", model.LogName);
    }

    [Fact]
    public void Una_fotografia_si_sceglie_dalla_barra_per_chiave()
    {
        var config = Config();
        var model = Model(config);
        model.ChooseLayout(LayoutType.Wide);
        model.SavePreset("Larga");
        model.ChooseLayout(LayoutType.Grid);

        Assert.Equal(LayoutOutcome.Redrawn("Disposizione «Larga» applicata"), model.ChooseEntry("preset:larga"));
        Assert.Equal("preset:Larga", model.ActiveKey);
        Assert.Same(LayoutOutcome.Unchanged, model.ChooseEntry("preset:Larga"));
    }

    [Fact]
    public void Una_chiave_sconosciuta_non_cambia_niente()
    {
        Assert.Same(LayoutOutcome.Unchanged, Model(Config()).ChooseEntry("sconosciuta"));
    }

    [Fact]
    public void Le_scorciatoie_scelgono_le_disposizioni_della_barra_nell_ordine()
    {
        var config = Config();
        config.LayoutBar = ["custom:k1", "focus"];
        var model = Model(config);

        Assert.Equal(["custom:k1", "focus"], model.BarEntries.Select(e => e.Key));
        Assert.Equal(["grid", "wide", "fullscreen"], model.OtherEntries.Select(e => e.Key));

        model.ChooseShortcut(1);
        Assert.Equal("custom:k1", model.ActiveKey);
        model.ChooseShortcut(2);
        Assert.Equal("focus", model.ActiveKey);
        Assert.Same(LayoutOutcome.Unchanged, model.ChooseShortcut(3));
        Assert.Same(LayoutOutcome.Unchanged, model.ChooseShortcut(0));
        Assert.Equal("focus", model.ActiveKey);
    }

    // ------------------------------------------------------------------ scambi

    [Fact]
    public void In_una_personalizzata_due_posti_uguali_si_scambiano_spostando_solo_i_riquadri()
    {
        var config = Config("custom:k1");
        var model = Model(config);

        var outcome = model.Exchange(1, 2);

        Assert.Equal(new LayoutOutcome(true, LayoutRedraw.SwapTiles, "Scambiate: Ingresso <-> Cortile", 1, 2), outcome);
        Assert.Equal([3, 2, 1, null, null, null], config.CustomLayouts[0].Channels);
        Assert.Equal(1, _saves);
        // Le posizioni delle automatiche non si toccano
        Assert.Equal([0, 1, 2, 3], config.Cameras.Select(c => c.Position));
    }

    [Fact]
    public void In_una_personalizzata_scambiare_con_il_posto_grande_ridisegna()
    {
        var config = Config("custom:k1");
        var model = Model(config);

        Assert.Equal(LayoutOutcome.Redrawn("Scambiate: Ingresso <-> Garage"), model.Exchange(1, 3));
        Assert.Equal([1, 3, 2, null, null, null], config.CustomLayouts[0].Channels);
    }

    [Fact]
    public void Con_una_telecamera_che_non_c_è_quella_prende_il_posto()
    {
        var config = Config("custom:k1");
        var model = Model(config);

        Assert.Equal(LayoutOutcome.Redrawn("Scambiate: Cortile <-> Retro"), model.Exchange(2, 4));
        Assert.Equal([3, 1, 4, null, null, null], config.CustomLayouts[0].Channels);
    }

    [Fact]
    public void In_una_personalizzata_uno_scambio_impossibile_o_bloccato_non_cambia_niente()
    {
        var config = Config("custom:k1");
        var model = Model(config);

        Assert.Same(LayoutOutcome.Unchanged, model.Exchange(4, 1));     // CH4 non è a video
        Assert.Same(LayoutOutcome.Unchanged, model.Exchange(1, 1));
        Assert.Same(LayoutOutcome.Unchanged, model.Exchange(1, 9));
        model.SetLocked(true);
        _saves = 0;
        Assert.Same(LayoutOutcome.Unchanged, model.Exchange(1, 2));
        Assert.Equal([3, 1, 2], config.CustomLayouts[0].Channels);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void In_una_personalizzata_si_scambia_con_tutte_le_telecamere_anche_nascoste()
    {
        var config = Config();
        config.Cameras[3].Enabled = false;
        var model = Model(config);

        Assert.Equal([1, 2, 3], model.SwapCandidates.Select(c => c.Channel));
        model.ChooseCustom("k1");
        Assert.Equal([1, 2, 3, 4], model.SwapCandidates.Select(c => c.Channel));
    }

    // ------------------------------------------------------------------ vista singola

    [Fact]
    public void Dalla_personalizzata_il_doppio_clic_ingrandisce_e_il_secondo_ci_torna()
    {
        var config = Config("custom:k1");
        var model = Model(config);

        model.ToggleSingleView(2);
        Assert.True(model.IsSingleView);
        Assert.Null(model.ActiveCustomId);
        Assert.Equal("custom:k1", config.Layout.ReturnLayout);
        Assert.Equal("custom:k1", config.Layout.Current);           // all'avvio si riapre quella
        Assert.Equal([2], model.BuildDefinition().Cells.Select(c => c.CameraChannel));

        model.ToggleSingleView(2);

        Assert.Equal("k1", model.ActiveCustomId);
        Assert.Equal("custom:k1", config.Layout.Current);
        Assert.Null(config.Layout.ReturnLayout);
        Assert.False(model.IsSingleView);
    }

    [Fact]
    public void Dalla_personalizzata_il_pulsante_Singola_ricorda_e_il_doppio_clic_ci_torna()
    {
        var config = Config("custom:k1");
        var model = Model(config);

        model.ChooseEntry("fullscreen");
        Assert.Equal("custom:k1", config.Layout.ReturnLayout);
        Assert.Equal("fullscreen", config.Layout.Current);

        model.ToggleSingleView(1);
        Assert.Equal("custom:k1", model.ActiveKey);
    }

    [Fact]
    public void Una_personalizzata_eliminata_mentre_si_era_nella_vista_singola_lascia_la_griglia()
    {
        var config = Config("custom:k1");
        var model = Model(config);
        model.ToggleSingleView(2);
        LayoutCatalog.Remove(config, "custom:k1");

        model.ToggleSingleView(2);

        Assert.Null(model.ActiveCustomId);
        Assert.Equal(LayoutType.Grid, model.Layout);
        Assert.Equal("grid", config.Layout.Current);
    }

    [Fact]
    public void Chiuso_in_vista_singola_da_una_personalizzata_riparte_dalla_personalizzata()
    {
        var config = Config("custom:k1");
        Model(config).ToggleSingleView(2);

        var restarted = Model(config);

        Assert.Equal("k1", restarted.ActiveCustomId);
        Assert.Null(config.Layout.ReturnLayout);
    }

    // ------------------------------------------------------------------ fotografie di una personalizzata

    [Fact]
    public void La_fotografia_di_una_personalizzata_la_rimette_a_video()
    {
        var config = Config("custom:k1");
        var model = Model(config);
        model.SavePreset("Con il cortile");
        Assert.Equal("custom:k1", config.LayoutPresets[0].LayoutType);
        model.ChooseEntry("wide");

        Assert.Equal(LayoutOutcome.Redrawn("Disposizione «Con il cortile» applicata"), model.SelectPreset("Con il cortile"));

        Assert.Equal("k1", model.ActiveCustomId);
        Assert.Equal("custom:k1", config.Layout.Current);
        Assert.Equal("preset:Con il cortile", model.ActiveKey);
    }

    [Fact]
    public void Tornando_dalla_vista_singola_si_riseleziona_la_fotografia_della_personalizzata()
    {
        var model = Model(Config("custom:k1"));
        model.SavePreset("Con il cortile");
        model.ToggleSingleView(3);
        Assert.Null(model.ActivePresetName);

        model.ToggleSingleView(3);

        Assert.Equal("Con il cortile", model.ActivePresetName);
    }

    [Fact]
    public void La_personalizzata_della_fotografia_a_video_scelta_dalla_barra_toglie_la_selezione()
    {
        var model = Model(Config("custom:k1"));
        model.SavePreset("Con il cortile");

        Assert.Equal(LayoutOutcome.Redrawn(), model.ChooseEntry("custom:k1"));
        Assert.Null(model.ActivePresetName);
        Assert.Equal("custom:k1", model.ActiveKey);
    }

    [Fact]
    public void Una_fotografia_di_una_personalizzata_eliminata_ripiega_sulla_griglia()
    {
        var config = Config();
        config.LayoutPresets.Add(new LayoutPreset { Name = "Vecchia", LayoutType = "custom:sparita" });
        var model = Model(config);
        model.ChooseEntry("wide");

        model.SelectPreset("Vecchia");

        Assert.Null(model.ActiveCustomId);
        Assert.Equal(LayoutType.Grid, model.Layout);
    }

    // ------------------------------------------------------------------ ritorno dalla pagina «Disposizioni»

    [Fact]
    public void Tornando_al_dal_vivo_la_personalizzata_eliminata_lascia_la_griglia_e_si_salva()
    {
        var config = Config("custom:k1");
        var model = Model(config);
        LayoutCatalog.Remove(config, "custom:k1");
        _saves = 0;

        Assert.Equal(LayoutOutcome.Redrawn(), model.EnterLive());

        Assert.Null(model.ActiveCustomId);
        Assert.Equal("grid", config.Layout.Current);
        Assert.Equal(1, _saves);
    }

    [Fact]
    public void Tornando_al_dal_vivo_la_personalizzata_modificata_si_ridisegna_con_i_posti_nuovi()
    {
        var config = Config("custom:k1");
        var model = Model(config);
        config.CustomLayouts[0].Shape = "2x2";
        config.CustomLayouts[0].Channels = [4, 3];
        _saves = 0;

        Assert.Equal(LayoutOutcome.Redrawn(), model.EnterLive());

        Assert.Equal([4, 3, null, null], model.BuildDefinition().Cells.Select(c => c.CameraChannel));
        Assert.Equal(0, _saves);
    }
}
