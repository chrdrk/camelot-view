using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// The bar over a video is a window of its own, which the video library places: between
/// monitors at different scales it can end up elsewhere. These are the decisions of the check
/// that brings it back; the numbers of the first tests are those measured on a real desktop,
/// a monitor at 100% to the left of one at 150%.
/// </summary>
public class OverlayPlacementTests
{
    private static readonly PixelRect Video = new(-2480, 405, 1643, 846);

    [Fact]
    public void A_window_over_its_video_is_aligned()
    {
        Assert.True(OverlayPlacement.IsAligned(Video, Video));
    }

    [Theory]
    [InlineData(1, 0, 0, 0)]
    [InlineData(0, -1, 0, 0)]
    [InlineData(0, 0, 2, 0)]
    [InlineData(-2, 2, -2, 2)]
    public void A_difference_of_a_pixel_or_two_is_rounding(int dLeft, int dTop, int dWidth, int dHeight)
    {
        var window = new PixelRect(Video.Left + dLeft, Video.Top + dTop, Video.Width + dWidth, Video.Height + dHeight);

        Assert.True(OverlayPlacement.IsAligned(Video, window));
    }

    [Fact]
    public void A_position_multiplied_by_the_ratio_of_the_scales_is_not_aligned()
    {
        // Placed while the window still had the scale of the other monitor: 1.5 times too far
        var window = new PixelRect(-3719, 606, 1643, 846);

        Assert.False(OverlayPlacement.IsAligned(Video, window));
    }

    [Fact]
    public void A_right_position_with_the_size_of_the_other_scale_is_not_aligned()
    {
        var window = new PixelRect(Video.Left, Video.Top, 2465, 1269);

        Assert.False(OverlayPlacement.IsAligned(Video, window));
    }

    [Fact]
    public void Corners_in_fractions_of_a_pixel_give_whole_pixels()
    {
        var rect = PixelRect.FromCorners(-2479.6, 404.5, -836.4, 1250.4);

        Assert.Equal(new PixelRect(-2480, 404, 1644, 846), rect);
        Assert.Equal("-2480,404 1644x846", rect.ToString());
    }

    [Theory]
    [InlineData(0, 10, true)]
    [InlineData(10, 0, true)]
    [InlineData(10, 10, false)]
    public void A_video_without_area_is_empty(int width, int height, bool empty)
    {
        Assert.Equal(empty, new PixelRect(0, 0, width, height).IsEmpty);
    }

    [Fact]
    public void Corrections_in_a_row_are_limited_and_the_giving_up_is_said_once()
    {
        var budget = new OverlayCorrectionBudget(maxInARow: 3, pause: TimeSpan.FromSeconds(5));

        Assert.Equal(OverlayCorrection.Correct, budget.Ask(1000));
        Assert.Equal(OverlayCorrection.Correct, budget.Ask(1010));
        Assert.Equal(OverlayCorrection.Correct, budget.Ask(1020));
        Assert.Equal(OverlayCorrection.GiveUp, budget.Ask(1030));
        Assert.Equal(OverlayCorrection.AlreadyGivenUp, budget.Ask(1040));
        Assert.Equal(OverlayCorrection.AlreadyGivenUp, budget.Ask(5900));
    }

    [Fact]
    public void A_window_back_in_place_starts_the_count_again()
    {
        var budget = new OverlayCorrectionBudget(maxInARow: 2, pause: TimeSpan.FromSeconds(5));
        budget.Ask(1000);
        budget.Ask(1010);

        budget.Reset();

        Assert.Equal(OverlayCorrection.Correct, budget.Ask(1020));
        Assert.Equal(OverlayCorrection.Correct, budget.Ask(1030));
        Assert.Equal(OverlayCorrection.GiveUp, budget.Ask(1040));
    }

    [Fact]
    public void After_the_pause_the_corrections_are_tried_again()
    {
        var budget = new OverlayCorrectionBudget(maxInARow: 1, pause: TimeSpan.FromSeconds(5));
        budget.Ask(1000);
        Assert.Equal(OverlayCorrection.GiveUp, budget.Ask(1010));

        Assert.Equal(OverlayCorrection.Correct, budget.Ask(6001));
    }
}
