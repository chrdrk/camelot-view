using System.Globalization;
using System.Text;
using CamelotView.Localization;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// The list of the recordings as CSV text, in the form that Excel in Italian opens
/// directly: fields separated by semicolons, one row per range.
/// </summary>
public static class RecordingsCsv
{
    /// <summary>The row of the field names, in the language of the interface.</summary>
    public static string Header => RecordingsText.CsvHeader;

    public static string Build(IEnumerable<RecordingSegment> segments)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Header);
        foreach (var s in segments)
        {
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"{s.Date:yyyy-MM-dd};{s.Channel};{Field(s.ChannelName)};{s.Start:hh\\:mm\\:ss};{s.End:hh\\:mm\\:ss};{s.Duration:hh\\:mm\\:ss};{Field(s.TypeLabel)}");
        }
        return sb.ToString();
    }

    /// <summary>A text field: in quotes if it contains the separator, quotes or a line break.</summary>
    public static string Field(string value) =>
        value.AsSpan().IndexOfAny(";\"\r\n") >= 0 ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : value;
}
