using CamelotView.Models;

namespace CamelotView.Tests;

/// <summary>
/// The catalog of layout shapes: every shape must fill its grid without holes or overlaps, and
/// the layout built from it must put the cameras in the right place.
/// </summary>
public class LayoutShapeTests
{
    public static TheoryData<string> ShapeIds => new(LayoutShapes.All.Select(s => s.Id));

    [Theory]
    [MemberData(nameof(ShapeIds))]
    public void Every_shape_covers_the_grid_exactly_once(string id)
    {
        var shape = LayoutShapes.Find(id)!;

        for (int r = 0; r < shape.Rows; r++)
        {
            for (int c = 0; c < shape.Columns; c++)
                Assert.Single(shape.Slots, s => LayoutShapes.Covers(s, r, c));
        }

        Assert.All(shape.Slots, s =>
        {
            Assert.True(s.Row >= 0 && s.Column >= 0 && s.RowSpan >= 1 && s.ColumnSpan >= 1);
            Assert.True(s.Row + s.RowSpan <= shape.Rows && s.Column + s.ColumnSpan <= shape.Columns);
        });
    }

    [Theory]
    [MemberData(nameof(ShapeIds))]
    public void Large_slots_come_before_small_ones(string id)
    {
        var shape = LayoutShapes.Find(id)!;

        Assert.All(shape.Slots.Take(shape.LargeSlots), s => Assert.True(shape.IsLarge(s)));
        Assert.All(shape.Slots.Skip(shape.LargeSlots), s => Assert.False(shape.IsLarge(s)));
    }

    [Theory]
    [MemberData(nameof(ShapeIds))]
    public void The_tiles_of_a_shape_all_have_the_same_proportions(string id)
    {
        // So no video gets squashed: every slot takes as many rows as columns, in proportion to
        // the grid
        var shape = LayoutShapes.Find(id)!;

        Assert.All(shape.Slots, s => Assert.Equal(s.RowSpan * shape.Slots[^1].ColumnSpan, s.ColumnSpan * shape.Slots[^1].RowSpan));
    }

    [Theory]
    [InlineData("1x1", 1, 0, false)]
    [InlineData("2x2", 4, 0, false)]
    [InlineData("1+5", 6, 1, false)]
    [InlineData("1+7", 8, 1, false)]
    [InlineData("3x3", 9, 0, false)]
    [InlineData("2+8", 10, 2, false)]
    [InlineData("1+12", 13, 1, false)]
    [InlineData("4x4", 16, 0, false)]
    [InlineData("w1+3", 4, 1, true)]
    [InlineData("w2+4", 6, 2, true)]
    [InlineData("w4+3", 7, 4, true)]
    [InlineData("w1+8", 9, 1, true)]
    [InlineData("3x4", 12, 0, true)]
    public void Shapes_have_the_slots_their_name_promises(string id, int slots, int large, bool wide)
    {
        var shape = LayoutShapes.Find(id);

        Assert.NotNull(shape);
        Assert.Equal((slots, large, wide), (shape.Slots.Count, shape.LargeSlots, shape.Wide));
    }

    [Fact]
    public void The_catalog_has_no_shapes_beyond_those_listed_in_the_tests()
    {
        Assert.Equal(13, LayoutShapes.All.Count);
    }

    [Fact]
    public void Identifiers_are_unique_and_an_unknown_one_is_not_found()
    {
        Assert.Equal(LayoutShapes.All.Count, LayoutShapes.All.Select(s => s.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(LayoutShapes.All.Count, LayoutShapes.All.Select(s => s.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.Null(LayoutShapes.Find("7x7"));
        Assert.Null(LayoutShapes.Find(null));
    }

    [Fact]
    public void In_the_thirteen_shape_the_large_tile_is_in_the_center()
    {
        var shape = LayoutShapes.Find("1+12")!;

        Assert.Equal(new LayoutSlot(1, 1, 2, 2), shape.Slots[0]);
        // Around it, in reading order: the top row, the two sides, the bottom row
        Assert.Equal(
            [(0, 0), (0, 1), (0, 2), (0, 3), (1, 0), (1, 3), (2, 0), (2, 3), (3, 0), (3, 1), (3, 2), (3, 3)],
            shape.Slots.Skip(1).Select(s => (s.Row, s.Column)));
    }

    [Fact]
    public void In_the_wide_seven_shape_the_four_medium_tiles_are_on_the_left_and_the_three_small_ones_in_a_column()
    {
        var shape = LayoutShapes.Find("w4+3")!;

        Assert.All(shape.Slots.Take(4), s => Assert.Equal((3, 3), (s.RowSpan, s.ColumnSpan)));
        Assert.All(shape.Slots.Skip(4), s => Assert.Equal((2, 2, 6), (s.RowSpan, s.ColumnSpan, s.Column)));
    }

    [Fact]
    public void The_layout_of_a_shape_puts_the_channels_in_the_slots_and_leaves_the_others_empty()
    {
        var shape = LayoutShapes.Find("1+5")!;

        var layout = LayoutDefinition.FromShape(shape, [7, 2, null, 9]);

        Assert.Equal((3, 3, LayoutType.Focus), (layout.Rows, layout.Columns, layout.Type));
        Assert.Equal([7, 2, null, 9, null, null], layout.Cells.Select(c => c.CameraChannel));
        // The first slot is the large one, top left
        Assert.Equal((0, 0, 2, 2), (layout.Cells[0].Row, layout.Cells[0].Column, layout.Cells[0].RowSpan, layout.Cells[0].ColumnSpan));
        Assert.Equal([0, 1, 2, 3, 4, 5], layout.Cells.Select(c => c.Position));
    }

    [Fact]
    public void The_1_plus_5_shape_matches_today_s_Main_plus_others_layout()
    {
        var cameras = Enumerable.Range(1, 6).Select(i => new CameraConfig { Channel = i, Enabled = true, Position = i - 1 }).ToList();
        var today = LayoutDefinition.CreateFocus(1, cameras);

        var fromShape = LayoutDefinition.FromShape(LayoutShapes.Find("1+5")!, [1, 2, 3, 4, 5, 6]);

        Assert.Equal(
            today.Cells.Select(c => (c.Row, c.Column, c.RowSpan, c.ColumnSpan, c.CameraChannel)),
            fromShape.Cells.Select(c => (c.Row, c.Column, c.RowSpan, c.ColumnSpan, c.CameraChannel)));
    }

    [Fact]
    public void A_uniform_grid_and_a_single_shape_have_their_own_type()
    {
        Assert.Equal(LayoutType.Grid, LayoutDefinition.FromShape(LayoutShapes.Find("3x3")!, []).Type);
        Assert.Equal(LayoutType.Fullscreen, LayoutDefinition.FromShape(LayoutShapes.Find("1x1")!, [4]).Type);
    }
}
