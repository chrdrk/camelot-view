using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace CamelotView.Controls;

/// <summary>
/// A number becomes the "star" width of a <c>Grid</c> column: two columns with the weights
/// used/free draw a proportional bar. So the model gives only the numbers and the shape
/// of the bar stays in the view.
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
        throw new NotSupportedException("The width of a column does not go back to the model.");
}
