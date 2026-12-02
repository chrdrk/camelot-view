using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// The "Layouts" page without a window: list and bar, actions on the list with their questions
/// (answers written in advance), editor of custom layouts that takes effect on "Save".
/// </summary>
public class LayoutsViewModelTests
{
    private int _saves;
    private readonly List<string> _questions = [];
    private readonly Queue<bool> _answers = new();
    private readonly Queue<string?> _names = new();

    private LayoutsEffects Effects() => new(
        (_, question) =>
        {
            _questions.Add(question);
            return _answers.Count > 0 && _answers.Dequeue();
        },
        (_, _, suggested) =>
        {
            _questions.Add($"name? ({suggested})");
            return _names.Count > 0 ? _names.Dequeue() : null;
        });

    private LayoutsViewModel Page(AppConfig config, LiveLayoutViewModel? live = null)
    {
        var page = new LayoutsViewModel(config, () => _saves++, live ?? new LiveLayoutViewModel(config, () => _saves++), Effects());
        page.Load();
        return page;
    }

    private static AppConfig Config() => LayoutCatalogTests.Config();

    private static List<string> Keys(LayoutsViewModel page) => page.Entries.Select(e => e.Key).ToList();

    // ------------------------------------------------------------------ list and bar

    [Fact]
    public void The_list_has_the_bar_first_in_its_order_then_the_others()
    {
        var config = Config();
        config.LayoutBar = ["custom:b2", "grid"];

        var page = Page(config);

        Assert.Equal(["custom:b2", "grid", "wide", "focus", "fullscreen", "custom:a1", "preset:Notte"], Keys(page));
        Assert.Equal(["Ctrl+1", "Ctrl+2", ""], page.Entries.Take(3).Select(e => e.Shortcut));
        Assert.Equal([false, true, false], page.Entries.Take(3).Select(e => e.CanMoveUp));
        Assert.Equal([true, false, false], page.Entries.Take(3).Select(e => e.CanMoveDown));
        Assert.Equal("In the live view bar: 2 of 6", page.BarSummary);
        Assert.Null(page.Selected);
        Assert.Null(page.Editor);
        Assert.Equal("Grande", page.Entries[0].ToString());
    }

    [Fact]
    public void The_check_box_adds_to_the_bar_and_removes_and_the_list_reorders_without_rebuilding_the_rows()
    {
        var config = Config();
        var page = Page(config);
        var row = page.Entries.Single(e => e.Key == "custom:a1");

        row.BarChecked = true;              // the check box, data bound
        row.BarChecked = true;              // already so: nothing

        Assert.True(row.InBar);
        Assert.True(row.BarChecked);
        Assert.Same(row, page.Entries[4]);
        Assert.Equal("Ctrl+5", row.Shortcut);
        Assert.Equal("“Cancello” added to the bar", page.Message.Text);
        Assert.Equal(["grid", "wide", "focus", "fullscreen", "custom:a1"], config.LayoutBar);

        page.ToggleBarCommand.Execute(page.Entries[0]);
        Assert.Equal("“Grid” removed from the bar", page.Message.Text);
        Assert.Equal(["wide", "focus", "fullscreen", "custom:a1"], config.LayoutBar);
        Assert.Equal("grid", page.Entries[4].Key);
        Assert.Equal(2, _saves);
    }

