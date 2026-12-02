using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>Named layouts: capturing the state of the cameras and recalling it.</summary>
public class LayoutPresetsTests
{
    private static AppConfig Config()
    {
        var config = new AppConfig
        {
            Cameras =
            [
                new CameraConfig { Channel = 1, Position = 0 },
                new CameraConfig { Channel = 2, Position = 1, Enabled = false },
                new CameraConfig { Channel = 5, Position = 2 },
            ]
        };
        config.Layout.FocusCamera = 5;
        return config;
    }

    [Fact]
    public void The_capture_takes_positions_visibility_and_main_camera()
    {
        var preset = LayoutPresets.Capture(Config(), "Giorno", "focus");

        Assert.Equal(("Giorno", "focus", 5), (preset.Name, preset.LayoutType, preset.FocusCamera));
        Assert.Equal(new Dictionary<int, int> { [1] = 0, [2] = 1, [5] = 2 }, preset.Positions);
        Assert.Equal([2], preset.HiddenChannels);
    }

    [Fact]
    public void Recalling_a_layout_puts_everything_back_as_it_was()
    {
        var config = Config();
        var preset = LayoutPresets.Capture(config, "Giorno", "focus");

        // the user moves, hides and changes the main camera
        (config.Cameras[0].Position, config.Cameras[2].Position) = (2, 0);
        config.Cameras[0].Enabled = false;
        config.Cameras[1].Enabled = true;
        config.Layout.FocusCamera = 1;
        Assert.False(LayoutPresets.Matches(config, preset));

        LayoutPresets.Apply(config, preset);

        Assert.True(LayoutPresets.Matches(config, preset));
        Assert.Equal([0, 1, 2], config.Cameras.Select(c => c.Position));
        Assert.Equal([true, false, true], config.Cameras.Select(c => c.Enabled));
        Assert.Equal(5, config.Layout.FocusCamera);
    }

    [Fact]
    public void Cameras_added_later_stay_as_they_are()
    {
        var config = Config();
        var preset = LayoutPresets.Capture(config, "Giorno", "grid");
        config.Cameras.Add(new CameraConfig { Channel = 9, Position = 3, Enabled = false });

        LayoutPresets.Apply(config, preset);

        var added = config.Cameras.Single(c => c.Channel == 9);
        Assert.Equal((3, false), (added.Position, added.Enabled));
        Assert.True(LayoutPresets.Matches(config, preset));       // one more camera does not make it different
    }

    [Fact]
    public void Saving_with_a_name_already_used_replaces_and_keeps_the_name_as_it_was_written()
    {
        var config = Config();
        LayoutPresets.Save(config, "Giorno", "grid");
        config.Layout.FocusCamera = 1;

        var saved = LayoutPresets.Save(config, "GIORNO", "focus");

        var only = Assert.Single(config.LayoutPresets);
        Assert.Same(saved, only);
        Assert.Equal(("Giorno", "focus", 1), (only.Name, only.LayoutType, only.FocusCamera));
    }

    [Fact]
    public void Lookup_by_name_ignores_case_and_names_come_out_in_order()
    {
        var config = Config();
        LayoutPresets.Save(config, "notte", "grid");
        LayoutPresets.Save(config, "Giorno", "grid");

        Assert.NotNull(LayoutPresets.Find(config, "NOTTE"));
        Assert.Null(LayoutPresets.Find(config, "sera"));
        Assert.Null(LayoutPresets.Find(config, null));
        Assert.Equal(["Giorno", "notte"], LayoutPresets.Names(config));
    }
}
