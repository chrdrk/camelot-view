using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>The "Auto" quality: how wide the video is in a tile and which stream is enough to fill it.</summary>
public class AutoQualityTests
{
    private static CameraConfig Camera(params (string Quality, int Width, int Height)[] streams) => new()
    {
        Channel = 1,
        DetectedStreams = streams.Select(s => new StreamInfo { Quality = s.Quality, Width = s.Width, Height = s.Height }).ToList()
    };

    private static readonly CameraConfig TwoStreams = Camera(("main", 1920, 1080), ("sub", 640, 360));

    // ---------------------------------------------------------------- tile geometry

    [Fact]
    public void In_a_three_by_three_grid_on_a_full_screen_the_video_is_a_third_of_the_width()
    {
        // area 1920x1080 at 100% scale, tiles 640x360: exactly 16:9, no bands
        Assert.Equal(640, TileGeometry.EffectiveVideoWidthPx(1920, 1080, 1.0, 3, 3, 1, 1, 16.0 / 9));
    }

    [Fact]
    public void The_screen_scale_counts_because_the_reasoning_is_in_real_pixels()
    {
        // 4K at 150%: the area measures 2560x1440 in units, but the pixels are 3840x2160
        Assert.Equal(1280, TileGeometry.EffectiveVideoWidthPx(2560, 1440, 1.5, 3, 3, 1, 1, 16.0 / 9));
    }

    [Fact]
    public void A_tile_wider_than_the_video_leaves_black_bands_and_the_height_rules()
    {
        // tile 1920x360: a 16:9 video 360 high is 640 wide, not 1920
        Assert.Equal(640, TileGeometry.EffectiveVideoWidthPx(1920, 1080, 1.0, 1, 3, 1, 1, 16.0 / 9));
    }

    [Fact]
    public void The_main_tile_takes_more_cells()
    {
        // 3x3 layout with the main one on 2x2: two thirds of the area
        Assert.Equal(1280, TileGeometry.EffectiveVideoWidthPx(1920, 1080, 1.0, 3, 3, 2, 2, 16.0 / 9));
    }

    [Fact]
    public void Without_known_streams_16_9_is_assumed()
    {
        Assert.Equal(0, TileGeometry.VideoAspect(Camera()));
        Assert.Equal(640, TileGeometry.EffectiveVideoWidthPx(1920, 1080, 1.0, 3, 3, 1, 1, videoAspect: 0));
        Assert.Equal(4.0 / 3, TileGeometry.VideoAspect(Camera(("main", 1280, 960))), 3);
    }

    [Fact]
    public void A_layout_without_rows_or_columns_does_not_divide_by_zero()
    {
        Assert.Equal(1920, TileGeometry.EffectiveVideoWidthPx(1920, 1080, 1.0, 0, 0, 1, 1, 16.0 / 9));
    }

    // ---------------------------------------------------------------- layout change

    [Theory]
    [InlineData(StreamQuality.SubStream, StreamQuality.MainStream, true)]     // tile grew: the main stream is needed
    [InlineData(StreamQuality.MainStream, StreamQuality.SubStream, false)]    // tile shrank: no interruption
    [InlineData(StreamQuality.MainStream, StreamQuality.MainStream, false)]
    [InlineData(StreamQuality.SubStream, StreamQuality.SubStream, false)]
    public void An_open_stream_restarts_only_to_go_up_in_quality(StreamQuality open, StreamQuality wanted, bool restart)
    {
        Assert.Equal(restart, TileGeometry.NeedsBetterStream(open, wanted));
    }

    // ---------------------------------------------------------------- stream choice

    [Theory]
    [InlineData(300, 1.0, StreamQuality.SubStream)]      // the sub stream is more than enough
    [InlineData(640, 1.0, StreamQuality.SubStream)]      // just right
    [InlineData(641, 1.0, StreamQuality.MainStream)]     // one pixel more: the main stream is needed
    [InlineData(800, 1.3, StreamQuality.SubStream)]      // enlarged by 25%: within the 30% tolerance
    [InlineData(900, 1.3, StreamQuality.MainStream)]     // enlarged by 40%: too much
    [InlineData(4000, 1.0, StreamQuality.MainStream)]    // larger than everything: the largest there is
    public void The_smallest_stream_that_fills_the_tile_is_chosen(int widthPx, double tolerance, StreamQuality expected)
    {
        Assert.Equal(expected, TwoStreams.ChooseQuality(widthPx, tolerance));
    }

    [Fact]
    public void Without_detected_streams_it_stays_on_the_main_stream()
    {
        Assert.Equal(StreamQuality.MainStream, Camera().ChooseQuality(200));
        Assert.Equal(StreamQuality.MainStream, Camera(("sub", 0, 0)).ChooseQuality(200));
    }

    [Fact]
    public void With_only_the_sub_stream_detected_that_one_is_used_even_if_small()
    {
        Assert.Equal(StreamQuality.SubStream, Camera(("sub", 640, 360)).ChooseQuality(1920));
    }
}
