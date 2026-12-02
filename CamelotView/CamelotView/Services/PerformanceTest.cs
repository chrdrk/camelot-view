using System.Globalization;
using System.Text;

namespace CamelotView.Services;

/// <summary>
/// Contatori di un flusso letti da LibVLC (valori assoluti dall'avvio del flusso).
/// <paramref name="ReadBytes"/> sono i byte ricevuti dalla rete: dicono se i dati stanno
/// arrivando, indipendentemente da cosa il PC riesce poi a mostrare.
/// </summary>
public readonly record struct StreamCounters(int Displayed, int Lost, int Corrupted, int Discontinuities, long ReadBytes = 0);

/// <summary>Una lettura durante la prova: contatori di ogni canale e carico del PC in quell'intervallo.</summary>
public sealed record PerformanceSample(
    double IntervalSeconds,
    IReadOnlyDictionary<int, StreamCounters> Streams,
    double AppCpuPercent,
    double SystemCpuPercent,
    double AppMemoryMb,
    double FreeMemoryPercent);

public enum PerformanceLevel
{
    /// <summary>Video fluido, con margine.</summary>
    Good,
    /// <summary>Qualche fotogramma perso o risorse quasi esaurite.</summary>
    Borderline,
    /// <summary>Scatti evidenti.</summary>
    Insufficient,
    /// <summary>Nessun flusso misurabile.</summary>
    NoData
}

/// <summary>
/// Esito di una telecamera. Tutto ciò che è «locale» riguarda questo PC: fotogrammi arrivati
/// ma non mostrati in tempo (<see cref="LostPercent"/>) e secondi in cui i dati arrivavano ma
/// a video ne è andato molto meno (<see cref="LocalStutterSeconds"/>). I secondi in cui i dati
/// non arrivavano proprio (<see cref="ArrivalGapSeconds"/>) riguardano telecamera, registratore
/// o rete, e i fotogrammi persi lì intorno non vengono addebitati al PC.
/// </summary>
public sealed record StreamResult(
    int Channel,
    double ShownPerSecond,
    double LostPercent,
    int LocalStutterSeconds,
    int ArrivalGapSeconds,
    int SourceGlitches,
    PerformanceLevel Level,
    bool SourceLimited = false);

public sealed record PerformanceReport(
    PerformanceLevel Level,
    IReadOnlyList<StreamResult> Streams,
    double DurationSeconds,
    double AppCpuAverage,
    double SystemCpuAverage,
    double SystemCpuPeak,
    double AppMemoryMb,
    double FreeMemoryPercentMin,
    int SharedArrivalGapSeconds,
    IReadOnlyList<string> Findings,
    IReadOnlyList<string> Suggestions);

/// <summary>
/// Prova prestazioni: raccoglie una lettura al secondo dei contatori dei flussi a video e
/// decide se il PC li regge <b>senza scatti</b>. Qui c'è solo il calcolo (provato dai test);
/// la lettura dei contatori e l'interfaccia stanno fuori.
///
/// Distingue due cose che a video sembrano uguali:
/// - il PC non ce la fa: i dati arrivano regolari ma i fotogrammi vengono persi o non mostrati;
/// - i dati non arrivano: in quel secondo dalla rete entra molto meno del solito. Se succede
///   a più telecamere negli stessi secondi, a non farcela è il registratore (o la rete).
///
/// LibVLC aggiorna i contatori circa una volta al secondo, quindi letture più fitte non
/// darebbero più dettaglio: per questo le soglie sul singolo secondo sono larghe (a PC scarico
/// un secondo «normale» oscilla fra 21 e 27 fotogrammi su 25).
/// </summary>
public sealed class PerformanceTestRun
{
    /// <summary>Oltre questa quota di fotogrammi persi gli scatti si vedono.</summary>
    public const double LostInsufficientPercent = 5.0;
    /// <summary>
    /// Sotto questa quota i fotogrammi persi sono rumore di fondo: LibVLC ne scarta fra lo
    /// 0,1% e l'1% anche su un PC del tutto scarico (misurato su flussi regolari a 25/s).
    /// </summary>
    public const double LostBorderlinePercent = 2.0;
    /// <summary>Un secondo conta come scatto se mostra meno di questa parte della media del flusso.</summary>
    public const double StutterRatio = 0.6;
    /// <summary>
    /// Un secondo conta come «dati non arrivati» se entra meno di questa parte del solito.
    /// La soglia è bassa di proposito: su una scena ferma il fotogramma chiave pesa quanto
    /// tutti gli altri del secondo, quindi una lettura che non ne contiene nessuno vale già
    /// la metà del solito senza che manchi niente (misurato: con 0,4 dava falsi allarmi).
    /// </summary>
    public const double ArrivalGapRatio = 0.2;
    public const double CpuSaturatedPercent = 85.0;
    public const double CpuHighPercent = 70.0;
    public const double FreeMemoryLowPercent = 10.0;

