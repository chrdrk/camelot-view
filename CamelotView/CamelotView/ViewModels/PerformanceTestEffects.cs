using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.ViewModels;

/// <summary>Il programma visto dal sistema in un istante: tempo di processore usato dall'avvio e memoria.</summary>
public readonly record struct ProcessUsage(TimeSpan ProcessorTime, double WorkingSetMb);

/// <summary>
/// Ciò che la prova prestazioni legge o fa fuori dal proprio calcolo: carico del PC, scheda video,
/// appunti, i flussi a video e le sessioni di controllo. La finestra passa le funzioni vere, le
/// prove funzioni finte: così un test non apre sessioni né tocca gli appunti.
/// </summary>
/// <param name="ReadProcess">Tempo di processore e memoria di questo programma, letti adesso.</param>
/// <param name="SystemCpuPercentSinceLastCall">Processore del PC occupato (%) dalla chiamata precedente.</param>
/// <param name="FreeMemoryPercent">Memoria libera del PC (%).</param>
/// <param name="ProcessorCount">Processori logici: il tempo del programma si divide per questi.</param>
/// <param name="DescribeGpu">La scheda video in uso, in una frase.</param>
/// <param name="CopyToClipboard">Mette il testo negli appunti; false se sono occupati da un altro programma.</param>
/// <param name="ActiveUrl">L'indirizzo che il riquadro del canale sta riproducendo, o null.</param>
/// <param name="ActiveQuality">Il flusso (principale o secondario) che il riquadro del canale sta riproducendo, o null.</param>
/// <param name="ProbeStream">
/// Il controllo di un flusso in arrivo: una sessione RTSP in più per i secondi dati, sempre chiusa;
/// con l'annullamento si chiude subito. Bloccante: il modello lo esegue su un thread del pool.
/// </param>
/// <param name="Clock">L'orologio della misura.</param>
public sealed record PerformanceTestEffects(
    Func<ProcessUsage> ReadProcess,
    Func<double> SystemCpuPercentSinceLastCall,
    Func<double> FreeMemoryPercent,
    int ProcessorCount,
    Func<string> DescribeGpu,
    Func<string, bool> CopyToClipboard,
    Func<int, string?> ActiveUrl,
    Func<int, StreamQuality?> ActiveQuality,
    Func<string, double, CancellationToken, ContinuityResult> ProbeStream,
    TimeProvider Clock);
