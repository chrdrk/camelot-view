using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>The calculation that brings the window back inside a screen (the part without Windows).</summary>
public class WindowPlacementTests
{
    [Fact]
    public void A_rectangle_already_inside_the_area_stays_where_it_is()
    {
        Assert.Equal((100, 50, 800, 600), WindowPlacement.FitInto(100, 50, 800, 600, 0, 0, 1920, 1040));
    }

    [Fact]
    public void A_rectangle_outside_is_centered_in_the_area_without_changing_size()
    {
        // Screen to the left of the primary one: negative coordinates
        Assert.Equal((-1360, 220, 800, 600), WindowPlacement.FitInto(100, 50, 800, 600, -1920, 0, 0, 1040));
    }

    [Fact]
    public void A_rectangle_larger_than_the_area_is_shrunk()
    {
        Assert.Equal((0, 0, 1280, 720), WindowPlacement.FitInto(-50, -50, 3000, 2000, 0, 0, 1280, 720));
    }
}
