using System.Diagnostics;
using System.Text;

namespace CamelotView.Services;

/// <summary>
/// Gli errori dei collegamenti ai dati di WPF (un <c>Binding</c> con un percorso che non esiste,
/// un tipo che non si converte) finiscono nel registro come avvisi <c>[Binding]</c>. Di suo WPF li
/// scrive solo nella finestra di output del debugger: senza, un collegamento sbagliato lascia un
/// campo vuoto senza dire niente. Con questo ascoltatore li vede anche chi legge il registro, e
/// uno script che guida l'interfaccia può controllare che non ce ne siano.
/// </summary>
public sealed class BindingErrorListener : TraceListener
{
    private readonly Action<string> _write;
    private readonly StringBuilder _pending = new();
    private readonly object _lock = new();

    /// <param name="write">Dove va ogni errore; di serie il registro, i test passano il loro.</param>
    public BindingErrorListener(Action<string>? write = null)
    {
        _write = write ?? (message => Log.Warning("Binding", message));
    }

    /// <summary>
    /// Collega un ascoltatore, anche senza debugger. L'applicazione lo chiama una volta all'avvio,
    /// senza argomenti (scrive nel registro); i test passano <paramref name="write"/> e poi lo
    /// staccano con <see cref="Unregister"/>.
    /// </summary>
    public static BindingErrorListener Register(Action<string>? write = null)
    {
        // Senza debugger WPF non crea nemmeno le sorgenti di tracciamento: Refresh le accende.
        // Va fatto prima di aggiungere l'ascoltatore, perché rilegge la configurazione delle sorgenti
        PresentationTraceSources.Refresh();
        var listener = new BindingErrorListener(write);
        var source = PresentationTraceSources.DataBindingSource;
        source.Listeners.Add(listener);
        // Errori e avvisi; i messaggi informativi (attivati per un singolo Binding) restano fuori
        source.Switch.Level = SourceLevels.Warning;
        return listener;
    }

    /// <summary>Stacca un ascoltatore collegato con <see cref="Register"/>.</summary>
    public static void Unregister(BindingErrorListener listener) =>
        PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);

    public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message) =>
        _write(message ?? string.Empty);

    public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? format, params object?[]? args) =>
        _write(args is { Length: > 0 } && format != null ? string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args) : format ?? string.Empty);

    // Le scritture libere (non passano da TraceEvent): una riga del registro per ogni riga completa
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
