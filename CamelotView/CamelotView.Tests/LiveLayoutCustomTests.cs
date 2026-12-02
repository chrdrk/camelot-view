using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// The live view layout, part three: custom layouts (choice, start-up, swaps saved in the custom
/// layout, single view and return, named layouts), the bar and the shortcuts, the return from
/// the "Layouts" page.
/// </summary>
public class LiveLayoutCustomTests
{
    private int _saves;

    private static AppConfig Config(string current = "grid") => WithCustom(LiveLayoutViewModelTests.Config(current));

    /// <summary>The four test cameras and a 1 large + 5 custom layout with CH3 large, CH1 and CH2 small.</summary>
    internal static AppConfig WithCustom(AppConfig config)
    {
        config.CustomLayouts.Add(new CustomLayout { Id = "k1", Name = "Cortile grande", Shape = "1+5", Channels = [3, 1, 2] });
        return config;
    }

    private LiveLayoutViewModel Model(AppConfig config) => new(config, () => _saves++);

    // ------------------------------------------------------------------ choice and start-up

    [Fact]
    public void A_custom_layout_chosen_from_the_bar_goes_on_screen_with_its_slots_and_reopens_at_start_up()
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
        Assert.Equal("Custom", model.LogName);
        Assert.Equal(1, _saves);

