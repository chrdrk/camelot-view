using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CamelotView.Services;

/// <summary>Quanto conta una riga del registro.</summary>
public enum LogLevel
{
    /// <summary>Dettaglio utile solo a chi indaga (clic, passi interni): scritto solo con <c>--verbose</c>.</summary>
    Debug,

    /// <summary>Cosa sta facendo il programma.</summary>
    Info,

    /// <summary>Qualcosa non è andato come previsto, ma il programma ha continuato.</summary>
    Warning,

    /// <summary>Un'operazione è fallita.</summary>
    Error
}

/// <summary>
/// Scrive le righe del registro su una destinazione: ora, livello, chi scrive, messaggio.
/// Toglie da ogni riga le credenziali che compaiono negli indirizzi (rtsp://utente:password@…),
/// così nessuna chiamata può scriverle per sbaglio. Sta a sé, senza stato globale, per poterla provare.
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

    /// <summary>Le righe sotto questo livello non vengono scritte.</summary>
    public LogLevel MinimumLevel { get; set; } = LogLevel.Info;

    [GeneratedRegex(@"(\b[a-zA-Z][a-zA-Z0-9+.-]*://)[^/@\s""']+@")]
    private static partial Regex Credentials();

    /// <summary>L'indirizzo senza la parte «utente:password@».</summary>
    public static string MaskCredentials(string text) => Credentials().Replace(text, "$1***@");

    public void Write(LogLevel level, string source, string message, Exception? exception = null)
    {
        if (level < MinimumLevel) return;

        var label = level switch
        {
            LogLevel.Debug => "DEBUG",
            LogLevel.Info => "INFO ",
            LogLevel.Warning => "AVVISO",
            _ => "ERRORE"
        };
        var text = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"[{_now():HH:mm:ss.fff}] {label} [{source}] ")
            .Append(MaskCredentials(message));
        if (exception != null)
            text.Append(Environment.NewLine).Append(MaskCredentials(exception.ToString()));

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
                // Un errore di scrittura sul registro non deve fermare il programma
            }
        }
    }
}

/// <summary>
/// Il registro del programma: un file al giorno nella cartella dei log, tenuto per una settimana.
/// Ogni riga dice chi scrive (<c>source</c>: il nome del componente) e con che livello. Tutto il
/// codice scrive da qui, mai con <c>Console.WriteLine</c>.
/// </summary>
public static class Log
{
    // Finché Initialize non apre il file (o nei test e negli strumenti, che non lo chiamano)
    // le righe vanno sull'uscita normale del processo
    private static LogWriter _writer = new(Console.Out);

    /// <summary>
    /// Cartella in cui vengono scritti i file di log. Quella solita, salvo che l'avvio ne indichi
    /// un'altra (<c>--log-dir</c>: serve alle prove, per non scrivere nel registro dell'utente).
    /// </summary>
    public static string LogDirectory { get; private set; } =
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CamelotView",
            "logs");

    /// <summary>Percorso del file di log aperto nella sessione corrente (null se non inizializzato).</summary>
    public static string? CurrentLogFile { get; private set; }

    /// <summary>Le righe sotto questo livello non vengono scritte. Di serie <see cref="LogLevel.Info"/>.</summary>
    public static LogLevel MinimumLevel
    {
        get => _writer.MinimumLevel;
        set => _writer.MinimumLevel = value;
    }

    /// <summary>
    /// Apre il file del giorno e da lì in poi ci scrive. Se non ci riesce il programma parte lo
    /// stesso, senza registro su file.
    /// </summary>
    /// <param name="directory">Un'altra cartella per i file, o null per quella solita.</param>
    public static void Initialize(string? directory = null)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(directory)) LogDirectory = Path.GetFullPath(directory);
            Directory.CreateDirectory(LogDirectory);
            DeleteOldFiles();

            var logPath = Path.Combine(LogDirectory, $"camelotview-{DateTime.Now:yyyyMMdd}.log");

            // In aggiunta; FileShare.Read lascia aprire il file con un editor mentre il programma gira
            var stream = new FileStream(logPath, FileMode.Append, FileAccess.Write, FileShare.Read);
            var file = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true };

            _writer = new LogWriter(file) { MinimumLevel = _writer.MinimumLevel };
            CurrentLogFile = logPath;

            // Ciò che qualcun altro scrive sull'uscita del processo finisce nel registro
            Console.SetOut(new ConsoleToLog());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        {
            // Il programma deve partire anche senza registro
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
                // Un file che non si lascia cancellare resta lì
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
    /// Riceve ciò che viene scritto sull'uscita del processo (per esempio da una libreria) e lo
    /// porta nel registro, una riga per volta.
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
