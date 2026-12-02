using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>The list of recordings exported to CSV.</summary>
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
    public void One_line_per_interval_after_the_header()
    {
        var lines = RecordingsCsv.Build([Segment("Ingresso", 60, 125), Segment("Ingresso", 600, 601)])
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, lines.Length);
        Assert.Equal(RecordingsCsv.Header, lines[0]);
        Assert.StartsWith("2025-01-02;3;Ingresso;01:00:00;02:05:00;01:05:00;", lines[1], StringComparison.Ordinal);
        Assert.StartsWith("2025-01-02;3;Ingresso;10:00:00;10:01:00;00:01:00;", lines[2], StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_list_gives_only_the_header()
    {
        Assert.Equal(RecordingsCsv.Header + Environment.NewLine, RecordingsCsv.Build([]));
    }

    [Theory]
    [InlineData("Ingresso", "Ingresso")]
    [InlineData("Cortile; lato nord", "\"Cortile; lato nord\"")]              // contains the separator
    [InlineData("Porta \"A\"", "\"Porta \"\"A\"\"\"")]                          // quotes are doubled
    [InlineData("due\nrighe", "\"due\nrighe\"")]                            // a line break must not split the line
    [InlineData("", "")]
    public void Fields_with_special_characters_go_in_quotes(string value, string expected)
    {
        Assert.Equal(expected, RecordingsCsv.Field(value));
    }

    [Fact]
    public void The_name_with_the_separator_does_not_shift_the_columns()
    {
        var line = RecordingsCsv.Build([Segment("Cortile; lato nord", 0, 1)]).Split(Environment.NewLine)[1];

        Assert.Contains(";\"Cortile; lato nord\";00:00:00;", line, StringComparison.Ordinal);
    }
}