    private readonly record struct Interval(double Seconds, int Shown, int Lost, long Bytes);

    private sealed class StreamTrack
    {
        public StreamCounters? Previous;
        /// <summary>Un elemento per lettura della prova; null se in quella lettura il flusso non era misurabile.</summary>
        public readonly List<Interval?> Intervals = new();
        public int Glitches;
    }

    private readonly Dictionary<int, StreamTrack> _streams = new();
    private readonly List<PerformanceSample> _samples = new();
    private bool _hasBaseline;

    public int SampleCount => _samples.Count;

    /// <summary>
    /// Aggiunge una lettura. La prima fa solo da punto di partenza per i contatori.
    /// </summary>
    public void Add(PerformanceSample sample)
    {
        bool baseline = !_hasBaseline;
        _hasBaseline = true;
        foreach (var channel in sample.Streams.Keys)
        {
            if (_streams.ContainsKey(channel)) continue;
            var added = new StreamTrack();
            // Flusso comparso a prova iniziata: le letture precedenti restano vuote
            for (int i = 0; i < _samples.Count; i++) added.Intervals.Add(null);
            _streams[channel] = added;
        }

        foreach (var (channel, track) in _streams)
        {
            if (!sample.Streams.TryGetValue(channel, out var counters))
            {
                if (!baseline) track.Intervals.Add(null);
                track.Previous = null;
                continue;
            }

            if (!baseline)
            {
                Interval? interval = null;
                if (track.Previous is { } previous)
                {
                    int shown = counters.Displayed - previous.Displayed;
                    int lost = counters.Lost - previous.Lost;
                    if (shown < 0 || lost < 0)
                    {
                        // Contatori ripartiti da zero: il flusso si è riconnesso durante la prova
                        track.Glitches++;
                    }
                    else
                    {
                        // Un contatore di byte che torna indietro (giro del contatore) vale «non so»
                        long bytes = Math.Max(-1, counters.ReadBytes - previous.ReadBytes);
                        interval = new Interval(sample.IntervalSeconds, shown, lost, bytes);
                        track.Glitches += Math.Max(0, counters.Corrupted - previous.Corrupted)
                                          + Math.Max(0, counters.Discontinuities - previous.Discontinuities);
                    }
                }
                track.Intervals.Add(interval);
            }
            track.Previous = counters;
        }
        if (!baseline) _samples.Add(sample);
    }

