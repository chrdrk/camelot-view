using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace CamelotView.Controls;

/// <summary>
/// Un numero diventa la larghezza «a stella» di una colonna di <c>Grid</c>: due colonne con i pesi
/// occupato/libero disegnano una barra proporzionale. Così il modello dà solo i numeri e la forma
/// della barra resta nella vista.
/// </summary>
[ValueConversion(typeof(double), typeof(GridLength))]
public sealed class StarLengthConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var weight = value is IConvertible number ? number.ToDouble(CultureInfo.InvariantCulture) : 0;
        return new GridLength(Math.Max(0, weight), GridUnitType.Star);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("La larghezza di una colonna non torna al modello.");
}
