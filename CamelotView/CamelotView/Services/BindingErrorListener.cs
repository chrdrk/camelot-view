using System.Diagnostics;
using System.Text;

namespace CamelotView.Services;

/// <summary>
/// WPF data binding errors (a <c>Binding</c> with a path that does not exist, a type that does
/// not convert) end up in the log as <c>[Binding]</c> warnings. On its own WPF writes them only
/// to the debugger's output window: without one, a wrong binding leaves a field empty without
/// saying anything. With this listener whoever reads the log sees them too, and a script that
/// drives the interface can check that there are none.
/// </summary>
public sealed class BindingErrorListener : TraceListener
{
    private readonly Action<string> _write;
    private readonly StringBuilder _pending = new();
    private readonly object _lock = new();

    /// <param name="write">Where each error goes; by default the log, the tests pass their own.</param>
    public BindingErrorListener(Action<string>? write = null)
    {
        _write = write ?? (message => Log.Warning("Binding", message));
    }

    /// <summary>
    /// Attaches a listener, even without a debugger. The application calls it once at start-up,
    /// with no arguments (it writes to the log); the tests pass <paramref name="write"/> and then
    /// detach it with <see cref="Unregister"/>.
    /// </summary>
    public static BindingErrorListener Register(Action<string>? write = null)
    {
        // Without a debugger WPF does not even create the trace sources: Refresh turns them on.
        // It must be done before adding the listener, because it rereads the sources' configuration
        PresentationTraceSources.Refresh();
        var listener = new BindingErrorListener(write);
        var source = PresentationTraceSources.DataBindingSource;
        source.Listeners.Add(listener);
        // Errors and warnings; informational messages (turned on for a single Binding) stay out
        source.Switch.Level = SourceLevels.Warning;
        return listener;
    }

    /// <summary>Detaches a listener attached with <see cref="Register"/>.</summary>
    public static void Unregister(BindingErrorListener listener) =>
        PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);

    public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message) =>
        _write(message ?? string.Empty);

    public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? format, params object?[]? args) =>
        _write(args is { Length: > 0 } && format != null ? string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args) : format ?? string.Empty);

    // Free-form writes (they do not go through TraceEvent): one log line for each complete line
    public override void Write(string? message)
    {
        lock (_lock) _pending.Append(message);
    }

    public override void WriteLine(string? message)
    {
        string line;
        lock (_lock)
        {
            line = _pending.Append(message).ToString();
            _pending.Clear();
        }
        _write(line);
    }
}