    /// <param name="incompleteArrival">
    /// Canali il cui flusso arriva già incompleto a questo PC (dal controllo dei tempi dei
    /// fotogrammi, <see cref="StreamContinuityProbe"/>). Un flusso consegnato rallentato o a
    /// salti fa perdere fotogrammi anche al PC più veloce, perché arrivano in ritardo: per
    /// quei canali persi e scatti non vengono addebitati al PC.
    /// </param>
    public PerformanceReport Evaluate(IReadOnlySet<int>? incompleteArrival = null)
    {
        // Per ogni lettura, quante telecamere non stavano ricevendo dati
        var gapsPerSample = new int[_samples.Count];
        int streamsWithArrivalData = 0;
        var results = new List<StreamResult>();
        foreach (var (channel, track) in _streams.OrderBy(s => s.Key))
            results.Add(EvaluateStream(channel, track, incompleteArrival?.Contains(channel) == true, gapsPerSample, ref streamsWithArrivalData));

        var load = Load.From(_samples);

        // Secondi in cui almeno metà delle telecamere (e almeno due) erano senza dati insieme
        int sharedGaps = streamsWithArrivalData >= 2
            ? gapsPerSample.Count(g => g >= 2 && g * 2 >= streamsWithArrivalData)
            : 0;

        var findings = new List<string>();
        var suggestions = new List<string>();
        PerformanceReport Report(PerformanceLevel level) =>
            new(level, results, load.Duration, load.AppCpu, load.SystemCpu, load.SystemPeak, load.Memory, load.FreeMin, sharedGaps, findings, suggestions);

        var measured = results.Where(r => r.Level != PerformanceLevel.NoData).ToList();
        if (measured.Count == 0)
        {
            findings.Add("Nessun flusso video misurabile: le telecamere a video non stavano riproducendo.");
            suggestions.Add("Controlla che le telecamere siano collegate e ripeti la prova.");
            return Report(PerformanceLevel.NoData);
        }

        int measuredCount = measured.Count;
        int missing = results.Count - measuredCount;

        // Il giudizio sul PC si fa solo sui flussi che gli arrivano interi
        int excluded = measured.Count(r => r.SourceLimited);
        if (excluded > 0 && excluded < measuredCount)
            measured = measured.Where(r => !r.SourceLimited).ToList();

        var verdict = JudgePc(measured, load, findings, suggestions);

        if (load.FreeMin < FreeMemoryLowPercent)
        {
            if (verdict == PerformanceLevel.Good) verdict = PerformanceLevel.Borderline;
            findings.Add(string.Create(CultureInfo.CurrentCulture, $"La memoria è quasi esaurita (libera: {load.FreeMin:0}%)."));
            suggestions.Add("Chiudi altri programmi; se succede sempre, il PC ha poca RAM per questa disposizione.");
        }

        DescribeArrival(measured, sharedGaps, findings, suggestions);
        DescribeExcluded(excluded, measuredCount, findings);
        if (missing > 0)
            findings.Add(string.Create(CultureInfo.CurrentCulture, $"{missing} telecamere a video non stavano riproducendo e non sono state misurate."));

        return Report(verdict);
    }

    /// <summary>Il carico del PC durante la prova, dalle letture fatte una volta al secondo.</summary>
    private readonly record struct Load(double Duration, double AppCpu, double SystemCpu, double SystemPeak, double Memory, double FreeMin)
    {
        public static Load From(List<PerformanceSample> samples) => samples.Count == 0
            ? new Load(0, 0, 0, 0, 0, 100)
            : new Load(samples.Sum(s => s.IntervalSeconds), samples.Average(s => s.AppCpuPercent), samples.Average(s => s.SystemCpuPercent),
                samples.Max(s => s.SystemCpuPercent), samples.Max(s => s.AppMemoryMb), samples.Min(s => s.FreeMemoryPercent));
    }