    [Fact]
    public void With_the_bar_full_the_check_is_refused_and_goes_back()
    {
        var config = Config();
        config.LayoutBar = ["grid", "wide", "focus", "fullscreen", "custom:a1", "custom:b2"];
        var page = Page(config);
        var row = page.Entries.Single(e => e.Key == "preset:Notte");
        var announced = new List<string?>();
        row.PropertyChanged += (_, e) => announced.Add(e.PropertyName);

        row.BarChecked = true;

        Assert.False(row.InBar);
        Assert.Contains(nameof(LayoutEntryViewModel.BarChecked), announced);
        Assert.True(page.Message.IsError);
        Assert.Equal("The bar holds at most 6 layouts: remove one first", page.Message.Text);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void Up_and_down_move_within_the_bar()
    {
        var config = Config();
        var page = Page(config);

        page.MoveDownCommand.Execute(page.Entries[0]);
        Assert.Equal(["wide", "grid", "focus", "fullscreen"], Keys(page).Take(4));
        page.MoveUpCommand.Execute(page.Entries[3]);
        Assert.Equal(["wide", "grid", "fullscreen", "focus"], config.LayoutBar);

        // Outside the bar, or at the edge, nothing
        page.MoveUpCommand.Execute(page.Entries[0]);
        page.MoveUpCommand.Execute(page.Entries.Single(e => e.Key == "custom:a1"));
        page.MoveDownCommand.Execute(null);
        page.ToggleBarCommand.Execute(null);
        Assert.Equal(2, _saves);
    }

    // ------------------------------------------------------------------ selection

    [Fact]
    public void Selecting_a_custom_layout_opens_the_editor_the_others_the_explanation()
    {
        var page = Page(Config());

        page.Selected = page.Entries.Single(e => e.Key == "custom:a1");
        Assert.NotNull(page.Editor);
        Assert.True(page.HasEditor);
        Assert.False(page.ShowsInfo);
        Assert.Equal(("Cancello", "2x2", false), (page.Editor!.Name, page.Editor.Shape.Id, page.Editor.IsNew));
        Assert.Equal("Custom layout", page.Editor.Title);
        Assert.Equal([4, 3, null, 1], page.Editor.Slots.Select(s => s.Choice.Channel));

        page.Selected = page.Entries.Single(e => e.Key == "grid");
        Assert.Null(page.Editor);
        Assert.True(page.ShowsInfo);
        Assert.StartsWith("Built-in layout", page.SelectedInfo, StringComparison.Ordinal);
        Assert.EndsWith("“Restore built-in layouts” brings it back.", page.SelectedInfo, StringComparison.Ordinal);
        Assert.True(page.DeleteCommand.CanExecute(null));
        Assert.True(page.DuplicateCommand.CanExecute(null));

        page.Selected = page.Entries.Single(e => e.Key == "preset:Notte");
        Assert.StartsWith("Named layout", page.SelectedInfo, StringComparison.Ordinal);
        Assert.True(page.DeleteCommand.CanExecute(null));

        page.Selected = null;
        Assert.False(page.ShowsInfo);
        Assert.Equal(string.Empty, page.SelectedInfo);
        Assert.False(page.DuplicateCommand.CanExecute(null));
    }

    // ------------------------------------------------------------------ editor

    [Fact]
    public void New_opens_a_two_by_two_with_the_first_visible_cameras()
    {
        var config = Config();
        config.Cameras[0].Enabled = false;
        var page = Page(config);

        page.NewCommand.Execute(null);

        var editor = page.Editor!;
        Assert.True(editor.IsNew);
        Assert.Equal("New custom layout", editor.Title);
        Assert.Equal("New layout", editor.Name);
        Assert.Equal("2x2", editor.SelectedNormalShape?.Id);
        Assert.Null(editor.SelectedWideShape);
        Assert.Equal((2, 2), (editor.Rows, editor.Columns));
        Assert.Equal([2, 3, 4, null], editor.Slots.Select(s => s.Choice.Channel));
        Assert.Equal(["— empty —", "CH1: Ingresso", "CH2: Cortile", "CH3: Garage", "CH4: Retro"], editor.Cameras.Select(c => c.ToString()));
        Assert.Equal(8, editor.NormalShapes.Count);
        Assert.Equal(5, editor.WideShapes.Count);
        Assert.Null(page.Selected);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void A_camera_chosen_in_a_slot_leaves_the_one_it_was_in()
    {
        var page = Page(Config());
        page.NewCommand.Execute(null);
        var editor = page.Editor!;

        editor.Slots[3].Choice = editor.Cameras.Single(c => c.Channel == 1);

        Assert.Equal([null, 2, 3, 1], editor.Slots.Select(s => s.Choice.Channel));
        Assert.Equal([null, 2, 3, 1], editor.Channels);
        Assert.Equal([true, false, false, false], editor.Preview!.Cells.Select(c => c.IsEmpty));

        editor.Slots[0].Choice = CameraChoice.Empty;
        Assert.Equal([null, 2, 3, 1], editor.Channels);
        Assert.Equal("Slot 1", editor.Slots[0].Label);
    }

    [Fact]
    public void Changing_shape_the_choices_stay_slot_by_slot_hidden_ones_included()
    {
        var page = Page(Config());
        page.NewCommand.Execute(null);
        var editor = page.Editor!;

        editor.SelectedNormalShape = editor.NormalShapes.Single(s => s.Id == "1x1");
        Assert.Equal([1], editor.Channels);
        Assert.Single(editor.Slots);

        editor.SelectedWideShape = editor.WideShapes.Single(s => s.Id == "w1+3");
        Assert.Null(editor.SelectedNormalShape);
        Assert.Equal("w1+3", editor.Shape.Id);
        Assert.Equal((3, 4), (editor.Rows, editor.Columns));
        Assert.Equal([1, 2, 3, 4], editor.Channels);
        Assert.Equal("Slot 1 (large)", editor.Slots[0].Label);
        Assert.True(editor.Slots[0].IsLarge);

        // A camera chosen in the small shape also leaves the slots that shape does not show
        editor.SelectedNormalShape = editor.NormalShapes.Single(s => s.Id == "1x1");
        editor.Slots[0].Choice = editor.Cameras.Single(c => c.Channel == 4);
        editor.SelectedNormalShape = editor.NormalShapes.Single(s => s.Id == "2x2");
        Assert.Equal([4, 2, 3, null], editor.Channels);
    }

    [Fact]
    public void Saving_a_new_one_writes_it_to_the_configuration_selects_it_and_keeps_the_editor()
    {
        var config = Config();
        var page = Page(config);
        page.NewCommand.Execute(null);
        page.Editor!.Name = "  Retro e garage ";
        page.Editor.Slots[0].Choice = page.Editor.Cameras.Single(c => c.Channel == 4);

        page.SaveEditorCommand.Execute(null);

        var saved = config.CustomLayouts[^1];
        Assert.Equal(("Retro e garage", "2x2"), (saved.Name, saved.Shape));
        Assert.Equal([4, 2, 3, null], saved.Channels);
        Assert.Equal(8, saved.Id.Length);
        Assert.Equal(1, _saves);
        Assert.Equal("custom:" + saved.Id, page.Selected?.Key);
        Assert.False(page.Editor!.IsNew);
        Assert.Equal("custom:" + saved.Id, page.Editor.Key);
        Assert.Equal("Layout “Retro e garage” saved", page.Message.Text);
        Assert.False(page.Entries.Single(e => e.Key == page.Editor.Key).InBar);
    }

    [Fact]
    public void Saving_an_existing_one_replaces_it_in_its_place()
    {
        var config = Config();
        var page = Page(config);
        page.Selected = page.Entries.Single(e => e.Key == "custom:a1");
        page.Editor!.Name = "Cancello nuovo";
        page.Editor.SelectedNormalShape = page.Editor.NormalShapes.Single(s => s.Id == "3x3");

        page.SaveEditorCommand.Execute(null);

        Assert.Equal(2, config.CustomLayouts.Count);
        Assert.Equal(("a1", "Cancello nuovo", "3x3"), (config.CustomLayouts[0].Id, config.CustomLayouts[0].Name, config.CustomLayouts[0].Shape));
        Assert.Equal([4, 3, null, 1, null, null, null, null, null], config.CustomLayouts[0].Channels);
        Assert.Equal("Cancello nuovo", page.Selected!.Name);
    }

    [Theory]
    [InlineData("   ", "Enter a name")]
    [InlineData("grid", "The name “grid” is already used by another layout")]
    [InlineData("Notte", "The name “Notte” is already used by another layout")]
    public void An_empty_or_already_used_name_is_not_saved(string name, string error)
    {
        var config = Config();
        var page = Page(config);
        page.NewCommand.Execute(null);
        page.Editor!.Name = name;

        page.SaveEditorCommand.Execute(null);

        Assert.Equal(error, page.Editor.Error);
        Assert.True(page.Message.IsError);
        Assert.Equal(2, config.CustomLayouts.Count);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void Cancel_discards_a_new_one_and_restores_a_saved_one_as_it_was()
    {
        var config = Config();
        var page = Page(config);
        page.NewCommand.Execute(null);
        page.CancelEditorCommand.Execute(null);
        Assert.Null(page.Editor);
        Assert.False(page.SaveEditorCommand.CanExecute(null));

        page.Selected = page.Entries.Single(e => e.Key == "custom:a1");
        page.Editor!.Name = "Cambiato";
        page.CancelEditorCommand.Execute(null);

        Assert.Equal("Cancello", page.Editor!.Name);
        Assert.Equal("Cancello", config.CustomLayouts[0].Name);
        Assert.Equal("Changes discarded", page.Message.Text);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void Reloading_the_page_closes_an_editor_left_open_without_saving()
    {
        var config = Config();
        var page = Page(config);
        page.Selected = page.Entries.Single(e => e.Key == "custom:a1");
        page.Editor!.Name = "Cambiato";

        page.Load();

        Assert.Null(page.Editor);
        Assert.Null(page.Selected);
        Assert.Equal("Cancello", config.CustomLayouts[0].Name);
    }

    [Fact]
    public void A_hand_edited_file_shows_no_repeated_or_missing_cameras()
    {
        var config = Config();
        config.CustomLayouts[0].Channels = [2, 2, 9, 1];
        config.CustomLayouts[0].Shape = "sconosciuta";
        var page = Page(config);

        page.Selected = page.Entries.Single(e => e.Key == "custom:a1");

        Assert.Equal("2x2", page.Editor!.Shape.Id);
        Assert.Equal([2, null, null, 1], page.Editor.Channels);
    }

    // ------------------------------------------------------------------ duplicate

    [Fact]
    public void Duplicate_copies_a_custom_layout_with_the_same_cameras_and_a_new_name()
    {
        var page = Page(Config());
        page.Selected = page.Entries.Single(e => e.Key == "custom:a1");

        page.DuplicateCommand.Execute(null);

        Assert.True(page.Editor!.IsNew);
        Assert.Equal("Cancello (copy)", page.Editor.Name);
        Assert.Equal("2x2", page.Editor.Shape.Id);
        Assert.Equal([4, 3, null, 1], page.Editor.Channels);
        Assert.Null(page.Selected);
    }

    [Fact]
    public void Duplicate_copies_a_built_in_layout_into_the_closest_shape_with_its_cameras()
    {
        var config = Config();
        config.Layout.FocusCamera = 3;
        var page = Page(config);
        page.Selected = page.Entries.Single(e => e.Key == "focus");

        page.DuplicateCommand.Execute(null);

        Assert.Equal("Main + others (copy)", page.Editor!.Name);
        Assert.Equal("1+5", page.Editor.Shape.Id);
        Assert.Equal([3, 1, 2, 4, null, null], page.Editor.Channels);
    }

    [Fact]
    public void Duplicate_copies_a_named_layout()
    {
        var page = Page(Config());
        page.Selected = page.Entries.Single(e => e.Key == "preset:Notte");

        page.DuplicateCommand.Execute(null);

        Assert.Equal("1+5", page.Editor!.Shape.Id);
        Assert.Equal(2, page.Editor.Channels[0]);
    }

    // ------------------------------------------------------------------ delete

    [Fact]
    public void Delete_asks_for_confirmation_and_with_no_touches_nothing()
    {
        var config = Config();
        var page = Page(config);
        page.Selected = page.Entries.Single(e => e.Key == "custom:a1");
        _answers.Enqueue(false);

        page.DeleteCommand.Execute(null);

        Assert.Equal(["Delete the layout “Cancello”?"], _questions);
        Assert.Equal(2, config.CustomLayouts.Count);
        Assert.NotNull(page.Selected);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void Delete_with_yes_removes_the_layout_also_from_the_bar()
    {
        var config = Config();
        config.LayoutBar = ["grid", "preset:Notte"];
        var page = Page(config);
        page.Selected = page.Entries.Single(e => e.Key == "preset:Notte");
        _answers.Enqueue(true);

        page.DeleteCommand.Execute(null);

        Assert.Empty(config.LayoutPresets);
        Assert.Equal(["grid"], config.LayoutBar);
        Assert.DoesNotContain("preset:Notte", Keys(page));
        Assert.Null(page.Selected);
        Assert.Null(page.Editor);
        Assert.Equal("Layout “Notte” deleted", page.Message.Text);
        Assert.Equal(1, _saves);
    }

    [Fact]
    public void A_built_in_layout_is_deleted_after_a_question_that_says_how_to_bring_it_back()
    {
        var config = Config();
        var page = Page(config);
        page.Selected = page.Entries.Single(e => e.Key == "wide");
        Assert.False(page.RestoreAutomaticsCommand.CanExecute(null));
        Assert.Equal("No built-in layout has been deleted", page.RestoreTip);
        _answers.Enqueue(true);

        page.DeleteCommand.Execute(null);

        Assert.Equal(["Delete the built-in layout “Two rows”? “Restore built-in layouts” brings it back."], _questions);
        Assert.Equal(["wide"], config.RemovedLayouts);
        Assert.Equal(["grid", "focus", "fullscreen", "custom:a1", "custom:b2", "preset:Notte"], Keys(page));
        Assert.Equal("Layout “Two rows” deleted", page.Message.Text);
        Assert.Equal("In the live view bar: 3 of 6", page.BarSummary);
        Assert.True(page.RestoreAutomaticsCommand.CanExecute(null));
        Assert.Equal("Brings back the deleted built-in layouts", page.RestoreTip);
        Assert.Equal(1, _saves);
    }

    [Fact]
    public void The_last_layout_cannot_be_deleted_and_the_tooltip_says_why()
    {
        var config = Config();
        config.LayoutPresets.Clear();
        config.CustomLayouts.RemoveAt(1);
        var page = Page(config);
        Assert.Equal("Select a layout in the list to delete it", page.DeleteTip);
        Assert.False(page.DeleteCommand.CanExecute(null));

        foreach (var key in new[] { "grid", "wide", "focus", "fullscreen" })
        {
            page.Selected = page.Entries.Single(e => e.Key == key);
            Assert.Equal("Deletes the selected layout; a deleted built-in layout comes back with “Restore built-in layouts”", page.DeleteTip);
            _answers.Enqueue(true);
            page.DeleteCommand.Execute(null);
        }

        // Only the custom one is left: it stays, and the button says why it is disabled
        page.Selected = Assert.Single(page.Entries);
        Assert.Equal("custom:a1", page.Selected.Key);
        Assert.False(page.DeleteCommand.CanExecute(null));
        Assert.Equal("It is the only layout left: the live view always needs one", page.DeleteTip);
        page.DeleteCommand.Execute(null);
        Assert.Single(config.CustomLayouts);
        Assert.Equal(4, _questions.Count);
    }

    [Fact]
    public void Restore_brings_back_the_deleted_built_in_layouts_and_tells_how_many()
    {
        var config = Config();
        config.LayoutBar = ["custom:a1", "grid"];
        config.RemovedLayouts = ["wide", "fullscreen"];
        var page = Page(config);
        Assert.Equal(["custom:a1", "grid", "focus", "custom:b2", "preset:Notte"], Keys(page));
        var changed = new List<string?>();
        page.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        page.RestoreAutomaticsCommand.Execute(null);

        Assert.Null(config.RemovedLayouts);
        // Not in the chosen bar: they come back among the others, like any layout outside the bar
        Assert.Equal(["custom:a1", "grid", "wide", "focus", "fullscreen", "custom:b2", "preset:Notte"], Keys(page));
        Assert.Equal(["custom:a1", "grid"], config.LayoutBar);
        Assert.Equal("2 built-in layouts restored", page.Message.Text);
        Assert.False(page.RestoreAutomaticsCommand.CanExecute(null));
        Assert.Contains(nameof(LayoutsViewModel.RestoreTip), changed);
        Assert.Equal(1, _saves);

        // One only: the singular
        config.RemovedLayouts = ["focus"];
        page.Load();
        page.RestoreAutomaticsCommand.Execute(null);
        Assert.Equal("1 built-in layout restored", page.Message.Text);
    }

    [Fact]
    public void With_the_bar_never_chosen_a_restored_built_in_layout_goes_back_in_the_bar()
    {
        var config = Config();
        var page = Page(config);
        page.Selected = page.Entries.Single(e => e.Key == "focus");
        _answers.Enqueue(true);
        page.DeleteCommand.Execute(null);
        Assert.Null(config.LayoutBar);
        Assert.Equal(["grid", "wide", "fullscreen"], LayoutCatalog.BarKeys(config));

        page.RestoreAutomaticsCommand.Execute(null);

        Assert.Equal(["grid", "wide", "focus", "fullscreen"], LayoutCatalog.BarKeys(config));
        Assert.Equal("Ctrl+3", page.Entries.Single(e => e.Key == "focus").Shortcut);
    }

    [Fact]
    public void The_name_of_a_deleted_built_in_layout_stays_taken()
    {
        var config = Config();
        config.RemovedLayouts = ["grid"];
        var page = Page(config);

        page.NewCommand.Execute(null);
        page.Editor!.Name = "grid";
        page.SaveEditorCommand.Execute(null);

        Assert.Equal("The name “grid” is already used by another layout", page.Editor.Error);
    }

    // ------------------------------------------------------------------ save the layout on screen

    [Fact]
    public void Save_the_layout_on_screen_creates_a_named_layout_and_selects_it()
    {
        var config = Config();
        var live = new LiveLayoutViewModel(config, () => _saves++);
        live.ChooseEntry("custom:a1");
        var page = Page(config, live);
        _names.Enqueue(" Sera ");

        page.SavePhotoCommand.Execute(null);

        Assert.Equal(["name? ()"], _questions);
        var photo = config.LayoutPresets.Single(p => p.Name == "Sera");
        Assert.Equal("custom:a1", photo.LayoutType);
        Assert.Equal("preset:Sera", page.Selected?.Key);
        Assert.Equal("preset:Sera", live.ActiveKey);
        Assert.Equal("Layout “Sera” saved", page.Message.Text);
    }

    [Fact]
    public void Save_the_layout_on_screen_without_a_name_does_nothing()
    {
        var config = Config();
        var page = Page(config);

        page.SavePhotoCommand.Execute(null);

        Assert.Single(config.LayoutPresets);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void The_name_of_another_named_layout_asks_for_confirmation_that_of_another_kind_does_not()
    {
        var config = Config();
        var page = Page(config);

        _names.Enqueue("Cancello");
        page.SavePhotoCommand.Execute(null);
        Assert.Equal("The name “Cancello” is already used by another layout: choose another one", page.Message.Text);
        Assert.Single(config.LayoutPresets);

        _names.Enqueue("notte");
        _answers.Enqueue(false);
        page.SavePhotoCommand.Execute(null);
        Assert.Equal("The layout “Notte” already exists. Do you want to overwrite it?", _questions[^1]);
        Assert.Equal("focus", config.LayoutPresets[0].LayoutType);

        _names.Enqueue("notte");
        _answers.Enqueue(true);
        page.SavePhotoCommand.Execute(null);
        Assert.Equal(("Notte", "grid"), (config.LayoutPresets.Single().Name, config.LayoutPresets[0].LayoutType));
    }
}
