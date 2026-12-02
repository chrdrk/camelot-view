using CamelotView.Models;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// The live view layout, part two: named layouts (applying, saving with or without
/// confirmation, deleting), the lock, the swaps between tiles, the return from Settings.
/// </summary>
public class LiveLayoutPresetsTests
{
    private int _saves;

    private static AppConfig Config(string current = "grid", int focus = 1) => LiveLayoutViewModelTests.Config(current, focus);

    private LiveLayoutViewModel Model(AppConfig config) => new(config, () => _saves++);

    // ------------------------------------------------------------------ 3. named layout

    [Fact]
    public void A_named_layout_is_applied_forgets_the_return_and_stays_selected()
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
    public void A_layout_with_the_main_camera_hidden_falls_back_to_the_first_visible_one()
    {
        var config = Config("focus", focus: 2);
        var model = Model(config);
        config.Cameras[1].Enabled = false;
        model.SavePreset("Senza cortile");      // saved with the main camera hidden

        model.SelectPreset(null);
        config.Cameras[1].Enabled = true;
        model.SelectPreset("Senza cortile");

        Assert.Equal(1, config.Layout.FocusCamera);
    }

    [Fact]
    public void The_layout_already_selected_and_the_repeated_placeholder_change_nothing()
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
    public void A_layout_that_no_longer_exists_is_not_applied()
    {
        var model = Model(Config("wide"));

        var outcome = model.SelectPreset("Sparita");

        Assert.Equal(LayoutOutcome.StateOnly(), outcome);
        Assert.Null(model.ActivePresetName);
        Assert.Equal(LayoutType.Wide, model.Layout);
    }

    [Fact]
    public void Saving_a_new_name_selects_it_without_asking()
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
    public void Saving_with_the_name_of_another_layout_asks_for_confirmation_the_selected_one_does_not()
    {
        var model = Model(Config());
        model.SavePreset("Giorno");
        model.SavePreset("Notte");                       // selected: Notte

        Assert.Equal(new PresetSavePlan("giorno", "Giorno"), model.PlanPresetSave("giorno"));
        Assert.Equal(new PresetSavePlan("NOTTE", null), model.PlanPresetSave("NOTTE"));
        Assert.Null(model.PlanPresetSave("   "));
        Assert.Null(model.PlanPresetSave(null));
        Assert.Equal("Notte", model.SuggestedPresetName);
    }

    [Fact]
    public void Overwriting_keeps_the_name_as_it_was_written()
    {
        var config = Config();
        var model = Model(config);
        model.SavePreset("Giorno");

        model.SavePreset("GIORNO");

        Assert.Equal(["Giorno"], config.LayoutPresets.Select(p => p.Name));
        Assert.Equal("Giorno", model.ActivePresetName);
    }

    [Fact]
    public void Deleted_in_the_page_it_is_no_longer_selected_on_returning_to_live_view()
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
    public void Returning_to_live_view_a_selection_that_still_exists_stays()
    {
        var model = Model(Config());
        model.SavePreset("Giorno");

        Assert.Equal(LayoutOutcome.Redrawn(), model.EnterLive());
        Assert.Equal("Giorno", model.ActivePresetName);
    }

    // ------------------------------------------------------------------ lock and swaps

    [Fact]
    public void The_lock_is_saved_and_changes_the_button()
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
    public void With_the_layout_locked_swaps_do_not_happen()
    {
        var config = Config();
        var model = Model(config);
        model.SetLocked(true);

        Assert.Same(LayoutOutcome.Unchanged, model.Exchange(1, 2));
        Assert.Equal([0, 1], config.Cameras.Take(2).Select(c => c.Position));
    }

    [Fact]
    public void In_the_grid_a_swap_moves_only_the_two_tiles_and_deselects()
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
    public void With_a_main_camera_swapping_with_it_changes_it_and_redraws()
    {
        var config = Config("focus", focus: 1);
        var model = Model(config);

        Assert.Equal(LayoutOutcome.Redrawn("Camera principale: CH4"), model.Exchange(4, 1));
        Assert.Equal(4, config.Layout.FocusCamera);

        Assert.Equal(LayoutOutcome.Redrawn("Scambiate: Cortile <-> Garage"), model.Exchange(2, 3));
    }

    [Fact]
    public void A_swap_with_an_unknown_camera_changes_nothing()
    {
        var model = Model(Config());
        _saves = 0;

        Assert.Same(LayoutOutcome.Unchanged, model.Exchange(1, 9));
        Assert.Equal(0, _saves);
    }

    // ------------------------------------------------------------------ settings

    [Fact]
    public void After_saving_the_settings_the_named_layout_is_deselected_and_the_main_camera_is_revised()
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
