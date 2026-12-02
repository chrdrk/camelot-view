using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.ViewModels;

/// <summary>
/// Dove la ricerca in rete riporta ciò che trova. Il modello lo crea sul thread dell'interfaccia
/// con <see cref="Progress{T}"/>: le notizie arrivano dai thread del pool e vengono consegnate
/// là, quindi il modello resta su un thread solo.
/// </summary>
/// <param name="DeviceFound">L'indirizzo di un dispositivo con la porta RTSP aperta.</param>
/// <param name="Percent">Avanzamento della ricerca, da 0 a 100.</param>
/// <param name="Status">La frase di stato («Scansione …», «Scansione completata»).</param>
public sealed record DiscoveryProgress(IProgress<string> DeviceFound, IProgress<int> Percent, IProgress<string> Status);

/// <summary>
/// Ciò che la configurazione iniziale fa fuori dal programma: rete verso il registratore e
/// ricerca dei dispositivi. Il codice della finestra passa le funzioni vere, le prove funzioni finte.
/// </summary>
/// <param name="OpenRecorder">La sessione con il registratore della configurazione data, inizializzata e senza accesso fatto.</param>
/// <param name="CheckVideo">La verifica del video (RTSP DESCRIBE, nessuna sessione) di un canale: la frase per l'utente.</param>
/// <param name="ScanNetwork">Cerca i dispositivi nella rete locale e riporta ciò che trova; si ferma con l'annullamento.</param>
public sealed record FirstRunEffects(
    Func<AppConfig, NvrApiService> OpenRecorder,
    Func<AppConfig, int, CancellationToken, Task<string>> CheckVideo,
    Func<DiscoveryProgress, CancellationToken, Task> ScanNetwork);
