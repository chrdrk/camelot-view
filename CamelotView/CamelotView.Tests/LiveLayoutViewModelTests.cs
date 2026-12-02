using CamelotView.Models;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// The live view layout: the ways to change it (button, double click, return from single view)
/// with their different effects, the recovery at start-up, and the events of the aligned controls
/// that must change nothing. Named layouts, lock and swaps: LiveLayoutPresetsTests.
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

    // ------------------------------------------------------------------ start-up

    [Theory]
    [InlineData("grid", LayoutType.Grid)]
    [InlineData("3x3", LayoutType.Grid)]
    [InlineData("5x2", LayoutType.Wide)]
    [InlineData("WIDE", LayoutType.Wide)]
    [InlineData("focus", LayoutType.Focus)]
    [InlineData("fullscreen", LayoutType.Fullscreen)]
    [InlineData("sconosciuta", LayoutType.Grid)]
    public void At_start_up_the_layout_is_the_saved_one_also_with_the_historical_names(string saved, LayoutType expected)
    {
        Assert.Equal(expected, Model(Config(saved)).Layout);
    }

    [Fact]
    public void At_start_up_the_saved_lock_applies_and_no_named_layout()
    {
        var config = Config();
        config.Layout.Locked = true;

        var model = Model(config);

        Assert.True(model.IsLocked);
        Assert.Equal("🔓 Unlock", model.LockButtonText);
        Assert.Null(model.ActivePresetName);
        Assert.Equal("grid", model.ActiveKey);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void Closed_in_single_view_from_a_double_click_restarts_from_the_previous_layout_with_its_main_camera()
    {
        // The double click does not touch Layout.Current: it stays "focus", with the single view memory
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
    public void The_recovery_does_not_restore_a_main_camera_that_no_longer_exists()
    {
        var config = Config("grid", focus: 3);
        config.Layout.ReturnLayout = "grid";
        config.Layout.ReturnFocusCamera = 9;

        Model(config);

        Assert.Equal(3, config.Layout.FocusCamera);
        Assert.Null(config.Layout.ReturnLayout);
    }

    [Fact]
    public void Closed_in_the_single_view_chosen_from_the_button_restarts_there_and_keeps_the_memory()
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
    public void A_hidden_main_camera_falls_back_to_the_first_visible_one_in_position_order()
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

    // ------------------------------------------------------------------ 1. button

    [Fact]
    public void The_button_changes_layout_saves_it_for_the_restart_and_forgets_the_return()
    {
        var config = Config("focus");
        config.Layout.ReturnLayout = "grid";     // memory left from a single view chosen from the button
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
    public void The_single_view_button_remembers_where_it_came_from()
    {
        var config = Config("focus", focus: 2);
        var model = Model(config);

        model.ChooseLayout(LayoutType.Fullscreen);

        Assert.Equal("fullscreen", config.Layout.Current);
        Assert.Equal("focus", config.Layout.ReturnLayout);
        Assert.Equal(2, config.Layout.ReturnFocusCamera);
    }

    [Fact]
    public void The_button_deselects_the_named_layout()
    {
        var config = Config();
        var model = Model(config);
        model.SavePreset("Giorno");

        model.ChooseLayout(LayoutType.Focus);

        Assert.Null(model.ActivePresetName);
        Assert.Equal("focus", model.ActiveKey);
    }

    [Fact]
    public void The_button_of_the_layout_already_on_screen_changes_nothing()
    {
        var model = Model(Config("wide"));
        _saves = 0;

        Assert.Same(LayoutOutcome.Unchanged, model.ChooseLayout(LayoutType.Wide));
        Assert.Equal(0, _saves);
    }

    // ------------------------------------------------------------------ "Camera" list

    [Fact]
    public void Changing_the_main_camera_redraws_only_where_it_shows_and_deselects()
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
    public void Changing_the_main_camera_in_single_view_keeps_the_memory()
    {
        var config = Config("grid", focus: 1);
        var model = Model(config);
        model.ToggleSingleView(2);

        model.ChooseFocusCamera(3);

        Assert.Equal("grid", config.Layout.ReturnLayout);
        Assert.Equal(1, config.Layout.ReturnFocusCamera);
    }

    // ------------------------------------------------------------------ 2. double click and 4. return

    [Fact]
    public void The_double_click_enlarges_remembers_and_does_not_touch_the_layout_to_reopen()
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
    public void The_double_click_deselects_the_named_layout_but_remembers_it()
    {
        var config = Config("focus", focus: 1);
        var model = Model(config);
        model.SavePreset("Giorno");

        model.ToggleSingleView(3);

        Assert.Null(model.ActivePresetName);
    }

    [Fact]
    public void The_second_double_click_returns_to_the_previous_layout_with_its_main_camera()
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
    public void Returning_reselects_the_named_layout_if_it_is_still_the_one_on_screen()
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
    public void Returning_does_not_reselect_the_named_layout_if_something_changed_in_the_meantime()
    {
        var config = Config("focus", focus: 2);
        var model = Model(config);
        model.SavePreset("Giorno");
        model.ToggleSingleView(3);
        config.Cameras[3].Enabled = false;      // hidden from the settings during the single view

        model.ToggleSingleView(3);

        Assert.Null(model.ActivePresetName);
    }

    [Fact]
    public void The_previous_main_camera_hidden_in_the_meantime_does_not_come_back()
    {
        var config = Config("focus", focus: 2);
        var model = Model(config);
        model.ToggleSingleView(3);
        config.Cameras[1].Enabled = false;

        model.ToggleSingleView(3);

        Assert.Equal(LayoutType.Focus, model.Layout);
        Assert.Equal(3, config.Layout.FocusCamera);     // the enlarged one stays, which is visible
    }

    [Fact]
    public void Without_memory_single_view_returns_to_the_first_of_the_bar_that_is_not_the_single_view()
    {
        // Program started already in single view, without memory
        var config = Config("fullscreen", focus: 3);
        config.LayoutBar = ["fullscreen", "wide", "grid"];
        var model = Model(config);

        model.ToggleSingleView(3);

        Assert.Equal(LayoutType.Wide, model.Layout);
        Assert.Equal("wide", config.Layout.Current);
        Assert.Equal(3, config.Layout.FocusCamera);
    }

    // ------------------------------------------------------------------ deleted built-in layouts

    [Fact]
    public void With_single_removed_the_double_click_still_enlarges_and_returns()
    {
        var config = Config("wide", focus: 2);
        Services.LayoutCatalog.Remove(config, "fullscreen");
        var model = Model(config);
        Assert.DoesNotContain(model.BarEntries, e => e.Key == "fullscreen");

        Assert.Equal(LayoutOutcome.Redrawn(), model.ToggleSingleView(4));
        Assert.True(model.IsSingleView);
        Assert.True(model.HasMainCamera);
        Assert.Equal(4, model.FocusCamera);
        Assert.Equal([4], model.BuildDefinition().Cells.Select(c => c.CameraChannel));

        // Going to another page and back does not leave the single view: it is not the deleted entry
        Assert.Equal(LayoutOutcome.Redrawn(), model.EnterLive());
        Assert.True(model.IsSingleView);
        Assert.Equal("wide", config.Layout.Current);

        Assert.Equal(LayoutOutcome.Redrawn(), model.ToggleSingleView(4));
        Assert.Equal(LayoutType.Wide, model.Layout);
        Assert.Equal(2, model.FocusCamera);
        Assert.False(model.HasReturnLayout);
    }

    [Fact]
    public void With_single_removed_a_program_closed_while_enlarged_restarts_from_the_previous_layout()
    {
        var config = Config("focus", focus: 1);
        Services.LayoutCatalog.Remove(config, "fullscreen");
        Model(config).ToggleSingleView(3);

        var restarted = Model(config);

        Assert.Equal(LayoutType.Focus, restarted.Layout);
        Assert.Equal(1, restarted.FocusCamera);
        Assert.False(restarted.HasReturnLayout);
    }

    [Fact]
    public void Single_chosen_from_the_button_and_then_removed_gives_way_to_the_first_of_the_bar()
    {
        var config = Config("grid", focus: 1);
        var model = Model(config);
        model.ChooseEntry("fullscreen");
        Services.LayoutCatalog.Remove(config, "fullscreen");

        model.EnterLive();

        Assert.Equal(LayoutType.Grid, model.Layout);
        Assert.False(model.IsSingleView);
        Assert.False(model.HasReturnLayout);
    }

    [Fact]
    public void With_main_plus_others_removed_the_main_camera_behaves_as_in_any_other_layout()
    {
        var config = Config("grid", focus: 1);
        Services.LayoutCatalog.Remove(config, "focus");
        var model = Model(config);

        Assert.False(model.HasMainCamera);
        Assert.Equal(LayoutOutcome.StateOnly(), model.ChooseFocusCamera(2));
        Assert.Equal(2, model.FocusCamera);
        Assert.Equal(LayoutType.Grid, model.Layout);

        // The single view still shows the camera list, and a named layout of "Main + others" still applies
        model.ToggleSingleView(3);
        Assert.True(model.HasMainCamera);
        Assert.Equal(LayoutOutcome.Redrawn(), model.ChooseFocusCamera(4));
        model.ToggleSingleView(4);
        config.LayoutPresets.Add(new LayoutPreset { Name = "Vecchia", LayoutType = "focus", FocusCamera = 2 });
        model.SelectPreset("Vecchia");
        Assert.Equal(LayoutType.Focus, model.Layout);
        Assert.True(model.HasMainCamera);
    }

    [Fact]
    public void After_a_layout_chosen_by_hand_the_double_click_enlarges_instead_of_returning()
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
    public void A_second_entry_into_single_view_does_not_overwrite_the_memory()
    {
        var config = Config("wide", focus: 1);
        var model = Model(config);
        model.ToggleSingleView(2);

        model.ChooseLayout(LayoutType.Fullscreen);     // already there: no effect
        model.ChooseFocusCamera(3);

        Assert.Equal("wide", config.Layout.ReturnLayout);
        Assert.Equal(1, config.Layout.ReturnFocusCamera);
    }

    [Fact]
    public void Returning_from_a_single_view_recalled_by_name_the_list_goes_back_to_the_placeholder()
    {
        // Defect of the previous code: the named layout stayed selected even though the grid was
        // on screen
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

    // ------------------------------------------------------------------ instead of the guards

    [Fact]
    public void The_events_of_the_controls_aligned_after_a_double_click_change_nothing()
    {
        // After the double click the window selects "Single", the camera and the placeholder:
        // their events come back here and must neither redraw nor touch the memory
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

        // and the return still finds the named layout to reselect
        model.ToggleSingleView(3);
        Assert.Equal("Giorno", model.ActivePresetName);
    }

    [Fact]
    public void The_events_of_the_controls_aligned_after_a_named_layout_do_not_deselect_it()
    {
        var config = Config("grid", focus: 1);
        var model = Model(config);
        model.ChooseLayout(LayoutType.Focus);
        model.ChooseFocusCamera(2);
        model.SavePreset("Sera");
        model.ChooseLayout(LayoutType.Wide);

        model.SelectPreset("Sera");

        // The bar selects the button of the named layout: its event changes nothing
        Assert.Same(LayoutOutcome.Unchanged, model.ChooseEntry(model.ActiveKey));
        Assert.Same(LayoutOutcome.Unchanged, model.ChooseFocusCamera(2));
        Assert.Same(LayoutOutcome.Unchanged, model.SelectPreset("Sera"));
        Assert.Equal("Sera", model.ActivePresetName);

        // The button of the built-in layout underneath it, chosen by the user, deselects it without redrawing
        Assert.Equal(LayoutOutcome.StateOnly(), model.ChooseLayout(LayoutType.Focus));
        Assert.Null(model.ActivePresetName);
        Assert.Equal("focus", model.ActiveKey);
    }

    [Fact]
    public void The_model_announces_changes_for_future_bindings()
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
