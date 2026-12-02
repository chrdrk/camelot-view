using System.Windows;
using System.Windows.Media;
using CamelotView.Models;
using CamelotView.Themes;

namespace CamelotView.Controls;

/// <summary>
/// La miniatura di una disposizione: i suoi rettangoli su fondo scuro, i posti in evidenza nel
/// colore dell'accento, gli altri grigi, quelli senza telecamera solo contornati. Colori dal tema.
/// Si disegna su qualunque fondo (anche su un pulsante selezionato) perché ha il suo.
/// </summary>
public sealed class LayoutThumbnail : FrameworkElement
{
    public static readonly DependencyProperty PreviewProperty = DependencyProperty.Register(
        nameof(Preview), typeof(LayoutPreview), typeof(LayoutThumbnail),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public LayoutPreview? Preview
    {
        get => (LayoutPreview?)GetValue(PreviewProperty);
        set => SetValue(PreviewProperty, value);
    }

    /// <summary>Spazio fra un rettangolo e l'altro, in unità indipendenti dal dispositivo.</summary>
    private const double Gap = 1;

    protected override void OnRender(DrawingContext drawingContext)
    {
        var preview = Preview;
        double width = ActualWidth, height = ActualHeight;
        if (preview == null || width <= 0 || height <= 0) return;

        drawingContext.DrawRectangle(ThemeBrushes.BgWindow, null, new Rect(0, 0, width, height));
        double cellWidth = (width - Gap) / preview.Columns, cellHeight = (height - Gap) / preview.Rows;
        var outline = new Pen(ThemeBrushes.FgMuted, 1);

        foreach (var cell in preview.Cells)
        {
            var rect = new Rect(Gap + cell.Column * cellWidth, Gap + cell.Row * cellHeight,
                cell.ColumnSpan * cellWidth - Gap, cell.RowSpan * cellHeight - Gap);
            if (rect.Width <= 0 || rect.Height <= 0) continue;

            if (cell.IsEmpty)
            {
                rect.Inflate(-0.5, -0.5);
                if (rect.Width > 0 && rect.Height > 0) drawingContext.DrawRectangle(null, outline, rect);
            }
            else
            {
                drawingContext.DrawRectangle(cell.IsLarge ? ThemeBrushes.AccentHover : ThemeBrushes.FgMuted, null, rect);
            }
        }
    }
}
