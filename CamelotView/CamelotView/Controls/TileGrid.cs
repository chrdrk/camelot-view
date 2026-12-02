using System.Windows;
using System.Windows.Controls;
using CamelotView.Models;
using CamelotView.Themes;

namespace CamelotView.Controls;

/// <summary>
/// La meccanica della griglia dei riquadri: righe e colonne uguali, un elemento per cella, celle
/// vuote dove la disposizione non ha una telecamera. Non sa niente di telecamere né di flussi.
/// </summary>
public static class TileGrid
{
    /// <summary>Rifà righe e colonne, tutte della stessa misura.</summary>
    public static void SetSize(Grid grid, int rows, int columns)
    {
        grid.RowDefinitions.Clear();
        grid.ColumnDefinitions.Clear();
        for (int i = 0; i < rows; i++)
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < columns; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
    }

    /// <summary>Mette un elemento nella cella indicata, con le righe e le colonne che occupa.</summary>
    public static void Place(UIElement element, CellDefinition cell)
    {
        Grid.SetRow(element, cell.Row);
        Grid.SetColumn(element, cell.Column);
        Grid.SetRowSpan(element, cell.RowSpan);
        Grid.SetColumnSpan(element, cell.ColumnSpan);
    }

    /// <summary>Scambia di posto due elementi che occupano celle della stessa misura.</summary>
    public static void Swap(UIElement first, UIElement second)
    {
        int row = Grid.GetRow(first), column = Grid.GetColumn(first);
        Grid.SetRow(first, Grid.GetRow(second));
        Grid.SetColumn(first, Grid.GetColumn(second));
        Grid.SetRow(second, row);
        Grid.SetColumn(second, column);
    }

    /// <summary>Aggiunge il riempitivo di una cella senza telecamera e lo ritorna, per poterlo togliere.</summary>
    public static Border AddEmpty(Grid grid, CellDefinition cell)
    {
        var empty = new Border { Background = ThemeBrushes.BgWindow, Margin = new Thickness(2) };
        Place(empty, cell);
        grid.Children.Add(empty);
        return empty;
    }
}
