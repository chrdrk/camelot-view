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
        var (log, output) = Create(LogLevel.Debug);

        foreach (var level in new[] { LogLevel.Debug, LogLevel.Info, LogLevel.Warning, LogLevel.Error })
            log.Write(level, "Playback", "Speed x4");

        // Every level name is five characters wide: the columns that follow stay aligned
        string nl = Environment.NewLine;
        Assert.Equal(
            "[12:34:56.789] DEBUG [Playback] Speed x4" + nl +
            "[12:34:56.789] INFO  [Playback] Speed x4" + nl +
            "[12:34:56.789] WARN  [Playback] Speed x4" + nl +
            "[12:34:56.789] ERROR [Playback] Speed x4" + nl,
            output.ToString());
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

        log.Write(level, "Test", "line");

        Assert.Equal(written, output.ToString().Length > 0);
    }

    [Fact]
    public void An_error_carries_the_complete_exception()
    {
        var (log, output) = Create();

        log.Write(LogLevel.Error, "Recordings", "Search failed", new InvalidOperationException("detail"));

        var text = output.ToString();
        Assert.Contains("ERROR [Recordings] Search failed", text, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException: detail", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Play rtsp://admin:segreto@192.0.2.10:554/ch01.264", "Play rtsp://***@192.0.2.10:554/ch01.264")]
    [InlineData("Play rtsp://admin@192.0.2.10/ch01.264 (from 0 s)", "Play rtsp://***@192.0.2.10/ch01.264 (from 0 s)")]
    [InlineData("two: rtsp://a:b@192.0.2.10/x and http://c:d@192.0.2.11/y", "two: rtsp://***@192.0.2.10/x and http://***@192.0.2.11/y")]
    [InlineData("rtsp://192.0.2.10:554/ch01.264", "rtsp://192.0.2.10:554/ch01.264")]             // nothing to remove
    [InlineData("write to name@example.com", "write to name@example.com")]                       // not an address with credentials
    [InlineData("rtsp://192.0.2.10/path@odd", "rtsp://192.0.2.10/path@odd")]       // the "@" in the path stays
    public void Credentials_in_addresses_are_removed(string message, string expected)
    {
        Assert.Equal(expected, LogWriter.MaskCredentials(message));
    }

    [Theory]
    [InlineData("""Login response: {"Result":0,"Data":{"ChanNum":4,"SerialNumber":"FINTO-0001","HttpPort":80}}""",
                """Login response: {"Result":0,"Data":{"ChanNum":4,"SerialNumber":"***","HttpPort":80}}""")]
    [InlineData("""{"serialNo" : "ABC123", "Name":"Gate"}""", """{"serialNo" : "***", "Name":"Gate"}""")]
    [InlineData("""{"ChanNum":4,"Name":"Serial port"}""", """{"ChanNum":4,"Name":"Serial port"}""")]   // a value, not a field
    [InlineData("Seek 348 s at 09:21:31", "Seek 348 s at 09:21:31")]                                    // a time is not an address
    public void Serial_numbers_in_a_response_are_removed(string message, string expected)
    {
        Assert.Equal(expected, LogWriter.MaskDeviceIdentifiers(message));
    }

    [Theory]
    [InlineData(":")]
    [InlineData("-")]
    public void Physical_addresses_are_removed(string separator)
    {
        // Built here: the repository holds no physical address, not even a made-up one
        var address = string.Join(separator, "0A", "1b", "2C", "3d", "4E", "5f");

        Assert.Equal("""{"Mac":"**:**:**:**:**:**"} ok""", LogWriter.MaskDeviceIdentifiers($$"""{"Mac":"{{address}}"} ok"""));
    }

    [Fact]
    public void Device_identifiers_do_not_reach_the_log_not_even_inside_an_exception()
    {
        var (log, output) = Create();

        log.Write(LogLevel.Warning, "NvrApi", """frmUserLogin: {"SerialNumber":"FINTO-0001"}""",
            new IOException("""unexpected {"SerialNumber":"FINTO-0002"}"""));

        Assert.DoesNotContain("FINTO", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Credentials_do_not_reach_the_log_not_even_inside_an_exception()
    {
        var (log, output) = Create();

        log.Write(LogLevel.Error, "Camera", "Opening rtsp://admin:segreto@192.0.2.10/ch01.264 failed",
            new IOException("rtsp://admin:segreto@192.0.2.10/ch01.264 does not respond"));

        Assert.DoesNotContain("segreto", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("admin", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_closed_destination_does_not_stop_the_program()
    {
        var output = new StringWriter();
        var log = new LogWriter(output);
        output.Dispose();

        log.Write(LogLevel.Info, "Test", "line");   // must not throw
    }
}
