using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// All layouts under one name: keys, list, live view bar, deletion, the geometry of custom
/// layouts and the shape closest to a computed layout.
/// </summary>
public class LayoutCatalogTests
{
    internal static AppConfig Config()
    {
        var config = LiveLayoutViewModelTests.Config();
        config.CustomLayouts.Add(new CustomLayout { Id = "a1", Name = "Cancello", Shape = "2x2", Channels = [4, 3, null, 1] });
        config.CustomLayouts.Add(new CustomLayout { Id = "b2", Name = "Grande", Shape = "1+5", Channels = [2] });
        config.LayoutPresets.Add(new LayoutPreset { Name = "Notte", LayoutType = "focus", FocusCamera = 2, Positions = { [1] = 0, [2] = 1 } });
        return config;
    }

    [Fact]
    public void The_keys_tell_the_three_kinds_apart()
    {
        var config = Config();

        Assert.Equal(LayoutType.Wide, LayoutCatalog.AutomaticOf("wide"));
        Assert.Null(LayoutCatalog.AutomaticOf("5x2"));
        Assert.Null(LayoutCatalog.AutomaticOf("custom:a1"));
        Assert.Equal("Cancello", LayoutCatalog.FindCustom(config, "custom:a1")?.Name);
        Assert.Null(LayoutCatalog.FindCustom(config, "a1"));
        Assert.Null(LayoutCatalog.FindCustom(config, null));
        Assert.Equal("Notte", LayoutCatalog.FindPhoto(config, "preset:NOTTE")?.Name);
        Assert.Null(LayoutCatalog.FindPhoto(config, "Notte"));
        Assert.True(LayoutCatalog.SameKey("preset:notte", "preset:Notte"));
        Assert.False(LayoutCatalog.SameKey("custom:A1", "custom:a1"));
        Assert.False(LayoutCatalog.SameKey(null, null));
    }

    [Fact]
    public void Built_in_layouts_keep_their_usual_buttons_the_others_get_an_identifier_from_the_key()
    {
        Assert.Equal(["LayoutGridButton", "LayoutWideButton", "LayoutFocusButton", "LayoutFullscreenButton", "LayoutButton:custom:a1", "LayoutButton:custom:b2", "LayoutButton:preset:Notte"],
            LayoutCatalog.All(Config()).Select(e => e.ButtonId));
    }

    [Fact]
    public void The_list_has_the_built_in_layouts_then_the_custom_ones_then_the_named_ones_by_name()
    {
        var config = Config();
        config.LayoutPresets.Add(new LayoutPreset { Name = "alba" });

        var all = LayoutCatalog.All(config);

        Assert.Equal(["Grid", "Two rows", "Main + others", "Single", "Cancello", "Grande", "alba", "Notte"], all.Select(e => e.Name));
        Assert.Equal(["Built-in", "Custom", "Named"], all.Select(e => e.KindText).Distinct());
    }

    [Fact]
    public void Without_a_choice_the_bar_has_the_four_built_in_layouts()
    {
        var config = Config();

        Assert.Null(config.LayoutBar);
        Assert.Equal(["grid", "wide", "focus", "fullscreen"], LayoutCatalog.BarKeys(config));
        Assert.Equal(["custom:a1", "custom:b2", "preset:Notte"], LayoutCatalog.OtherEntries(config).Select(e => e.Key));
    }

    [Fact]
    public void The_bar_skips_keys_that_no_longer_exist_and_duplicates_and_keeps_six()
    {
        var config = Config();
        config.LayoutPresets.Add(new LayoutPreset { Name = "Giorno" });
        config.LayoutBar = ["custom:sparita", "preset:notte", "custom:a1", "grid", "grid", null!, "wide", "focus", "fullscreen", "custom:b2"];

        Assert.Equal(["preset:Notte", "custom:a1", "grid", "wide", "focus", "fullscreen"], LayoutCatalog.BarKeys(config));
        Assert.Equal(["custom:b2", "preset:Giorno"], LayoutCatalog.OtherEntries(config).Select(e => e.Key));
    }

