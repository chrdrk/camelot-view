using CamelotView.Models;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// La disposizione del dal vivo, seconda parte: le disposizioni con nome (applicare, salvare con o
/// senza conferma, eliminare), il blocco, gli scambi fra riquadri, il ritorno dalle Impostazioni.
/// </summary>
public class LiveLayoutPresetsTests
{
    private int _saves;

    private static AppConfig Config(string current = "grid", int focus = 1) => LiveLayoutViewModelTests.Config(current, focus);

    private LiveLayoutViewModel Model(AppConfig config) => new(config, () => _saves++);

    // ------------------------------------------------------------------ 3. disposizione con nome

    [Fact]
    public void Una_disposizione_con_nome_si_applica_dimentica_il_ritorno_e_resta_selezionata()
    {
        var config = Config("grid", focus: 1);
        var model = Model(config);
        model.ChooseLayout(LayoutType.Focus);
        model.ChooseFocusCamera(4);
        config.Cameras[1].Enabled = false;
        model.SavePreset("Sera");
        config.Cameras[1].Enabled = true;
        model.ChooseLayout(LayoutType.Grid);
        model.ToggleSingleView(2);
        _saves = 0;

        var outcome = model.SelectPreset("Sera");

        Assert.Equal(LayoutOutcome.Redrawn("Disposizione «Sera» applicata"), outcome);
        Assert.Equal("Sera", model.ActivePresetName);
        Assert.Equal(LayoutType.Focus, model.Layout);
        Assert.Equal("focus", config.Layout.Current);
        Assert.Equal(4, config.Layout.FocusCamera);
        Assert.False(config.Cameras[1].Enabled);
        Assert.False(model.HasReturnLayout);
        Assert.Equal(1, _saves);
    }

    [Fact]
    public void Una_disposizione_con_la_principale_nascosta_ripiega_sulla_prima_visibile()
    {
        var config = Config("focus", focus: 2);
        var model = Model(config);
        config.Cameras[1].Enabled = false;
        model.SavePreset("Senza cortile");      // salvata con la principale nascosta

        model.SelectPreset(null);
        config.Cameras[1].Enabled = true;
        model.SelectPreset("Senza cortile");

        Assert.Equal(1, config.Layout.FocusCamera);
    }

