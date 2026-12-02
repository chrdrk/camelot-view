using System.IO;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>The log lines: shape, levels, and no credentials ending up in them.</summary>
public class LogWriterTests
{
    private static readonly DateTime Noon = new(2025, 1, 2, 12, 34, 56, 789);

    private static (LogWriter Log, StringWriter Output) Create(LogLevel minimum = LogLevel.Info)
    {
        var output = new StringWriter();
        return (new LogWriter(output, () => Noon) { MinimumLevel = minimum }, output);
    }

    [Fact]
    public void A_line_says_when_at_what_level_and_who_writes()
    {
        var (log, output) = Create();

        log.Write(LogLevel.Info, "Playback", "Velocità x4");

        Assert.Equal("[12:34:56.789] INFO  [Playback] Velocità x4" + Environment.NewLine, output.ToString());
    }

    [Theory]
    [InlineData(LogLevel.Info, LogLevel.Debug, false)]
    [InlineData(LogLevel.Info, LogLevel.Info, true)]
    [InlineData(LogLevel.Info, LogLevel.Error, true)]
    [InlineData(LogLevel.Debug, LogLevel.Debug, true)]
    [InlineData(LogLevel.Warning, LogLevel.Info, false)]
    public void Below_the_minimum_level_nothing_is_written(LogLevel minimum, LogLevel level, bool written)
    {
        var (log, output) = Create(minimum);

        log.Write(level, "Test", "riga");

        Assert.Equal(written, output.ToString().Length > 0);
    }

    [Fact]
    public void An_error_carries_the_complete_exception()
    {
        var (log, output) = Create();

        log.Write(LogLevel.Error, "Recordings", "Ricerca fallita", new InvalidOperationException("dettaglio"));

        var text = output.ToString();
        Assert.Contains("ERRORE [Recordings] Ricerca fallita", text, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException: dettaglio", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Play rtsp://admin:segreto@192.0.2.10:554/ch01.264", "Play rtsp://***@192.0.2.10:554/ch01.264")]
    [InlineData("Play rtsp://admin@192.0.2.10/ch01.264 (da 0 s)", "Play rtsp://***@192.0.2.10/ch01.264 (da 0 s)")]
    [InlineData("due: rtsp://a:b@192.0.2.10/x e http://c:d@192.0.2.11/y", "due: rtsp://***@192.0.2.10/x e http://***@192.0.2.11/y")]
    [InlineData("rtsp://192.0.2.10:554/ch01.264", "rtsp://192.0.2.10:554/ch01.264")]             // nothing to remove
    [InlineData("scrivi a nome@example.com", "scrivi a nome@example.com")]                       // not an address with credentials
    [InlineData("rtsp://192.0.2.10/percorso@strano", "rtsp://192.0.2.10/percorso@strano")]       // the "@" in the path stays
    public void Credentials_in_addresses_are_removed(string message, string expected)
    {
        Assert.Equal(expected, LogWriter.MaskCredentials(message));
    }

    [Fact]
    public void Credentials_do_not_reach_the_log_not_even_inside_an_exception()
    {
        var (log, output) = Create();

        log.Write(LogLevel.Error, "Camera", "Apertura di rtsp://admin:segreto@192.0.2.10/ch01.264 fallita",
            new IOException("rtsp://admin:segreto@192.0.2.10/ch01.264 non risponde"));

        Assert.DoesNotContain("segreto", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("admin", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_closed_destination_does_not_stop_the_program()
    {
        var output = new StringWriter();
        var log = new LogWriter(output);
        output.Dispose();

        log.Write(LogLevel.Info, "Test", "riga");   // must not throw
    }
}