    [Fact]
    public void The_bar_appends_at_the_end_up_to_six_and_removes()
    {
        var config = Config();
        config.LayoutPresets.Add(new LayoutPreset { Name = "Giorno" });

        Assert.True(LayoutCatalog.SetInBar(config, "custom:a1", true));
        Assert.False(LayoutCatalog.SetInBar(config, "custom:a1", true));
        Assert.True(LayoutCatalog.SetInBar(config, "preset:notte", true));
        Assert.False(LayoutCatalog.SetInBar(config, "custom:b2", true));        // full
        Assert.False(LayoutCatalog.SetInBar(config, "custom:sparita", true));
        Assert.Equal(["grid", "wide", "focus", "fullscreen", "custom:a1", "preset:Notte"], config.LayoutBar);

        Assert.True(LayoutCatalog.SetInBar(config, "grid", false));
        Assert.False(LayoutCatalog.SetInBar(config, "grid", false));
        Assert.True(LayoutCatalog.SetInBar(config, "custom:b2", true));
        Assert.Equal(["wide", "focus", "fullscreen", "custom:a1", "preset:Notte", "custom:b2"], LayoutCatalog.BarKeys(config));
    }

    [Fact]
    public void The_bar_moves_forward_and_back_within_its_edges()
    {
        var config = Config();

        Assert.True(LayoutCatalog.Move(config, "focus", -1));
        Assert.Equal(["grid", "focus", "wide", "fullscreen"], config.LayoutBar);
        Assert.True(LayoutCatalog.Move(config, "grid", +1));
        Assert.Equal(["focus", "grid", "wide", "fullscreen"], config.LayoutBar);
        Assert.False(LayoutCatalog.Move(config, "focus", -1));
        Assert.False(LayoutCatalog.Move(config, "fullscreen", +1));
        Assert.False(LayoutCatalog.Move(config, "custom:a1", -1));          // not in the bar
    }

    [Fact]
    public void Layouts_of_every_kind_are_deleted_also_from_the_bar()
    {
        var config = Config();
        config.LayoutBar = ["grid", "custom:a1", "preset:Notte", "wide"];

        Assert.True(LayoutCatalog.Remove(config, "custom:a1"));
        Assert.True(LayoutCatalog.Remove(config, "preset:NOTTE"));
        Assert.True(LayoutCatalog.Remove(config, "grid"));
        Assert.False(LayoutCatalog.Remove(config, "grid"));
        Assert.False(LayoutCatalog.Remove(config, "custom:a1"));
        Assert.False(LayoutCatalog.Remove(config, "3x3"));

        Assert.Equal(["Grande"], config.CustomLayouts.Select(l => l.Name));
        Assert.Empty(config.LayoutPresets);
        Assert.Equal(["grid"], config.RemovedLayouts);
        Assert.Equal(["wide"], config.LayoutBar);
        Assert.Equal(["wide", "focus", "fullscreen", "custom:b2"], LayoutCatalog.All(config).Select(e => e.Key));
        Assert.Null(LayoutCatalog.Find(config, "grid"));
        Assert.True(LayoutCatalog.HasRemovedAutomatics(config));
    }

    [Fact]
    public void A_deleted_built_in_layout_leaves_the_bar_never_chosen_and_comes_back_with_restore()
    {
        var config = Config();

        Assert.True(LayoutCatalog.Remove(config, "fullscreen"));
        Assert.True(LayoutCatalog.Remove(config, "wide"));

        Assert.Null(config.LayoutBar);
        Assert.Equal(["grid", "focus"], LayoutCatalog.BarKeys(config));
        Assert.Equal(["fullscreen", "wide"], config.RemovedLayouts);
        Assert.DoesNotContain(LayoutCatalog.OtherEntries(config), e => e.Kind == LayoutSpecies.Automatic);

        Assert.Equal(2, LayoutCatalog.RestoreAutomatics(config));
        Assert.Null(config.RemovedLayouts);
        Assert.Equal(["grid", "wide", "focus", "fullscreen"], LayoutCatalog.BarKeys(config));
        Assert.Equal(0, LayoutCatalog.RestoreAutomatics(config));
        Assert.False(LayoutCatalog.HasRemovedAutomatics(config));
    }

