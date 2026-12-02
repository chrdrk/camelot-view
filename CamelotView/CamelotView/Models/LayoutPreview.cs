namespace CamelotView.Models;

/// <summary>Un rettangolo della miniatura di una disposizione.</summary>
/// <param name="IsLarge">Posto in evidenza: più grande del più piccolo della disposizione.</param>
/// <param name="IsEmpty">Posto senza telecamera.</param>
public readonly record struct PreviewCell(int Row, int Column, int RowSpan, int ColumnSpan, bool IsLarge, bool IsEmpty);

/// <summary>
/// Ciò che serve per disegnare la miniatura di una disposizione: la griglia e i suoi rettangoli. Due
/// miniature con gli stessi rettangoli sono uguali, così chi le mostra rifà i controlli solo quando
/// cambiano davvero.
/// </summary>
public sealed record LayoutPreview(int Rows, int Columns, IReadOnlyList<PreviewCell> Cells)
{
    /// <summary>La forma del catalogo, con tutti i posti pieni.</summary>
    public static LayoutPreview FromShape(LayoutShape shape) => new(shape.Rows, shape.Columns,
        shape.Slots.Select(s => new PreviewCell(s.Row, s.Column, s.RowSpan, s.ColumnSpan, shape.IsLarge(s), false)).ToList());

    /// <summary>Una disposizione già calcolata: le celle senza telecamera sono vuote.</summary>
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
