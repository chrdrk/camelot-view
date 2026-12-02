using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>Swapping two cameras in the layout, by dragging a tile or from the menu.</summary>
public class CameraArrangementTests
{
    private static AppConfig Config(int focus = 1)
    {
        var config = new AppConfig
        {
            Cameras =
            [
                new CameraConfig { Channel = 1, Name = "Ingresso", Position = 0 },
                new CameraConfig { Channel = 2, Name = "Cortile", Position = 1 },
                new CameraConfig { Channel = 5, Name = "Retro", Position = 2 },
            ]
        };
        config.Layout.FocusCamera = focus;
        return config;
    }

    private static int[] Order(AppConfig config) => config.Cameras.OrderBy(c => c.Position).Select(c => c.Channel).ToArray();

    [Fact]
    public void In_a_grid_the_two_cameras_swap_places()
    {
        var config = Config();

        var result = CameraArrangement.Exchange(config, hasMainCamera: false, source: 1, target: 5);

        Assert.Equal(ArrangementChange.Swapped, result.Change);
        Assert.Equal([5, 2, 1], Order(config));
        Assert.Equal(("Ingresso", "Retro"), (result.FirstName, result.SecondName));
        Assert.Equal(1, config.Layout.FocusCamera);        // in a grid the main camera plays no part
    }

    [Fact]
    public void Moving_a_camera_onto_the_main_one_makes_it_the_main_camera()
    {
        var config = Config(focus: 1);

        var result = CameraArrangement.Exchange(config, hasMainCamera: true, source: 5, target: 1);

        Assert.Equal(ArrangementChange.FocusChanged, result.Change);
        Assert.Equal(5, result.FocusCamera);
        Assert.Equal(5, config.Layout.FocusCamera);
        Assert.Equal([1, 2, 5], Order(config));            // the positions stay
    }

    [Fact]
    public void The_swap_with_the_main_camera_works_in_both_directions()
    {
        // Moving the main camera onto a small one, or the small one onto the main: the small one becomes the main camera
        var fromMain = Config(focus: 1);
        var toMain = Config(focus: 1);

        Assert.Equal(2, CameraArrangement.Exchange(fromMain, true, source: 1, target: 2).FocusCamera);
        Assert.Equal(5, CameraArrangement.Exchange(toMain, true, source: 5, target: 1).FocusCamera);
        Assert.Equal(2, fromMain.Layout.FocusCamera);
        Assert.Equal(5, toMain.Layout.FocusCamera);
        Assert.Equal([1, 2, 5], Order(fromMain));          // the positions stay
    }

    [Fact]
    public void Two_secondary_cameras_swap_even_with_a_main_camera()
    {
        var config = Config(focus: 1);

        var result = CameraArrangement.Exchange(config, hasMainCamera: true, source: 2, target: 5);

        Assert.Equal(ArrangementChange.Swapped, result.Change);
        Assert.Equal([1, 5, 2], Order(config));
        Assert.Equal(1, config.Layout.FocusCamera);
    }

    [Theory]
    [InlineData(1, 9)]      // the second does not exist
    [InlineData(9, 1)]      // the first does not exist
    [InlineData(2, 2)]      // the same camera
    public void An_impossible_swap_touches_nothing(int source, int target)
    {
        var config = Config(focus: 5);

        var result = CameraArrangement.Exchange(config, hasMainCamera: false, source, target);

        Assert.Equal(ArrangementChange.None, result.Change);
        Assert.Equal([1, 2, 5], Order(config));
        Assert.Equal(5, config.Layout.FocusCamera);
    }
}
