using System.Windows;
using System.Windows.Controls;

namespace CamelotView.Controls;

/// <summary>
/// Una griglia di righe e colonne uguali in cui ogni elemento dice da sé dove sta e quante caselle
/// occupa (proprietà associate <c>Row</c>, <c>Column</c>, <c>RowSpan</c>, <c>ColumnSpan</c>). Serve
/// come pannello di un elenco collegato ai dati, dove una <see cref="Grid"/> non può avere righe e
/// colonne decise dal modello: lo schema dei posti nell'editor delle disposizioni.
/// </summary>
public sealed class SlotPanel : Panel
{
    public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(
        nameof(Rows), typeof(int), typeof(SlotPanel), new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(
        nameof(Columns), typeof(int), typeof(SlotPanel), new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty RowProperty = Attached("Row", 0);
    public static readonly DependencyProperty ColumnProperty = Attached("Column", 0);
    public static readonly DependencyProperty RowSpanProperty = Attached("RowSpan", 1);
    public static readonly DependencyProperty ColumnSpanProperty = Attached("ColumnSpan", 1);

    private static DependencyProperty Attached(string name, int defaultValue) => DependencyProperty.RegisterAttached(
        name, typeof(int), typeof(SlotPanel), new FrameworkPropertyMetadata(defaultValue, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public int Rows
    {
        get => (int)GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    public int Columns
    {
        get => (int)GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    public static int GetRow(UIElement element) => (int)element.GetValue(RowProperty);
    public static void SetRow(UIElement element, int value) => element.SetValue(RowProperty, value);
    public static int GetColumn(UIElement element) => (int)element.GetValue(ColumnProperty);
    public static void SetColumn(UIElement element, int value) => element.SetValue(ColumnProperty, value);
    public static int GetRowSpan(UIElement element) => (int)element.GetValue(RowSpanProperty);
    public static void SetRowSpan(UIElement element, int value) => element.SetValue(RowSpanProperty, value);
    public static int GetColumnSpan(UIElement element) => (int)element.GetValue(ColumnSpanProperty);
    public static void SetColumnSpan(UIElement element, int value) => element.SetValue(ColumnSpanProperty, value);

    /// <summary>La misura di una casella; senza limiti (dentro uno scorrimento) quella che serve al più grande.</summary>
    private Size CellSize(Size available)
    {
        int rows = Math.Max(1, Rows), columns = Math.Max(1, Columns);
        double width = double.IsInfinity(available.Width) ? double.NaN : available.Width / columns;
        double height = double.IsInfinity(available.Height) ? double.NaN : available.Height / rows;
        return new Size(double.IsNaN(width) ? 0 : width, double.IsNaN(height) ? 0 : height);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        int rows = Math.Max(1, Rows), columns = Math.Max(1, Columns);
        var cell = CellSize(availableSize);
        double neededWidth = 0, neededHeight = 0;
        foreach (UIElement child in InternalChildren)
        {
            double spanWidth = cell.Width > 0 ? cell.Width * GetColumnSpan(child) : double.PositiveInfinity;
            double spanHeight = cell.Height > 0 ? cell.Height * GetRowSpan(child) : double.PositiveInfinity;
            child.Measure(new Size(spanWidth, spanHeight));
            neededWidth = Math.Max(neededWidth, child.DesiredSize.Width / Math.Max(1, GetColumnSpan(child)));
            neededHeight = Math.Max(neededHeight, child.DesiredSize.Height / Math.Max(1, GetRowSpan(child)));
        }
        return new Size(
            double.IsInfinity(availableSize.Width) ? neededWidth * columns : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? neededHeight * rows : availableSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double cellWidth = finalSize.Width / Math.Max(1, Columns), cellHeight = finalSize.Height / Math.Max(1, Rows);
        foreach (UIElement child in InternalChildren)
        {
            child.Arrange(new Rect(GetColumn(child) * cellWidth, GetRow(child) * cellHeight,
                GetColumnSpan(child) * cellWidth, GetRowSpan(child) * cellHeight));
        }
        return finalSize;
    }
}
