using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>The camera list as the "Cameras" tab of the Settings saves it.</summary>
public class CameraListEditorTests
{
    private static readonly Dictionary<int, string> NoNames = [];

    private static AppConfig Config(params int[] channels) => new()
    {
        Cameras = channels.Select((c, i) => new CameraConfig { Channel = c, Name = $"Vecchio {c}", Position = i, Quality = "Auto" }).ToList()
    };

    private static CameraEdit Edit(int channel, string name = "Nome", string directIp = "", bool enabled = true) =>
        new(channel, name, "", enabled, true, "Main", 0.05, directIp);

    [Fact]
    public void The_panel_options_reach_the_configuration()
    {
        var config = Config(1, 2);

        CameraListEditor.Apply(config, [Edit(1, "  Ingresso  ", " 192.0.2.50 ", enabled: false), Edit(2, "")], desiredCount: null, NoNames);

        var first = config.Cameras[0];
        Assert.Equal(("Ingresso", "192.0.2.50", false, "Main", 0.05), (first.Name, first.DirectIp, first.Enabled, first.Quality, first.MotionSensitivity));
        Assert.Equal("Camera 2", config.Cameras[1].Name);      // a name left empty goes back to the generic one
    }

    [Fact]
    public void A_channel_removed_from_the_panel_disappears_even_in_the_middle()
    {
        var config = Config(1, 2, 3);

        CameraListEditor.Apply(config, [Edit(1), Edit(3)], desiredCount: null, NoNames);

        Assert.Equal([1, 3], config.Cameras.Select(c => c.Channel));
        Assert.Equal([0, 1], config.Cameras.Select(c => c.Position));       // the positions stay without gaps
    }

    [Fact]
    public void A_new_channel_goes_to_the_end_of_the_layout_without_moving_the_others()
    {
        var config = Config(1, 5);
        config.Cameras[0].Position = 1;      // the user had swapped the two tiles
        config.Cameras[1].Position = 0;

        CameraListEditor.Apply(config, [Edit(1), Edit(3, "Cortile"), Edit(5)], desiredCount: null, NoNames);

        Assert.Equal([5, 1, 3], config.Cameras.OrderBy(c => c.Position).Select(c => c.Channel));
        Assert.Equal("Cortile", config.Cameras.Single(c => c.Channel == 3).Name);
    }

    [Fact]
    public void A_higher_channel_count_adds_at_the_end_of_the_numbering_with_the_names_read_from_the_recorder()
    {
        var config = Config(1, 2);
        var names = new Dictionary<int, string> { [3] = "Retro" };

        CameraListEditor.Apply(config, [Edit(1), Edit(2)], desiredCount: 4, names);

        Assert.Equal([1, 2, 3, 4], config.Cameras.Select(c => c.Channel));
        Assert.Equal(["Retro", "Camera 4"], config.Cameras.Skip(2).Select(c => c.Name));
        Assert.All(config.Cameras.Skip(2), c => Assert.True(c.Enabled));
        Assert.Equal([0, 1, 2, 3], config.Cameras.Select(c => c.Position));
    }

    [Fact]
    public void A_lower_channel_count_removes_the_ones_with_the_highest_number()
    {
        var config = Config(1, 2, 7, 9);

        CameraListEditor.Apply(config, [Edit(1), Edit(2), Edit(7), Edit(9)], desiredCount: 2, NoNames);

        Assert.Equal([1, 2], config.Cameras.Select(c => c.Channel));
    }

    [Fact]
    public void From_an_empty_list_the_channel_count_starts_from_one()
    {
        var config = Config();

        CameraListEditor.Apply(config, [], desiredCount: 3, NoNames);

        Assert.Equal([1, 2, 3], config.Cameras.Select(c => c.Channel));
        Assert.Equal([0, 1, 2], config.Cameras.Select(c => c.Position));
    }

    [Fact]
    public void A_count_equal_to_the_list_or_not_valid_changes_nothing()
    {
        var config = Config(1, 4);

        CameraListEditor.Apply(config, [Edit(1), Edit(4)], desiredCount: 2, NoNames);
        CameraListEditor.Apply(config, [Edit(1), Edit(4)], desiredCount: null, NoNames);

        Assert.Equal([1, 4], config.Cameras.Select(c => c.Channel));
    }
}
