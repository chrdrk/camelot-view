using System.Globalization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CamelotView.ViewModels;

/// <summary>A che punto è la prova prestazioni.</summary>
public enum PerformanceTestPhase
{
    /// <summary>Non ancora avviata.</summary>
    NotStarted,
    /// <summary>Attesa iniziale: i flussi appena (ri)avviati vanno a regime.</summary>
    Warmup,
    /// <summary>Primo tempo: una lettura al secondo dei contatori e del carico del PC.</summary>
    Measuring,
    /// <summary>Secondo tempo: il controllo dei flussi in arrivo, a gruppi.</summary>
    Arrival,
    /// <summary>Esito a video.</summary>
    Done,
}

/// <summary>Una riga della tabella delle telecamere.</summary>
public sealed record PerformanceStreamRow(string Name, string Stream, string Shown, TonedText Lost, string Stutter, TonedText Received);

/// <summary>
/// La prova prestazioni, in due tempi:
/// 1. per mezzo minuto una lettura al secondo dei contatori dei flussi a video e del carico del
///    PC: questo PC regge la disposizione senza scatti? (<see cref="PerformanceTestRun"/>);
/// 2. per ogni telecamera una sessione in più sullo stesso indirizzo per venti secondi, a gruppi
///    di tre: il flusso arriva intero? (<see cref="StreamContinuityProbe"/>). È la diagnostica del
///    tratto fra questo PC e la sorgente a cui è collegato.
///
/// Il ritmo lo dà la finestra: un temporizzatore sul thread dell'interfaccia che, finché
/// <see cref="IsSampling"/>, legge i contatori di LibVLC e li passa a <see cref="TickAsync"/>.
/// Le sessioni del secondo tempo si chiudono con <see cref="Dispose"/> (finestra chiusa) o con
/// una nuova prova. Le valutazioni stanno nei servizi; qui fasi, tempi e testi a video.
///
/// Si crea e si usa dal thread dell'interfaccia.
/// </summary>
public sealed partial class PerformanceTestViewModel : ObservableObject, IDisposable
{
    /// <summary>Attesa iniziale: i flussi appena (ri)avviati devono andare a regime.</summary>
    public const int WarmupSeconds = 10;
    public const int TestSeconds = 30;
    /// <summary>Durata del controllo di ogni flusso: più del ciclo di 13 s visto su un canale difettoso.</summary>
    public const int ContinuitySeconds = 20;
    /// <summary>Flussi controllati insieme: ognuno è una sessione in più sulla sorgente.</summary>
    public const int ContinuityBatch = 3;

    private readonly IReadOnlyList<(int Channel, string Name)> _cameras;
    private readonly PerformanceTestEffects _effects;

    private PerformanceTestRun _run = new();
    private CancellationTokenSource _cts = new();
    private bool _disposed;
    private int _warmupLeft;
    private long _measureStart;
    private TimeSpan _lastCpu;
    private double _lastSampleAt;

    /// <param name="cameras">Le telecamere a video all'apertura: canale e nome.</param>
    public PerformanceTestViewModel(IReadOnlyList<(int Channel, string Name)> cameras, PerformanceTestEffects effects)
    {
        _cameras = cameras;
        _effects = effects;
        RunningText = $"Misuro la disposizione a video ({cameras.Count} telecamere): prima se questo PC la regge, " +
                      "poi se i flussi gli arrivano interi. Lascia il programma com'è: niente cambi di vista durante la prova.";
        RemainingText = SystemText = ResultText = string.Empty;
        CloseLabel = "Annulla";
        CopyLabel = "Copia risultato";
        Verdict = Arrival = TonedText.Empty;
        Findings = Suggestions = [];
        Streams = [];
    }

