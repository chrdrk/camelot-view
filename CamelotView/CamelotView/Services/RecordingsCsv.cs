using System.Globalization;
using System.Text;
using CamelotView.Localization;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// L'elenco delle registrazioni come testo CSV, nella forma che Excel in italiano apre
/// direttamente: campi separati da punto e virgola, una riga per intervallo.
/// </summary>
public static class RecordingsCsv
{
    /// <summary>La riga dei nomi dei campi, nella lingua dell'interfaccia.</summary>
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

    /// <summary>Un campo di testo: tra virgolette se contiene il separatore, virgolette o un a capo.</summary>
    public static string Field(string value) =>
        value.AsSpan().IndexOfAny(";\"\r\n") >= 0 ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : value;
}
