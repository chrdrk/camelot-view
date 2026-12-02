using CamelotView.Localization;

namespace CamelotView.Models;

/// <summary>A slot inside a shape: where it is in the grid and how many cells it takes.</summary>
public readonly record struct LayoutSlot(int Row, int Column, int RowSpan = 1, int ColumnSpan = 1)
{
    /// <summary>How many cells of the grid it takes.</summary>
    public int Area => RowSpan * ColumnSpan;
}

/// <summary>
/// A layout shape: a grid and the slots the cameras go into. It does not know which
/// cameras will go there: it is only geometry. The large slots come first, then the small ones in
/// reading order, so slot 0 is always the most prominent.
/// </summary>
/// <param name="NameSource">Gives the on-screen name, read when shown, in the interface language.</param>
/// <param name="Wide">True for the shapes meant for a wide screen (more columns than rows).</param>
public sealed record LayoutShape(string Id, Func<string> NameSource, int Rows, int Columns, IReadOnlyList<LayoutSlot> Slots, bool Wide = false)
{
    /// <summary>The on-screen name, in the interface language.</summary>
    public string Name => NameSource();

    /// <summary>True if the slot is "highlighted": larger than the smallest of the shape.</summary>
    public bool IsLarge(LayoutSlot slot) => slot.Area > Slots.Min(s => s.Area);

    /// <summary>How many highlighted slots the shape has.</summary>
    public int LargeSlots => Slots.Count(IsLarge);
}

/// <summary>
/// The catalog of the shapes the program offers: uniform grids, and grids with one or more
/// highlighted tiles and the others small around them, in two families (for normal screens and for
/// wide screens). The ids end up in the configuration: a shape can be
/// added, but an id already in use is never changed.
/// </summary>
public static class LayoutShapes
{
    /// <summary>All the shapes, in the order they are shown.</summary>
    public static IReadOnlyList<LayoutShape> All { get; } =
    [
        // The uniform grids are named by their size, the same in every language; the other names
        // are texts, read when they are shown
        Uniform("1x1", () => "1", 1, 1),
        Uniform("2x2", () => "2×2", 2, 2),
        WithLarge("1+5", () => LayoutsText.ShapeOneLargeFive, 3, 3, false, new LayoutSlot(0, 0, 2, 2)),
        WithLarge("1+7", () => LayoutsText.ShapeOneLargeSeven, 4, 4, false, new LayoutSlot(0, 0, 3, 3)),
        Uniform("3x3", () => "3×3", 3, 3),
        WithLarge("2+8", () => LayoutsText.ShapeTwoLargeEight, 4, 4, false, new LayoutSlot(0, 0, 2, 2), new LayoutSlot(0, 2, 2, 2)),
        WithLarge("1+12", () => LayoutsText.ShapeOneLargeCenterTwelve, 4, 4, false, new LayoutSlot(1, 1, 2, 2)),
        Uniform("4x4", () => "4×4", 4, 4),

        // For wide screens: three rows by four columns
        WithLarge("w1+3", () => LayoutsText.ShapeWideOneLargeThree, 3, 4, true, new LayoutSlot(0, 0, 3, 3)),
        WithLarge("w2+4", () => LayoutsText.ShapeWideTwoLargeFour, 3, 4, true, new LayoutSlot(0, 0, 2, 2), new LayoutSlot(0, 2, 2, 2)),
        // Four medium on the left and three small in a column on the right: the heights 1/2 and 1/3 need
        // six rows, the widths 3:3:2 eight columns
        new("w4+3", () => LayoutsText.ShapeWideFourMediumThree, 6, 8,
        [
            new(0, 0, 3, 3), new(0, 3, 3, 3), new(3, 0, 3, 3), new(3, 3, 3, 3),
            new(0, 6, 2, 2), new(2, 6, 2, 2), new(4, 6, 2, 2),
        ], Wide: true),
        WithLarge("w1+8", () => LayoutsText.ShapeWideOneLargeEight, 3, 4, true, new LayoutSlot(0, 0, 2, 2)),
        Uniform("3x4", () => LayoutsText.ShapeWideThreeByFour, 3, 4, wide: true),
    ];

    /// <summary>The shape with that id, or null.</summary>
    public static LayoutShape? Find(string? id) =>
        All.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal));

    /// <summary>Uniform grid: every slot one cell, in reading order.</summary>
    public static LayoutShape Uniform(string id, Func<string> name, int rows, int columns, bool wide = false) =>
        new(id, name, rows, columns, UnitSlots(rows, columns, []), wide);

    /// <summary>
    /// Grid with one or more large slots; the cells left free become small slots, in
    /// reading order.
    /// </summary>
    public static LayoutShape WithLarge(string id, Func<string> name, int rows, int columns, bool wide, params LayoutSlot[] large) =>
        new(id, name, rows, columns, [.. large, .. UnitSlots(rows, columns, large)], wide);

    private static List<LayoutSlot> UnitSlots(int rows, int columns, IReadOnlyList<LayoutSlot> taken)
    {
        var slots = new List<LayoutSlot>();
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < columns; c++)
            {
                if (!taken.Any(t => Covers(t, r, c))) slots.Add(new LayoutSlot(r, c));
            }
        }
        return slots;
    }

    /// <summary>True if the slot covers that cell of the grid.</summary>
    public static bool Covers(LayoutSlot slot, int row, int column) =>
        row >= slot.Row && row < slot.Row + slot.RowSpan && column >= slot.Column && column < slot.Column + slot.ColumnSpan;
}
