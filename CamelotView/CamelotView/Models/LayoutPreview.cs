namespace CamelotView.Models;

/// <summary>A rectangle of the thumbnail of a layout.</summary>
/// <param name="IsLarge">Highlighted slot: larger than the smallest of the layout.</param>
/// <param name="IsEmpty">Slot without a camera.</param>
public readonly record struct PreviewCell(int Row, int Column, int RowSpan, int ColumnSpan, bool IsLarge, bool IsEmpty);

/// <summary>
/// What it takes to draw the thumbnail of a layout: the grid and its rectangles. Two
/// thumbnails with the same rectangles are equal, so whoever shows them rebuilds the controls only when
/// they really change.
/// </summary>
public sealed record LayoutPreview(int Rows, int Columns, IReadOnlyList<PreviewCell> Cells)
{
    /// <summary>The catalog shape, with every slot filled.</summary>
    public static LayoutPreview FromShape(LayoutShape shape) => new(shape.Rows, shape.Columns,
        shape.Slots.Select(s => new PreviewCell(s.Row, s.Column, s.RowSpan, s.ColumnSpan, shape.IsLarge(s), false)).ToList());

    /// <summary>A layout already computed: the cells without a camera are empty.</summary>
    public static LayoutPreview FromDefinition(LayoutDefinition layout)
    {
        int smallest = layout.Cells.Count == 0 ? 1 : layout.Cells.Min(c => c.RowSpan * c.ColumnSpan);
        return new(Math.Max(1, layout.Rows), Math.Max(1, layout.Columns), layout.Cells
            .Select(c => new PreviewCell(c.Row, c.Column, c.RowSpan, c.ColumnSpan, c.RowSpan * c.ColumnSpan > smallest, c.CameraChannel == null))
            .ToList());
    }

    public bool Equals(LayoutPreview? other) =>
        other != null && Rows == other.Rows && Columns == other.Columns && Cells.SequenceEqual(other.Cells);

    public override int GetHashCode() => HashCode.Combine(Rows, Columns, Cells.Count);
}