    [Fact]
    public void La_disposizione_già_selezionata_e_il_segnaposto_ripetuto_non_cambiano_niente()
    {
        var model = Model(Config());
        model.SavePreset("Giorno");
        _saves = 0;

        Assert.Same(LayoutOutcome.Unchanged, model.SelectPreset("Giorno"));

        Assert.Equal(LayoutOutcome.StateOnly(), model.SelectPreset(null));
        Assert.Null(model.ActivePresetName);
        Assert.Same(LayoutOutcome.Unchanged, model.SelectPreset(null));
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void Una_disposizione_che_non_c_è_più_non_si_applica()
    {
        var model = Model(Config("wide"));

        var outcome = model.SelectPreset("Sparita");

        Assert.Equal(LayoutOutcome.StateOnly(), outcome);
        Assert.Null(model.ActivePresetName);
        Assert.Equal(LayoutType.Wide, model.Layout);
    }

    [Fact]
    public void Salvare_un_nome_nuovo_lo_seleziona_senza_chiedere()
    {
        var config = Config("focus", focus: 3);
        var model = Model(config);

        var plan = model.PlanPresetSave("  Notte ");
        Assert.Equal(new PresetSavePlan("Notte", null), plan);

        var outcome = model.SavePreset(plan!.Name);

        Assert.Equal(LayoutOutcome.StateOnly("Disposizione «Notte» salvata"), outcome);
        Assert.Equal("Notte", model.ActivePresetName);
        Assert.Equal(["Notte"], config.LayoutPresets.Select(p => p.Name));
        Assert.Equal(("focus", 3), (config.LayoutPresets[0].LayoutType, config.LayoutPresets[0].FocusCamera));
    }

    [Fact]
    public void Salvare_con_il_nome_di_un_altra_disposizione_chiede_conferma_quella_selezionata_no()
    {
        var model = Model(Config());
        model.SavePreset("Giorno");
        model.SavePreset("Notte");                       // selezionata: Notte

        Assert.Equal(new PresetSavePlan("giorno", "Giorno"), model.PlanPresetSave("giorno"));
        Assert.Equal(new PresetSavePlan("NOTTE", null), model.PlanPresetSave("NOTTE"));
        Assert.Null(model.PlanPresetSave("   "));
        Assert.Null(model.PlanPresetSave(null));
        Assert.Equal("Notte", model.SuggestedPresetName);
    }

    [Fact]
    public void Sovrascrivere_tiene_il_nome_com_era_scritto()
    {
        var config = Config();
        var model = Model(config);
        model.SavePreset("Giorno");

        model.SavePreset("GIORNO");

        Assert.Equal(["Giorno"], config.LayoutPresets.Select(p => p.Name));
        Assert.Equal("Giorno", model.ActivePresetName);
    }

    [Fact]
    public void Eliminata_nella_pagina_tornando_al_dal_vivo_non_è_più_selezionata()
    {
        var config = Config();
        var model = Model(config);
        model.SavePreset("Giorno");
        Assert.Equal("preset:Giorno", model.ActiveKey);
        _saves = 0;

        Assert.True(Services.LayoutCatalog.Remove(config, "preset:Giorno"));
        var outcome = model.EnterLive();

        Assert.Equal(LayoutOutcome.Redrawn(), outcome);
        Assert.Null(model.ActivePresetName);
        Assert.Equal("grid", model.ActiveKey);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void Tornando_al_dal_vivo_la_selezione_che_c_è_ancora_resta()
    {
        var model = Model(Config());
        model.SavePreset("Giorno");

        Assert.Equal(LayoutOutcome.Redrawn(), model.EnterLive());
        Assert.Equal("Giorno", model.ActivePresetName);
    }

    // ------------------------------------------------------------------ blocco e scambi

    [Fact]
    public void Il_blocco_si_salva_e_cambia_il_pulsante()
    {
        var config = Config();
        var model = Model(config);
        _saves = 0;

        Assert.Equal(LayoutOutcome.StateOnly("Layout bloccato"), model.SetLocked(true));
        Assert.True(config.Layout.Locked);
        Assert.Equal("🔓 Sblocca", model.LockButtonText);
        Assert.Same(LayoutOutcome.Unchanged, model.SetLocked(true));

        Assert.Equal(LayoutOutcome.StateOnly("Layout sbloccato - Trascina dalla barra del titolo per scambiare"), model.SetLocked(false));
        Assert.Equal("🔒 Blocca", model.LockButtonText);
        Assert.Equal(2, _saves);
    }

    [Fact]
    public void A_disposizione_bloccata_gli_scambi_non_avvengono()
    {
        var config = Config();
        var model = Model(config);
        model.SetLocked(true);

        Assert.Same(LayoutOutcome.Unchanged, model.Exchange(1, 2));
        Assert.Equal([0, 1], config.Cameras.Take(2).Select(c => c.Position));
    }

    [Fact]
    public void In_griglia_lo_scambio_sposta_solo_i_due_riquadri_e_deseleziona()
    {
        var config = Config("grid");
        var model = Model(config);
        model.SavePreset("Giorno");

        var outcome = model.Exchange(1, 3);

        Assert.Equal(new LayoutOutcome(true, LayoutRedraw.SwapTiles, "Scambiate: Ingresso <-> Garage", 1, 3), outcome);
        Assert.Equal((2, 0), (config.Cameras[0].Position, config.Cameras[2].Position));
        Assert.Null(model.ActivePresetName);
    }

    [Fact]
    public void Con_una_principale_scambiare_con_lei_la_cambia_e_si_ridisegna()
    {
        var config = Config("focus", focus: 1);
        var model = Model(config);

        Assert.Equal(LayoutOutcome.Redrawn("Camera principale: CH4"), model.Exchange(4, 1));
        Assert.Equal(4, config.Layout.FocusCamera);

        Assert.Equal(LayoutOutcome.Redrawn("Scambiate: Cortile <-> Garage"), model.Exchange(2, 3));
    }

    [Fact]
    public void Uno_scambio_con_una_telecamera_sconosciuta_non_cambia_niente()
    {
        var model = Model(Config());
        _saves = 0;

        Assert.Same(LayoutOutcome.Unchanged, model.Exchange(1, 9));
        Assert.Equal(0, _saves);
    }

    // ------------------------------------------------------------------ impostazioni

    [Fact]
    public void Salvate_le_impostazioni_la_disposizione_con_nome_si_deseleziona_e_la_principale_si_rivede()
    {
        var config = Config("focus", focus: 2);
        var model = Model(config);
        model.SavePreset("Giorno");
        config.Cameras[1].Enabled = false;

        Assert.Equal(LayoutOutcome.StateOnly(), model.AfterSettingsSaved());

        Assert.Null(model.ActivePresetName);
        Assert.Equal(1, config.Layout.FocusCamera);
    }
}