    /// <summary>
    /// La misura di un flusso: fotogrammi mostrati al secondo, quanti persi qui, quanti secondi a
    /// scatti, quanti secondi senza dati in arrivo. Segna in <paramref name="gapsPerSample"/> le
    /// letture in cui a questo flusso non arrivavano dati.
    /// </summary>
    private static StreamResult EvaluateStream(int channel, StreamTrack track, bool sourceLimited, int[] gapsPerSample, ref int streamsWithArrivalData)
    {
        var valid = track.Intervals.Where(i => i.HasValue).Select(i => i!.Value).ToList();
        double seconds = valid.Sum(i => i.Seconds);
        int shown = valid.Sum(i => i.Shown), lost = valid.Sum(i => i.Lost);
        if (seconds <= 0 || shown + lost == 0)
            return new StreamResult(channel, 0, 0, 0, 0, track.Glitches, PerformanceLevel.NoData);

        // Ritmo abituale dei dati in arrivo: la mediana non risente dei secondi vuoti
        var rates = valid.Where(i => i.Bytes >= 0 && i.Seconds > 0).Select(i => i.Bytes / i.Seconds).OrderBy(r => r).ToList();
        double usualRate = rates.Count > 0 ? rates[rates.Count / 2] : 0;
        if (usualRate > 0) streamsWithArrivalData++;

        double average = shown / seconds;
        var (gaps, localStutter, lostLocal) = CountTrouble(track, usualRate, average, gapsPerSample);

        double lostPercent = 100.0 * lostLocal / (shown + lost);
        var level = StreamLevel(sourceLimited, lostPercent, localStutter, valid.Count);
        return new StreamResult(channel, average, lostPercent, localStutter, gaps, track.Glitches, level, sourceLimited);
    }

    /// <summary>
    /// Scorre le letture di un flusso e separa ciò che dipende dalla sorgente da ciò che dipende dal
    /// PC: i secondi senza dati in arrivo (buchi), e fuori dai buchi i fotogrammi persi e i secondi
    /// a scatti.
    /// </summary>
    private static (int Gaps, int LocalStutter, int LostLocal) CountTrouble(StreamTrack track, double usualRate, double average, int[] gapsPerSample)
    {
        int gaps = 0, localStutter = 0, lostLocal = 0;
        bool previousWasGap = false;
        for (int i = 0; i < track.Intervals.Count; i++)
        {
            if (track.Intervals[i] is not { } interval)
            {
                previousWasGap = false;
                continue;
            }

            bool gap = IsArrivalGap(interval, usualRate);
            if (gap)
            {
                gaps++;
                if (i < gapsPerSample.Length) gapsPerSample[i]++;
            }
            else if (!previousWasGap)
            {
                // I fotogrammi persi subito dopo un buco sono la coda del buco (arrivano tutti
                // insieme e in ritardo) e non contano. Gli altri sono a carico del PC
                lostLocal += interval.Lost;
                if (interval.Seconds > 0 && interval.Shown / interval.Seconds < average * StutterRatio) localStutter++;
            }
            previousWasGap = gap;
        }
        return (gaps, localStutter, lostLocal);
    }

    /// <summary>Vero se in quella lettura i dati arrivati sono molto meno del solito.</summary>
    private static bool IsArrivalGap(Interval interval, double usualRate) =>
        usualRate > 0 && interval.Bytes >= 0 && interval.Seconds > 0
        && interval.Bytes / interval.Seconds < usualRate * ArrivalGapRatio;

    private static PerformanceLevel StreamLevel(bool sourceLimited, double lostPercent, int localStutter, int readings)
    {
        if (sourceLimited) return PerformanceLevel.Good;
        if (lostPercent > LostInsufficientPercent || localStutter * 10 > readings) return PerformanceLevel.Insufficient;
        if (lostPercent > LostBorderlinePercent || localStutter > 0) return PerformanceLevel.Borderline;
        return PerformanceLevel.Good;
    }

