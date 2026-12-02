using System.Windows;
using System.Windows.Controls;
using CamelotView.Models;
using CamelotView.Themes;

namespace CamelotView.Controls;

/// <summary>
/// The mechanics of the tile grid: equal rows and columns, one element per cell, empty cells
/// where the layout has no camera. It knows nothing about cameras or streams.
/// </summary>
public static class TileGrid
{
    /// <summary>Rebuilds rows and columns, all of the same size.</summary>
    public static void SetSize(Grid grid, int rows, int columns)
    {
        grid.RowDefinitions.Clear();
        grid.ColumnDefinitions.Clear();
        for (int i = 0; i < rows; i++)
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < columns; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
    }

    /// <summary>Puts an element in the given cell, with the rows and columns it spans.</summary>
    public static void Place(UIElement element, CellDefinition cell)
    {
        Grid.SetRow(element, cell.Row);
        Grid.SetColumn(element, cell.Column);
        Grid.SetRowSpan(element, cell.RowSpan);
        Grid.SetColumnSpan(element, cell.ColumnSpan);
    }

    /// <summary>Swaps the places of two elements that occupy cells of the same size.</summary>
    public static void Swap(UIElement first, UIElement second)
    {
        int row = Grid.GetRow(first), column = Grid.GetColumn(first);
        Grid.SetRow(first, Grid.GetRow(second));
        Grid.SetColumn(first, Grid.GetColumn(second));
        Grid.SetRow(second, row);
        Grid.SetColumn(second, column);
    }

    /// <summary>Adds the filler of a cell without a camera and returns it, so it can be removed.</summary>
    public static Border AddEmpty(Grid grid, CellDefinition cell)
    {
        var empty = new Border { Background = ThemeBrushes.BgWindow, Margin = new Thickness(2) };
        Place(empty, cell);
        grid.Children.Add(empty);
        return empty;
    }
}