    [Fact]
    public void The_last_layout_is_never_deleted()
    {
        var config = LiveLayoutViewModelTests.Config();

        Assert.True(LayoutCatalog.Remove(config, "grid"));
        Assert.True(LayoutCatalog.Remove(config, "wide"));
        Assert.True(LayoutCatalog.Remove(config, "focus"));
        Assert.False(LayoutCatalog.Remove(config, "fullscreen"));

        Assert.Equal(["fullscreen"], LayoutCatalog.All(config).Select(e => e.Key));
        Assert.Equal(["fullscreen"], LayoutCatalog.BarKeys(config));
    }

    [Fact]
    public void A_file_that_deletes_every_layout_is_not_believed()
    {
        var config = LiveLayoutViewModelTests.Config();
        config.RemovedLayouts = ["grid", "wide", "focus", "fullscreen", "fullscreen", "unknown", null!];

        Assert.Equal(["grid", "wide", "focus", "fullscreen"], LayoutCatalog.All(config).Select(e => e.Key));
        Assert.False(LayoutCatalog.HasRemovedAutomatics(config));

        // Deleting one starts from what is believed, not from the list in the file
        Assert.True(LayoutCatalog.Remove(config, "grid"));
        Assert.Equal(["grid"], config.RemovedLayouts);

        // With a layout of another kind the list holds: that one is left
        config.RemovedLayouts = ["grid", "wide", "focus", "fullscreen"];
        config.CustomLayouts.Add(new CustomLayout { Id = "a1", Name = "Cancello", Shape = "2x2", Channels = [1] });
        Assert.Equal(["custom:a1"], LayoutCatalog.All(config).Select(e => e.Key));
        Assert.Empty(LayoutCatalog.BarKeys(config));
    }

    [Fact]
    public void The_fallback_is_the_first_of_the_bar_then_the_first_of_the_catalog()
    {
        var config = Config();
        Assert.Equal("grid", LayoutCatalog.FallbackKey(config));

        config.LayoutBar = ["preset:Notte", "custom:a1"];
        Assert.Equal("preset:Notte", LayoutCatalog.FallbackKey(config));

        config.LayoutBar = [];
        config.RemovedLayouts = ["grid", "wide"];
        Assert.Equal("focus", LayoutCatalog.FallbackKey(config));

        // Leaving the single view skips it, unless it is the only layout
        config.LayoutBar = ["fullscreen", "custom:b2"];
        Assert.Equal("custom:b2", LayoutCatalog.FallbackKey(config, except: "fullscreen"));
        var single = LiveLayoutViewModelTests.Config();
        single.RemovedLayouts = ["grid", "wide", "focus"];
        Assert.Equal("fullscreen", LayoutCatalog.FallbackKey(single, except: "fullscreen"));
    }

    [Theory]
    [InlineData("3x3", "grid")]
    [InlineData("5x2", "wide")]
    [InlineData("WIDE", "wide")]
    [InlineData("custom:A1", "custom:A1")]
    [InlineData("preset:Notte", "preset:Notte")]
    [InlineData(null, null)]
    public void The_canonical_key_reads_the_historical_names(string? saved, string? expected)
    {
        Assert.Equal(expected, LayoutCatalog.CanonicalKey(saved));
    }

    [Fact]
    public void A_custom_layout_puts_the_cameras_in_the_slots_and_a_repeated_one_only_in_the_first()
    {
        var layout = new CustomLayout { Name = "Doppia", Shape = "2x2", Channels = [3, 3, null, 1, 2] };

        var definition = LayoutCatalog.CustomDefinition(layout);

        Assert.Equal("Doppia", definition.Name);
        Assert.Equal((2, 2), (definition.Rows, definition.Columns));
        Assert.Equal([3, null, null, 1], definition.Cells.Select(c => c.CameraChannel));
    }

    [Fact]
    public void An_unknown_shape_counts_as_two_by_two()
    {
        var layout = new CustomLayout { Shape = "ritoccata", Channels = [1] };

        Assert.Equal("2x2", LayoutCatalog.ShapeOf(layout).Id);
        Assert.Equal(4, LayoutCatalog.CustomDefinition(layout).Cells.Count);
    }