        var restarted = Model(config);
        Assert.Equal("k1", restarted.ActiveCustomId);
        Assert.Equal("custom:k1", restarted.ActiveKey);
    }

    [Fact]
    public void The_custom_layout_already_on_screen_changes_nothing()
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
    public void At_start_up_a_custom_layout_that_no_longer_exists_leaves_the_grid()
    {
        var model = Model(Config("custom:sparita"));

        Assert.Null(model.ActiveCustomId);
        Assert.Equal(LayoutType.Grid, model.Layout);
        Assert.Equal(4, model.BuildDefinition().Cells.Count);
    }

    [Fact]
    public void From_a_custom_layout_a_built_in_one_comes_back_on_screen()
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
    public void A_named_layout_is_chosen_from_the_bar_by_key()
    {
        var config = Config();
        var model = Model(config);
        model.ChooseLayout(LayoutType.Wide);
        model.SavePreset("Larga");
        model.ChooseLayout(LayoutType.Grid);

        Assert.Equal(LayoutOutcome.Redrawn("Layout “Larga” applied"), model.ChooseEntry("preset:larga"));
        Assert.Equal("preset:Larga", model.ActiveKey);
        Assert.Same(LayoutOutcome.Unchanged, model.ChooseEntry("preset:Larga"));
    }

    [Fact]
    public void An_unknown_key_changes_nothing()
    {
        Assert.Same(LayoutOutcome.Unchanged, Model(Config()).ChooseEntry("sconosciuta"));
    }

    [Fact]
    public void Shortcuts_choose_the_layouts_of_the_bar_in_order()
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

    // ------------------------------------------------------------------ swaps

    [Fact]
    public void In_a_custom_layout_two_equal_slots_are_swapped_by_moving_only_the_tiles()
    {
        var config = Config("custom:k1");
        var model = Model(config);

        var outcome = model.Exchange(1, 2);

        Assert.Equal(new LayoutOutcome(true, LayoutRedraw.SwapTiles, "Swapped: Ingresso <-> Cortile", 1, 2), outcome);
        Assert.Equal([3, 2, 1, null, null, null], config.CustomLayouts[0].Channels);
        Assert.Equal(1, _saves);
        // The positions of the built-in layouts are not touched
        Assert.Equal([0, 1, 2, 3], config.Cameras.Select(c => c.Position));
    }

    [Fact]
    public void In_a_custom_layout_swapping_with_the_large_slot_redraws()
    {
        var config = Config("custom:k1");
        var model = Model(config);

        Assert.Equal(LayoutOutcome.Redrawn("Swapped: Ingresso <-> Garage"), model.Exchange(1, 3));
        Assert.Equal([1, 3, 2, null, null, null], config.CustomLayouts[0].Channels);
    }

    [Fact]
    public void With_a_camera_that_is_not_there_that_camera_takes_the_slot()
    {
        var config = Config("custom:k1");
        var model = Model(config);

        Assert.Equal(LayoutOutcome.Redrawn("Swapped: Cortile <-> Retro"), model.Exchange(2, 4));
        Assert.Equal([3, 1, 4, null, null, null], config.CustomLayouts[0].Channels);
    }

    [Fact]
    public void In_a_custom_layout_an_impossible_or_locked_swap_changes_nothing()
    {
        var config = Config("custom:k1");
        var model = Model(config);

        Assert.Same(LayoutOutcome.Unchanged, model.Exchange(4, 1));     // CH4 is not on screen
        Assert.Same(LayoutOutcome.Unchanged, model.Exchange(1, 1));
        Assert.Same(LayoutOutcome.Unchanged, model.Exchange(1, 9));
        model.SetLocked(true);
        _saves = 0;
        Assert.Same(LayoutOutcome.Unchanged, model.Exchange(1, 2));
        Assert.Equal([3, 1, 2], config.CustomLayouts[0].Channels);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void In_a_custom_layout_swaps_are_offered_with_all_cameras_hidden_ones_included()
    {
        var config = Config();
        config.Cameras[3].Enabled = false;
        var model = Model(config);

        Assert.Equal([1, 2, 3], model.SwapCandidates.Select(c => c.Channel));
        model.ChooseCustom("k1");
        Assert.Equal([1, 2, 3, 4], model.SwapCandidates.Select(c => c.Channel));
    }

    // ------------------------------------------------------------------ single view

    [Fact]
    public void From_the_custom_layout_a_double_click_enlarges_and_the_second_goes_back_to_it()
    {
        var config = Config("custom:k1");
        var model = Model(config);

        model.ToggleSingleView(2);
        Assert.True(model.IsSingleView);
        Assert.Null(model.ActiveCustomId);
        Assert.Equal("custom:k1", config.Layout.ReturnLayout);
        Assert.Equal("custom:k1", config.Layout.Current);           // at start-up that one reopens
        Assert.Equal([2], model.BuildDefinition().Cells.Select(c => c.CameraChannel));

        model.ToggleSingleView(2);

        Assert.Equal("k1", model.ActiveCustomId);
        Assert.Equal("custom:k1", config.Layout.Current);
        Assert.Null(config.Layout.ReturnLayout);
        Assert.False(model.IsSingleView);
    }

    [Fact]
    public void From_the_custom_layout_the_Single_button_remembers_and_the_double_click_goes_back_to_it()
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
    public void A_custom_layout_deleted_while_in_single_view_gives_way_to_the_first_of_the_bar()
    {
        var config = Config("custom:k1");
        config.LayoutBar = ["focus", "grid"];
        var model = Model(config);
        model.ToggleSingleView(2);
        LayoutCatalog.Remove(config, "custom:k1");

        // Back from the "Layouts" page the single view of the double click stays
        Assert.Equal(LayoutOutcome.Redrawn(), model.EnterLive());
        Assert.True(model.IsSingleView);

        model.ToggleSingleView(2);

        Assert.Null(model.ActiveCustomId);
        Assert.Equal(LayoutType.Focus, model.Layout);
        Assert.Equal("focus", config.Layout.Current);
    }

    [Fact]
    public void Closed_in_single_view_from_a_custom_layout_restarts_from_the_custom_layout()
    {
        var config = Config("custom:k1");
        Model(config).ToggleSingleView(2);

        var restarted = Model(config);

        Assert.Equal("k1", restarted.ActiveCustomId);
        Assert.Null(config.Layout.ReturnLayout);
    }

    // ------------------------------------------------------------------ named layouts of a custom layout

    [Fact]
    public void The_named_layout_of_a_custom_layout_puts_it_back_on_screen()
    {
        var config = Config("custom:k1");
        var model = Model(config);
        model.SavePreset("Con il cortile");
        Assert.Equal("custom:k1", config.LayoutPresets[0].LayoutType);
        model.ChooseEntry("wide");

        Assert.Equal(LayoutOutcome.Redrawn("Layout “Con il cortile” applied"), model.SelectPreset("Con il cortile"));

        Assert.Equal("k1", model.ActiveCustomId);
        Assert.Equal("custom:k1", config.Layout.Current);
        Assert.Equal("preset:Con il cortile", model.ActiveKey);
    }

    [Fact]
    public void Returning_from_single_view_reselects_the_named_layout_of_the_custom_layout()
    {
        var model = Model(Config("custom:k1"));
        model.SavePreset("Con il cortile");
        model.ToggleSingleView(3);
        Assert.Null(model.ActivePresetName);

        model.ToggleSingleView(3);

        Assert.Equal("Con il cortile", model.ActivePresetName);
    }

    [Fact]
    public void The_custom_layout_of_the_named_layout_on_screen_chosen_from_the_bar_clears_the_selection()
    {
        var model = Model(Config("custom:k1"));
        model.SavePreset("Con il cortile");

        Assert.Equal(LayoutOutcome.Redrawn(), model.ChooseEntry("custom:k1"));
        Assert.Null(model.ActivePresetName);
        Assert.Equal("custom:k1", model.ActiveKey);
    }

    [Fact]
    public void A_named_layout_of_a_deleted_custom_layout_falls_back_to_the_grid()
    {
        var config = Config();
        config.LayoutPresets.Add(new LayoutPreset { Name = "Vecchia", LayoutType = "custom:sparita" });
        var model = Model(config);
        model.ChooseEntry("wide");

        model.SelectPreset("Vecchia");

        Assert.Null(model.ActiveCustomId);
        Assert.Equal(LayoutType.Grid, model.Layout);
    }

    // ------------------------------------------------------------------ return from the "Layouts" page

    [Fact]
    public void Returning_to_live_view_a_deleted_custom_layout_gives_way_to_the_first_of_the_bar_and_is_saved()
    {
        var config = Config("custom:k1");
        config.LayoutBar = ["custom:k1", "wide", "grid"];
        var model = Model(config);
        LayoutCatalog.Remove(config, "custom:k1");
        _saves = 0;

        Assert.Equal(LayoutOutcome.Redrawn(), model.EnterLive());

        Assert.Null(model.ActiveCustomId);
        Assert.Equal(LayoutType.Wide, model.Layout);
        Assert.Equal("wide", config.Layout.Current);
        Assert.Equal(1, _saves);
    }

    [Fact]
    public void Returning_to_live_view_a_deleted_built_in_layout_gives_way_to_the_first_of_the_bar()
    {
        var config = Config("wide");
        var model = Model(config);
        model.ChooseFocusCamera(3);
        LayoutCatalog.Remove(config, "grid");
        LayoutCatalog.Remove(config, "wide");
        _saves = 0;

        Assert.Equal(LayoutOutcome.Redrawn(), model.EnterLive());

        Assert.Equal(LayoutType.Focus, model.Layout);
        Assert.Equal("focus", config.Layout.Current);
        Assert.Equal("focus", model.ActiveKey);
        Assert.Equal(3, model.FocusCamera);
        Assert.Equal(1, _saves);

        // What is on screen and still there stays as it is
        Assert.Equal(LayoutOutcome.Redrawn(), model.EnterLive());
        Assert.Equal(1, _saves);
    }

    [Fact]
    public void When_the_first_of_the_bar_is_a_named_layout_the_fallback_applies_it()
    {
        var config = Config("wide");
        config.LayoutPresets.Add(new LayoutPreset { Name = "Notte", LayoutType = "custom:k1", FocusCamera = 2, Positions = { [4] = 0 }, HiddenChannels = [4] });
        config.LayoutBar = ["preset:Notte", "grid"];
        var model = Model(config);
        LayoutCatalog.Remove(config, "wide");

        model.EnterLive();

        Assert.Equal("Notte", model.ActivePresetName);
        Assert.Equal("k1", model.ActiveCustomId);
        Assert.Equal("custom:k1", config.Layout.Current);
        Assert.False(config.Cameras[3].Enabled);
    }

    [Fact]
    public void At_start_up_a_saved_layout_that_no_longer_exists_gives_way_to_the_first_of_the_bar()
    {
        var config = Config("custom:sparita");
        config.LayoutBar = ["custom:k1", "grid"];

        var model = Model(config);

        Assert.Equal("k1", model.ActiveCustomId);
        Assert.Equal("custom:k1", config.Layout.Current);

        // A deleted built-in layout counts as one that no longer exists
        var removed = Config("focus");
        removed.RemovedLayouts = ["focus"];
        removed.LayoutBar = [];
        Assert.Equal(LayoutType.Grid, Model(removed).Layout);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void A_removed_built_in_layout_is_not_chosen_from_the_bar_or_the_shortcuts()
    {
        var config = Config();
        LayoutCatalog.Remove(config, "wide");
        var model = Model(config);

        Assert.Equal(["grid", "focus", "fullscreen"], model.BarEntries.Select(e => e.Key));
        Assert.Equal(["custom:k1"], model.OtherEntries.Select(e => e.Key));
        Assert.Same(LayoutOutcome.Unchanged, model.ChooseEntry("wide"));
        Assert.Equal(LayoutOutcome.Redrawn(), model.ChooseShortcut(2));
        Assert.Equal(LayoutType.Focus, model.Layout);
        Assert.Same(LayoutOutcome.Unchanged, model.ChooseShortcut(4));
    }

    [Fact]
    public void Returning_to_live_view_a_changed_custom_layout_is_redrawn_with_the_new_slots()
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