    /// <summary>Il giudizio sul PC dai flussi che gli arrivano interi, con le frasi che lo spiegano.</summary>
    private static PerformanceLevel JudgePc(List<StreamResult> measured, Load load, List<string> findings, List<string> suggestions)
    {
        var culture = CultureInfo.CurrentCulture;
        var level = measured.Max(r => r.Level);
        int struggling = measured.Count(r => r.Level != PerformanceLevel.Good);
        bool cpuSaturated = load.SystemCpu >= CpuSaturatedPercent;
        bool cpuHigh = load.SystemCpu >= CpuHighPercent;
        double worstLost = measured.Max(r => r.LostPercent);

        // Poche telecamere in difficoltà mentre tutte le altre no, a processore scarico: un PC
        // in affanno farebbe fatica su tutte. Il difetto è in quei flussi
        bool isolated = struggling > 0 && measured.Count >= 3 && struggling * 3 <= measured.Count && !cpuSaturated;

        if (isolated)
        {
            findings.Add(string.Create(culture,
                $"Questo PC regge la disposizione a video: {measured.Count - struggling} telecamere su {measured.Count} scorrono senza perdere fotogrammi (processore: {load.SystemCpu:0}%)."));
            findings.Add(struggling == 1
                ? string.Create(culture, $"Una sola va a scatti (persi: {worstLost:0.#}%) pur ricevendo i dati: il difetto è nel suo flusso (come lo codifica la telecamera o come arriva), non in questo PC.")
                : string.Create(culture, $"Solo {struggling} vanno a scatti (persi fino a {worstLost:0.#}%) pur ricevendo i dati: il difetto è nel loro flusso, non in questo PC."));
            suggestions.Add("Per le telecamere che vanno a scatti controlla le impostazioni di codifica e la rete; con l'IP diretto il flusso salta il registratore.");
            return cpuHigh ? PerformanceLevel.Borderline : PerformanceLevel.Good;
        }

        if (struggling > 0)
        {
            findings.Add(string.Create(culture,
                $"{struggling} telecamere su {measured.Count} vanno a scatti anche se i dati arrivano regolari (fotogrammi persi qui: fino a {worstLost:0.#}%): è questo PC a non tenere il passo."));
            DescribeLimit(cpuSaturated, load.SystemCpu, findings, suggestions);
            return level;
        }

        findings.Add(string.Create(culture,
            $"Questo PC regge la disposizione a video senza scatti: nessun fotogramma perso su {measured.Count} telecamere."));
        if (cpuHigh)
        {
            findings.Add(string.Create(culture, $"Il processore però è molto impegnato (media: {load.SystemCpu:0}%): resta poco margine."));
            suggestions.Add("Chiudi gli altri programmi pesanti, oppure usa la qualità «Auto» per alleggerire i riquadri piccoli.");
            return PerformanceLevel.Borderline;
        }

        findings.Add(string.Create(culture, $"C'è margine: carico medio del processore {load.SystemCpu:0}%, di cui {load.AppCpu:0}% per questo programma."));
        return level;
    }

    /// <summary>Quando è il PC a non tenere il passo: dove sta il limite, processore o scheda video.</summary>
    private static void DescribeLimit(bool cpuSaturated, double systemCpu, List<string> findings, List<string> suggestions)
    {
        var culture = CultureInfo.CurrentCulture;
        if (cpuSaturated)
        {
            findings.Add(string.Create(culture, $"Il processore è saturo (media: {systemCpu:0}%): è lui il limite."));
            suggestions.Add("Imposta la qualità «Auto» o il flusso secondario per i riquadri piccoli.");
            suggestions.Add("Mostra meno telecamere insieme.");
            suggestions.Add("Controlla che la decodifica con la scheda video sia attiva (Impostazioni) e aggiorna i driver: senza, tutto pesa sul processore.");
        }
        else
        {
            findings.Add(string.Create(culture, $"Il processore non è saturo (media: {systemCpu:0}%): il limite è nel portare il video a schermo, cioè scheda video o driver."));
            suggestions.Add("Prova l'altra scheda video, se il PC ne ha due (Impostazioni di Windows → Schermo → Grafica), e ripeti la prova.");
            suggestions.Add("Prova a spegnere «Decodifica il video con la scheda video» nelle Impostazioni e ripeti la prova.");
            suggestions.Add("Aggiorna i driver della scheda video.");
        }
    }