    [Fact]
    public void Thumbnails_show_large_slots_and_empty_slots()
    {
        var entry = LayoutCatalog.Find(Config(), "custom:b2")!;

        Assert.Equal((3, 3), (entry.Preview.Rows, entry.Preview.Columns));
        Assert.Equal([true, false, false, false, false, false], entry.Preview.Cells.Select(c => c.IsLarge));
        Assert.Equal([false, true, true, true, true, true], entry.Preview.Cells.Select(c => c.IsEmpty));
        Assert.Equal(entry.Preview, LayoutCatalog.Find(Config(), "custom:b2")!.Preview);
        Assert.NotEqual(entry.Preview, LayoutCatalog.Find(Config(), "custom:a1")!.Preview);
    }

    [Fact]
    public void The_thumbnail_of_a_named_layout_uses_the_captured_positions_and_visibility()
    {
        var config = Config();
        config.LayoutPresets[0] = new LayoutPreset { Name = "Due", LayoutType = "grid", Positions = { [1] = 0, [2] = 1, [3] = 2, [4] = 3 }, HiddenChannels = [3, 4] };

        var photo = LayoutCatalog.DefinitionOf(config, "preset:Due")!;

        Assert.Equal([1, 2], photo.Cells.Select(c => c.CameraChannel));
        Assert.Equal(4, LayoutCatalog.DefinitionOf(config, "grid")!.Cells.Count);
        Assert.Null(LayoutCatalog.DefinitionOf(config, "custom:sparita"));
    }

    [Fact]
    public void A_named_layout_of_a_custom_layout_has_its_thumbnail()
    {
        var config = Config();
        config.LayoutPresets[0].LayoutType = "custom:a1";

        Assert.Equal(LayoutCatalog.Find(config, "custom:a1")!.Preview, LayoutCatalog.Find(config, "preset:Notte")!.Preview);
    }

    [Fact]
    public void Names_are_compared_ignoring_case_and_a_taken_name_gets_a_number()
    {
        var config = Config();

        Assert.True(LayoutCatalog.IsNameTaken(config, " grid ", null));
        Assert.False(LayoutCatalog.IsNameTaken(config, "Cancello", "custom:a1"));
        Assert.True(LayoutCatalog.IsNameTaken(config, "Cancello", "custom:b2"));
        Assert.Equal("Ingresso", LayoutCatalog.UniqueName(config, "Ingresso"));
        Assert.Equal("Cancello 2", LayoutCatalog.UniqueName(config, "Cancello"));
        config.CustomLayouts.Add(new CustomLayout { Id = "c3", Name = "Cancello 2" });
        Assert.Equal("Cancello 3", LayoutCatalog.UniqueName(config, "Cancello"));
    }

    [Fact]
    public void A_new_identifier_is_never_already_used()
    {
        var config = Config();
        var id = LayoutCatalog.NewCustomId(config);

        Assert.Equal(8, id.Length);
        Assert.DoesNotContain(id, config.CustomLayouts.Select(l => l.Id));
    }

    [Theory]
    [InlineData("fullscreen", "1x1")]
    [InlineData("focus", "1+5")]
    [InlineData("grid", "2x2")]
    [InlineData("wide", "3x4")]
    public void The_shape_closest_to_a_built_in_layout(string key, string shape)
    {
        var config = Config();
        Assert.Equal(shape, LayoutCatalog.ShapeLike(LayoutCatalog.DefinitionOf(config, key)!).Id);
    }

    [Fact]
    public void With_many_cameras_the_closest_shape_is_the_grid_that_holds_them()
    {
        var nine = Enumerable.Range(1, 9).Select(i => new CameraConfig { Channel = i, Position = i }).ToList();
        Assert.Equal("3x3", LayoutCatalog.ShapeLike(LayoutDefinition.CreateGrid(nine)).Id);

        // Ten cameras in a grid are 3 rows by 4 columns: the wide shape
        var ten = Enumerable.Range(1, 10).Select(i => new CameraConfig { Channel = i, Position = i }).ToList();
        Assert.Equal("3x4", LayoutCatalog.ShapeLike(LayoutDefinition.CreateGrid(ten)).Id);
        Assert.Equal("3x4", LayoutCatalog.ShapeLike(LayoutDefinition.CreateWide(ten)).Id);

        var many = Enumerable.Range(1, 20).Select(i => new CameraConfig { Channel = i, Position = i }).ToList();
        Assert.Equal("4x4", LayoutCatalog.ShapeLike(LayoutDefinition.CreateGrid(many)).Id);
    }
}
