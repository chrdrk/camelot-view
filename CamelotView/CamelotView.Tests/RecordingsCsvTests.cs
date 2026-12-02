using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>L'elenco delle registrazioni esportato in CSV.</summary>
public class RecordingsCsvTests
{
    private static RecordingSegment Segment(string name, int startMinute, int endMinute, RecordingType type = RecordingType.Regular) => new()
    {
        Channel = 3,
        ChannelName = name,
        Date = new DateOnly(2025, 1, 2),
        Start = TimeSpan.FromMinutes(startMinute),
        End = TimeSpan.FromMinutes(endMinute),
        Type = type
    };

    [Fact]
    public void Una_riga_per_intervallo_dopo_l_intestazione()
    {
        var lines = RecordingsCsv.Build([Segment("Ingresso", 60, 125), Segment("Ingresso", 600, 601)])
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, lines.Length);
        Assert.Equal(RecordingsCsv.Header, lines[0]);
        Assert.StartsWith("2025-01-02;3;Ingresso;01:00:00;02:05:00;01:05:00;", lines[1], StringComparison.Ordinal);
        Assert.StartsWith("2025-01-02;3;Ingresso;10:00:00;10:01:00;00:01:00;", lines[2], StringComparison.Ordinal);
    }

    [Fact]
    public void Un_elenco_vuoto_dà_solo_l_intestazione()
    {
        Assert.Equal(RecordingsCsv.Header + Environment.NewLine, RecordingsCsv.Build([]));
    }

    [Theory]
    [InlineData("Ingresso", "Ingresso")]
    [InlineData("Cortile; lato nord", "\"Cortile; lato nord\"")]              // contiene il separatore
    [InlineData("Porta \"A\"", "\"Porta \"\"A\"\"\"")]                          // le virgolette si raddoppiano
    [InlineData("due\nrighe", "\"due\nrighe\"")]                            // un a capo non deve spezzare la riga
    [InlineData("", "")]
    public void I_campi_con_caratteri_speciali_vanno_tra_virgolette(string value, string expected)
    {
        Assert.Equal(expected, RecordingsCsv.Field(value));
    }

    [Fact]
    public void Il_nome_con_il_separatore_non_sposta_le_colonne()
    {
        var line = RecordingsCsv.Build([Segment("Cortile; lato nord", 0, 1)]).Split(Environment.NewLine)[1];

        Assert.Contains(";\"Cortile; lato nord\";00:00:00;", line, StringComparison.Ordinal);
    }
}