    /// <summary>Dati non arrivati: non cambiano il giudizio sul PC, ma vanno detti perché a video si vedono.</summary>
    private static void DescribeArrival(List<StreamResult> measured, int sharedGaps, List<string> findings, List<string> suggestions)
    {
        var culture = CultureInfo.CurrentCulture;
        int withGaps = measured.Count(r => r.ArrivalGapSeconds > 0);
        if (sharedGaps > 0)
        {
            findings.Add(string.Create(culture,
                $"In {sharedGaps} secondi i dati hanno smesso di arrivare da più telecamere insieme: è il registratore, o la rete, a non tenere il passo. Non dipende da questo PC."));
            suggestions.Add("Alleggerisci il registratore: meno flussi principali insieme, meno programmi collegati, oppure IP diretto alle telecamere.");
        }
        else if (withGaps > 0)
        {
            findings.Add(string.Create(culture,
                $"{withGaps} telecamere hanno avuto secondi in cui i dati non arrivavano: il flusso si interrompe a monte (telecamera, registratore o rete). Non dipende da questo PC."));
            suggestions.Add("Per quelle telecamere controlla rete e registratore; con l'IP diretto il flusso salta il registratore.");
        }
    }

    /// <summary>I flussi che arrivano già incompleti e per questo non contano nel giudizio sul PC.</summary>
    private static void DescribeExcluded(int excluded, int measuredCount, List<string> findings)
    {
        if (excluded > 0 && excluded < measuredCount)
            findings.Add(string.Create(CultureInfo.CurrentCulture,
                $"{excluded} telecamere non contano in questo giudizio: il loro flusso arriva già incompleto, quindi i fotogrammi che perdono non dipendono da questo PC."));
        else if (excluded > 0)
            findings.Add("Tutti i flussi arrivano già incompleti: su questo PC non si può dare un giudizio finché la sorgente non li consegna interi.");
    }

    /// <summary>Titolo dell'esito, per l'interfaccia e per il testo da copiare.</summary>
    public static string Title(PerformanceLevel level) => level switch
    {
        PerformanceLevel.Good => "Questo PC regge senza scatti",
        PerformanceLevel.Borderline => "Questo PC regge, ma al limite",
        PerformanceLevel.Insufficient => "Questo PC non regge: il video va a scatti",
        _ => "Prova non riuscita"
    };

    /// <summary>Il risultato come testo semplice, da incollare in una segnalazione.</summary>
    public static string ToText(PerformanceReport report, IReadOnlyDictionary<int, string> names)
    {
        var text = new StringBuilder();
        var culture = CultureInfo.CurrentCulture;
        text.AppendLine(culture, $"Prova prestazioni ({report.DurationSeconds:0} s): {Title(report.Level)}");
        foreach (var finding in report.Findings) text.AppendLine(culture, $"- {finding}");
        text.AppendLine();
        foreach (var s in report.Streams)
        {
            string name = names.TryGetValue(s.Channel, out var n) ? n : $"CH{s.Channel}";
            if (s.Level == PerformanceLevel.NoData)
                text.AppendLine(culture, $"{name}: non misurata");
            else
                text.AppendLine(culture, $"{name}: {s.ShownPerSecond:0.0} fotogrammi/s, persi {s.LostPercent:0.#}%, scatti {s.LocalStutterSeconds} s{(s.SourceLimited ? " (dalla sorgente: il flusso arriva incompleto)" : string.Empty)}");
        }
        text.AppendLine();
        text.AppendLine(culture, $"Processore: {report.SystemCpuAverage:0}% in media (massimo {report.SystemCpuPeak:0}%), programma {report.AppCpuAverage:0}%");
        text.AppendLine(culture, $"Memoria del programma: {report.AppMemoryMb:0} MB; memoria libera del PC: minimo {report.FreeMemoryPercentMin:0}%");
        if (report.Suggestions.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("Cosa provare:");
            foreach (var suggestion in report.Suggestions) text.AppendLine(culture, $"- {suggestion}");
        }
        return text.ToString();
    }
}
