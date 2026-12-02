using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.ViewModels;

/// <summary>
/// Ciò che le Impostazioni fanno fuori dal programma: rete, file, collegamento in Esecuzione
/// automatica, suoni, altri programmi. Il codice della vista passa le funzioni vere, le prove
/// funzioni finte: così un test non crea collegamenti né suona né apre finestre.
/// </summary>
/// <param name="OpenRecorder">La sessione con il registratore della configurazione data, inizializzata e senza accesso fatto.</param>
/// <param name="CheckVideo">La verifica del video (RTSP DESCRIBE, nessuna sessione) di un canale: la frase per l'utente.</param>
/// <param name="SaveDiagnosticsReport">Scrive il rapporto di diagnostica nella cartella dei log e ne restituisce il percorso.</param>
/// <param name="OpenWithShell">Apre un file o una cartella con il programma associato. Può lanciare gli errori di <see cref="ExpectedFailures.IsProcessStart"/>.</param>
/// <param name="IsAutostartEnabled">Vero se il collegamento in Esecuzione automatica esiste.</param>
/// <param name="SetAutostart">Crea (true) o toglie (false) il collegamento; null se riuscito, altrimenti il motivo.</param>
/// <param name="PlaySoundPreview">Suona il file (vuoto = suono predefinito) al volume dato; null se riuscito, altrimenti il motivo.</param>
public sealed record SettingsEffects(
    Func<AppConfig, NvrApiService> OpenRecorder,
    Func<AppConfig, int, CancellationToken, Task<string>> CheckVideo,
    Func<string, Task<string>> SaveDiagnosticsReport,
    Action<string> OpenWithShell,
    Func<bool> IsAutostartEnabled,
    Func<bool, string?> SetAutostart,
    Func<string, int, string?> PlaySoundPreview);