    // ------------------------------------------------------------------ Stato a video

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSampling))]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    [NotifyCanExecuteChangedFor(nameof(CopyCommand))]
    [NotifyCanExecuteChangedFor(nameof(RepeatCommand))]
    public partial PerformanceTestPhase Phase { get; private set; }

    /// <summary>Vero nell'attesa iniziale e nel primo tempo: la finestra fa girare il temporizzatore.</summary>
    public bool IsSampling => Phase is PerformanceTestPhase.Warmup or PerformanceTestPhase.Measuring;

    /// <summary>La prova non ha ancora un esito: si vede il pannello della prova in corso.</summary>
    public bool IsRunning => !HasResult;

    /// <summary>Si vedono l'esito, «Copia risultato» e «Ripeti».</summary>
    public bool HasResult => Phase == PerformanceTestPhase.Done;

    /// <summary>Che cosa si misura, durante la prova.</summary>
    public string RunningText { get; }

    /// <summary>A che punto è la prova, sotto la barra.</summary>
    [ObservableProperty]
    public partial string RemainingText { get; private set; }

    /// <summary>Avanzamento da 0 a 1, su tutti e due i tempi.</summary>
    [ObservableProperty]
    public partial double Progress { get; private set; }

    /// <summary>«Annulla» durante la prova, «Chiudi» a esito pronto.</summary>
    [ObservableProperty]
    public partial string CloseLabel { get; private set; }

    [ObservableProperty]
    public partial string CopyLabel { get; private set; }

    /// <summary>Il giudizio sul PC.</summary>
    [ObservableProperty]
    public partial TonedText Verdict { get; private set; }

    /// <summary>Il giudizio sui flussi in arrivo.</summary>
    [ObservableProperty]
    public partial TonedText Arrival { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> Findings { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<PerformanceStreamRow> Streams { get; private set; }

    [ObservableProperty]
    public partial string SystemText { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSuggestions))]
    public partial IReadOnlyList<string> Suggestions { get; private set; }

    public bool HasSuggestions => Suggestions.Count > 0;

    /// <summary>L'esito come testo, per «Copia risultato» (e per il registro).</summary>
    public string ResultText { get; private set; }

    private int ContinuityBatches => (_cameras.Count + ContinuityBatch - 1) / ContinuityBatch;

    private double TotalSeconds => TestSeconds + ContinuityBatches * ContinuitySeconds;

    // ------------------------------------------------------------------ Avvio e chiusura

    /// <summary>
    /// Avvia (o riavvia) la prova da capo: un controllo dei flussi ancora in corso viene annullato,
    /// e le sue sessioni chiuse.
    /// </summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _cts.Cancel();
        _cts.Dispose();
        _cts = new CancellationTokenSource();
        _run = new PerformanceTestRun();
        _warmupLeft = WarmupSeconds;
        Progress = 0;
        CloseLabel = "Annulla";
        CopyLabel = "Copia risultato";
        RemainingText = "Attendo che i flussi siano a regime…";
        Phase = PerformanceTestPhase.Warmup;
    }

    /// <summary>Finestra chiusa: annulla il controllo dei flussi, che chiude subito le sue sessioni.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
    }

    [RelayCommand(CanExecute = nameof(HasResult))]
    private void Repeat() => Start();

    [RelayCommand(CanExecute = nameof(HasResult))]
    private void Copy() => CopyLabel = _effects.CopyToClipboard(ResultText) ? "Copiato" : "Appunti occupati, riprova";

    // ------------------------------------------------------------------ primo tempo: il PC

    /// <summary>
    /// Un secondo è passato: la finestra passa i contatori dei flussi a video. Nell'ultima lettura
    /// del primo tempo parte il controllo dei flussi in arrivo, e il compito restituito finisce con
    /// lui (con l'esito a video, o subito dopo un annullamento).
    /// </summary>
    public Task TickAsync(IReadOnlyDictionary<int, StreamCounters> counters)
    {
        if (Phase == PerformanceTestPhase.Warmup)
        {
            Warmup(counters);
            return Task.CompletedTask;
        }
        if (Phase != PerformanceTestPhase.Measuring) return Task.CompletedTask;

        double now = _effects.Clock.GetElapsedTime(_measureStart).TotalSeconds;
        double interval = now - _lastSampleAt;
        if (interval <= 0) return Task.CompletedTask;
        _lastSampleAt = now;

        var usage = _effects.ReadProcess();
        double appCpu = 100.0 * (usage.ProcessorTime - _lastCpu).TotalSeconds / interval / _effects.ProcessorCount;
        _lastCpu = usage.ProcessorTime;
        _run.Add(new PerformanceSample(
            interval,
            counters,
            Math.Clamp(appCpu, 0, 100),
            _effects.SystemCpuPercentSinceLastCall(),
            usage.WorkingSetMb,
            _effects.FreeMemoryPercent()));

        // La barra copre tutti e due i tempi della prova
        Progress = Math.Min(1, now / TestSeconds) * TestSeconds / TotalSeconds;
        RemainingText = $"Carico del PC: restano {Math.Max(0, TestSeconds - (int)now)} secondi";

        if (now < TestSeconds) return Task.CompletedTask;
        Phase = PerformanceTestPhase.Arrival;
        return CheckArrivalAsync(_run, _cts.Token);
    }

    /// <summary>Un secondo dell'attesa iniziale; all'ultimo, il punto di partenza di fotogrammi e tempo di processore.</summary>
    private void Warmup(IReadOnlyDictionary<int, StreamCounters> counters)
    {
        _warmupLeft--;
        if (_warmupLeft > 0) return;

        _measureStart = _effects.Clock.GetTimestamp();
        _lastSampleAt = 0;
        _lastCpu = _effects.ReadProcess().ProcessorTime;
        _effects.SystemCpuPercentSinceLastCall();
        _run.Add(new PerformanceSample(0, counters, 0, 0, 0, 100));
        Phase = PerformanceTestPhase.Measuring;
    }

    // ------------------------------------------------------------------ secondo tempo: i flussi in arrivo

    /// <summary>
    /// Controlla a gruppi come arrivano i flussi. Ogni controllo è una sessione RTSP in più,
    /// chiusa appena finito: a gruppi di tre non si avvicinano i limiti di sessioni dei dispositivi.
    /// </summary>
    private async Task CheckArrivalAsync(PerformanceTestRun run, CancellationToken token)
    {
        var results = new Dictionary<int, ContinuityResult>();
        var batches = _cameras.Chunk(ContinuityBatch).ToList();
        for (int b = 0; b < batches.Count && !token.IsCancellationRequested; b++)
        {
            RemainingText = $"Flussi in arrivo: controllo {string.Join(", ", batches[b].Select(c => c.Name))}";
            await CheckBatchAsync(batches[b], b, results, token);
        }

        if (token.IsCancellationRequested) return;       // finestra chiusa o prova ripetuta

        // Il giudizio sul PC viene dopo: i flussi che arrivano già incompleti non gli vanno addebitati
        var incomplete = results.Where(r => r.Value.Measured && !r.Value.IsComplete).Select(r => r.Key).ToHashSet();
        ShowResults(run.Evaluate(incomplete), results);
    }

    private async Task CheckBatchAsync((int Channel, string Name)[] batch, int index,
        Dictionary<int, ContinuityResult> results, CancellationToken token)
    {
        var started = _effects.Clock.GetTimestamp();
        var probes = batch.Select(camera =>
        {
            var url = _effects.ActiveUrl(camera.Channel);
            return url == null
                ? Task.FromResult(ContinuityResult.Failed("La telecamera non sta riproducendo"))
                : Task.Run(() => _effects.ProbeStream(url, ContinuitySeconds, token), CancellationToken.None);
        }).ToList();

        var all = Task.WhenAll(probes);
        while (!all.IsCompleted)
        {
            await Task.WhenAny(all, Task.Delay(500, CancellationToken.None));
            double done = TestSeconds + index * ContinuitySeconds + Math.Min(ContinuitySeconds, _effects.Clock.GetElapsedTime(started).TotalSeconds);
            Progress = Math.Min(1, done / TotalSeconds);
        }
        for (int i = 0; i < batch.Length; i++)
            results[batch[i].Channel] = await probes[i];
    }

    // ------------------------------------------------------------------ esito

    private void ShowResults(PerformanceReport report, Dictionary<int, ContinuityResult> continuity)
    {
        var culture = CultureInfo.CurrentCulture;
        var gpu = _effects.DescribeGpu();

        Verdict = new TonedText(PerformanceTestRun.Title(report.Level), report.Level switch
        {
            PerformanceLevel.Good => TextTone.Success,
            PerformanceLevel.Borderline => TextTone.Warning,
            _ => TextTone.Danger
        });

        var arrival = ContinuitySummary.Build(_cameras.Select(c =>
            (c.Name, continuity.TryGetValue(c.Channel, out var r) ? r : ContinuityResult.Failed("non controllato"))).ToList());
        Arrival = new TonedText(arrival.Headline, arrival.AllComplete ? TextTone.Success : TextTone.Warning);

        Findings = report.Findings.Concat(arrival.Findings).ToList();

        // Anche le telecamere a video che non hanno mai dato contatori compaiono in elenco
        var measured = report.Streams.ToDictionary(s => s.Channel);
        Streams = _cameras.Select(camera => Row(camera, measured, continuity, culture)).ToList();

        SystemText = string.Create(culture,
            $"Processore del PC: {report.SystemCpuAverage:0}% in media, massimo {report.SystemCpuPeak:0}% (questo programma: {report.AppCpuAverage:0}%). " +
            $"Memoria del programma: {report.AppMemoryMb:0} MB; memoria libera del PC: minimo {report.FreeMemoryPercentMin:0}%. ") +
            gpu + ".";

        Suggestions = report.Suggestions.Concat(arrival.Suggestions).Distinct().ToList();

        ResultText = BuildResultText(report, arrival, continuity, gpu);
        Log.Info("Prestazioni", ResultText.Replace(Environment.NewLine, " | ", StringComparison.Ordinal));

        Progress = 1;
        CloseLabel = "Chiudi";
        Phase = PerformanceTestPhase.Done;
    }

    /// <summary>La riga di una telecamera: come è andata a video e come le arriva il flusso.</summary>
    private PerformanceStreamRow Row((int Channel, string Name) camera, Dictionary<int, StreamResult> measured,
        Dictionary<int, ContinuityResult> continuity, CultureInfo culture)
    {
        string stream = StreamLabel(camera.Channel);
        var received = continuity.TryGetValue(camera.Channel, out var c) ? c : null;
        var receivedText = new TonedText(received?.Describe() ?? "non controllato",
            received == null || !received.Measured ? TextTone.Muted
            : received.IsComplete ? TextTone.Primary : TextTone.Warning);

        if (!measured.TryGetValue(camera.Channel, out var s) || s.Level == PerformanceLevel.NoData)
            return new PerformanceStreamRow(camera.Name, stream, "non misurata", new TonedText("—", TextTone.Muted), "—", receivedText);

        return new PerformanceStreamRow(
            camera.Name,
            stream,
            s.ShownPerSecond.ToString("0.0", culture),
            new TonedText(s.LostPercent.ToString("0.#", culture) + "%", LostTone(s)),
            s.LocalStutterSeconds + " s",
            receivedText);
    }

    /// <summary>Grigio se il flusso arriva già incompleto (i persi sono una conseguenza), altrimenti il livello.</summary>
    private static TextTone LostTone(StreamResult stream) => stream.SourceLimited ? TextTone.Muted : stream.Level switch
    {
        PerformanceLevel.Good => TextTone.Primary,
        PerformanceLevel.Borderline => TextTone.Warning,
        _ => TextTone.Danger
    };

    /// <summary>Testo da copiare: accanto al nome il flusso, in fondo come sono arrivati.</summary>
    private string BuildResultText(PerformanceReport report, ContinuitySummary arrival, Dictionary<int, ContinuityResult> continuity, string gpu)
    {
        var labelled = _cameras.ToDictionary(c => c.Channel, c => $"{c.Name} ({StreamLabel(c.Channel)})");
        return PerformanceTestRun.ToText(report, labelled)
               + Environment.NewLine + gpu
               + Environment.NewLine + arrival.Headline + Environment.NewLine
               + string.Join(Environment.NewLine, _cameras.Select(c =>
                     $"{c.Name}: flusso ricevuto {(continuity.TryGetValue(c.Channel, out var r) ? r.Describe() : "non controllato")}"))
               + Environment.NewLine;
    }

    private string StreamLabel(int channel) => _effects.ActiveQuality(channel) switch
    {
        StreamQuality.SubStream => "secondario",
        StreamQuality.MainStream => "principale",
        _ => "—"
    };
}
