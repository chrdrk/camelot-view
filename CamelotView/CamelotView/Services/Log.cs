using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CamelotView.Services;

/// <summary>How much a log line matters.</summary>
public enum LogLevel
{
    /// <summary>Detail useful only to whoever investigates (clicks, internal steps): written only with <c>--verbose</c>.</summary>
    Debug,

    /// <summary>What the program is doing.</summary>
    Info,

    /// <summary>Something did not go as expected, but the program carried on.</summary>
    Warning,

    /// <summary>An operation failed.</summary>
    Error
}

/// <summary>
/// Writes the log lines to a target: time, level, who writes, message.
/// Removes from every line the credentials that appear in addresses (rtsp://user:password@…)
/// and what identifies a device (serial numbers in the responses, physical addresses), so no
/// call can write them by mistake and a log can be attached to a public report as it is.
/// It stands on its own, without global state, so it can be tested.
/// </summary>
public sealed partial class LogWriter
{
    private readonly TextWriter _target;
    private readonly Func<DateTime> _now;
    private readonly object _lock = new();

    public LogWriter(TextWriter target, Func<DateTime>? now = null)
    {
        _target = target;
        _now = now ?? (() => DateTime.Now);
    }

    /// <summary>Lines below this level are not written.</summary>
    public LogLevel MinimumLevel { get; set; } = LogLevel.Info;

    [GeneratedRegex(@"(\b[a-zA-Z][a-zA-Z0-9+.-]*://)[^/@\s""']+@")]
    private static partial Regex Credentials();

    /// <summary>The address without the "user:password@" part.</summary>
    public static string MaskCredentials(string text) => Credentials().Replace(text, "$1***@");

    // The value of a JSON field whose name contains "serial" ("SerialNumber":"…")
    [GeneratedRegex(@"(""\w*serial\w*""\s*:\s*"")[^""]*("")", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SerialNumbers();

    [GeneratedRegex(@"\b(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b")]
    private static partial Regex PhysicalAddresses();

    /// <summary>
    /// The text without what identifies a device: the serial numbers in the JSON of a
    /// response and the physical addresses of the network cards.
    /// </summary>
    public static string MaskDeviceIdentifiers(string text) =>
        PhysicalAddresses().Replace(SerialNumbers().Replace(text, "$1***$2"), "**:**:**:**:**:**");

    private static string Masked(string text) => MaskDeviceIdentifiers(MaskCredentials(text));

    public void Write(LogLevel level, string source, string message, Exception? exception = null)
    {
        if (level < MinimumLevel) return;

        var label = level switch
        {
            LogLevel.Debug => "DEBUG",
            LogLevel.Info => "INFO ",
            LogLevel.Warning => "WARN ",
            _ => "ERROR"
        };
        var text = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"[{_now():HH:mm:ss.fff}] {label} [{source}] ")
            .Append(Masked(message));
        if (exception != null)
            text.Append(Environment.NewLine).Append(Masked(exception.ToString()));

        var line = text.ToString();
        lock (_lock)
        {
            try
            {
                _target.WriteLine(line);
                if (Debugger.IsAttached) Trace.WriteLine(line);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // An error writing to the log must not stop the program
            }
        }
    }
}

/// <summary>
/// The program's log: one file per day in the log folder, kept for a week.
/// Every line says who writes (<c>source</c>: the component name) and at which level. All the
/// code writes through here, never with <c>Console.WriteLine</c>.
/// </summary>
public static class Log
{
    // Until Initialize opens the file (or in tests and tools, which do not call it)
    // the lines go to the process's standard output
    private static LogWriter _writer = new(Console.Out);

    /// <summary>
    /// Folder in which the log files are written. The usual one, unless the start-up names
    /// another (<c>--log-dir</c>: used by the tests, so as not to write into the user's log).
    /// </summary>
    public static string LogDirectory { get; private set; } =
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CamelotView",
            "logs");

    /// <summary>Path of the log file open in the current session (null if not initialized).</summary>
    public static string? CurrentLogFile { get; private set; }

    /// <summary>Lines below this level are not written. By default <see cref="LogLevel.Info"/>.</summary>
    public static LogLevel MinimumLevel
    {
        get => _writer.MinimumLevel;
        set => _writer.MinimumLevel = value;
    }

    /// <summary>
    /// Opens the day's file and from then on writes into it. If it cannot, the program starts
    /// anyway, without a log file.
    /// </summary>
    /// <param name="directory">Another folder for the files, or null for the usual one.</param>
    public static void Initialize(string? directory = null)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(directory)) LogDirectory = Path.GetFullPath(directory);
            Directory.CreateDirectory(LogDirectory);
            DeleteOldFiles();

            var logPath = Path.Combine(LogDirectory, $"camelotview-{DateTime.Now:yyyyMMdd}.log");

            // Appending; FileShare.Read lets the file be opened in an editor while the program runs
            var stream = new FileStream(logPath, FileMode.Append, FileAccess.Write, FileShare.Read);
            var file = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true };

            _writer = new LogWriter(file) { MinimumLevel = _writer.MinimumLevel };
            CurrentLogFile = logPath;

            // What someone else writes to the process's output ends up in the log
            Console.SetOut(new ConsoleToLog());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        {
            // The program must start even without a log
        }
    }

    private static void DeleteOldFiles()
    {
        var cutoff = DateTime.Now.AddDays(-7);
        foreach (var file in Directory.GetFiles(LogDirectory, "*.log"))
        {
            try
            {
                if (File.GetLastWriteTime(file) < cutoff)
                    File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file that cannot be deleted stays there
            }
        }
    }

    public static void Debug(string source, string message) => _writer.Write(LogLevel.Debug, source, message);

    public static void Info(string source, string message) => _writer.Write(LogLevel.Info, source, message);

    public static void Warning(string source, string message, Exception? exception = null) =>
        _writer.Write(LogLevel.Warning, source, message, exception);

    public static void Error(string source, string message, Exception? exception = null) =>
        _writer.Write(LogLevel.Error, source, message, exception);

    /// <summary>
    /// Receives what is written to the process's output (for example by a library) and
    /// carries it into the log, one line at a time.
    /// </summary>
    private sealed class ConsoleToLog : TextWriter
    {
        private readonly StringBuilder _buffer = new();
        private readonly object _lock = new();

        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value)
        {
            lock (_lock)
            {
                if (value == '\n') FlushLine();
                else if (value != '\r') _buffer.Append(value);
            }
        }

        public override void Write(string? value)
        {
            if (value is null) return;
            lock (_lock)
            {
                foreach (var ch in value)
                {
                    if (ch == '\n') FlushLine();
                    else if (ch != '\r') _buffer.Append(ch);
                }
            }
        }

        public override void WriteLine(string? value)
        {
            Write(value);
            lock (_lock) FlushLine();
        }

        private void FlushLine()
        {
            var line = _buffer.ToString();
            _buffer.Clear();
            Info("Console", line);
        }
    }
}
