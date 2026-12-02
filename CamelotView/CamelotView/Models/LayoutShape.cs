namespace CamelotView.Models;

/// <summary>Un posto dentro una forma: dove sta nella griglia e quante caselle occupa.</summary>
public readonly record struct LayoutSlot(int Row, int Column, int RowSpan = 1, int ColumnSpan = 1)
{
    /// <summary>Quante caselle della griglia occupa.</summary>
    public int Area => RowSpan * ColumnSpan;
}

/// <summary>
/// Una forma di disposizione: una griglia e i posti in cui si mettono le telecamere. Non sa quali
/// telecamere ci andranno: è solo geometria. I posti grandi vengono per primi, poi i piccoli in
/// ordine di lettura, così il posto 0 è sempre il più in evidenza.
/// </summary>
/// <param name="Wide">Vero per le forme pensate per uno schermo largo (più colonne che righe).</param>
public sealed record LayoutShape(string Id, string Name, int Rows, int Columns, IReadOnlyList<LayoutSlot> Slots, bool Wide = false)
{
    /// <summary>Vero se il posto è «in evidenza»: più grande del più piccolo della forma.</summary>
    public bool IsLarge(LayoutSlot slot) => slot.Area > Slots.Min(s => s.Area);

    /// <summary>Quanti posti in evidenza ha la forma.</summary>
    public int LargeSlots => Slots.Count(IsLarge);
}

/// <summary>
/// Il catalogo delle forme che il programma propone: griglie uniformi, e griglie con uno o più
/// riquadri in evidenza e gli altri piccoli attorno, in due famiglie (per schermi normali e per
/// schermi larghi). Gli identificativi finiscono nella configurazione: una forma si può
/// aggiungere, ma un identificativo già usato non si cambia.
/// </summary>
public static class LayoutShapes
{
    /// <summary>Tutte le forme, nell'ordine in cui vanno mostrate.</summary>
    public static IReadOnlyList<LayoutShape> All { get; } =
    [
        Uniform("1x1", "1", 1, 1),
        Uniform("2x2", "2×2", 2, 2),
        WithLarge("1+5", "1 grande + 5", 3, 3, false, new LayoutSlot(0, 0, 2, 2)),
        WithLarge("1+7", "1 grande + 7", 4, 4, false, new LayoutSlot(0, 0, 3, 3)),
        Uniform("3x3", "3×3", 3, 3),
        WithLarge("2+8", "2 grandi + 8", 4, 4, false, new LayoutSlot(0, 0, 2, 2), new LayoutSlot(0, 2, 2, 2)),
        WithLarge("1+12", "1 grande al centro + 12", 4, 4, false, new LayoutSlot(1, 1, 2, 2)),
        Uniform("4x4", "4×4", 4, 4),

        // Per schermi larghi: tre righe per quattro colonne
        WithLarge("w1+3", "Largo: 1 grande + 3", 3, 4, true, new LayoutSlot(0, 0, 3, 3)),
        WithLarge("w2+4", "Largo: 2 grandi + 4", 3, 4, true, new LayoutSlot(0, 0, 2, 2), new LayoutSlot(0, 2, 2, 2)),
        // Quattro medi a sinistra e tre piccoli in colonna a destra: le altezze 1/2 e 1/3 vogliono
        // sei righe, le larghezze 3:3:2 otto colonne
        new("w4+3", "Largo: 4 medi + 3", 6, 8,
        [
            new(0, 0, 3, 3), new(0, 3, 3, 3), new(3, 0, 3, 3), new(3, 3, 3, 3),
            new(0, 6, 2, 2), new(2, 6, 2, 2), new(4, 6, 2, 2),
        ], Wide: true),
        WithLarge("w1+8", "Largo: 1 grande + 8", 3, 4, true, new LayoutSlot(0, 0, 2, 2)),
        Uniform("3x4", "Largo: 3×4", 3, 4, wide: true),
    ];

    /// <summary>La forma con quell'identificativo, o null.</summary>
    public static LayoutShape? Find(string? id) =>
        All.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal));

    /// <summary>Griglia uniforme: tutti i posti di una casella, in ordine di lettura.</summary>
    public static LayoutShape Uniform(string id, string name, int rows, int columns, bool wide = false) =>
        new(id, name, rows, columns, UnitSlots(rows, columns, []), wide);

    /// <summary>
    /// Griglia con uno o più posti grandi; le caselle rimaste libere diventano posti piccoli, in
    /// ordine di lettura.
    /// </summary>
    public static LayoutShape WithLarge(string id, string name, int rows, int columns, bool wide, params LayoutSlot[] large) =>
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

    /// <summary>Vero se il posto copre quella casella della griglia.</summary>
    public static bool Covers(LayoutSlot slot, int row, int column) =>
        row >= slot.Row && row < slot.Row + slot.RowSpan && column >= slot.Column && column < slot.Column + slot.ColumnSpan;
}
