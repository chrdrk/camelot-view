using System.Globalization;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CamelotView.ViewModels;

/// <summary>How far the performance test has got.</summary>
public enum PerformanceTestPhase
{
    /// <summary>Not started yet.</summary>
    NotStarted,
    /// <summary>Initial wait: the streams just (re)started settle down.</summary>
    Warmup,
    /// <summary>First half: one reading per second of the counters and of the PC load.</summary>
    Measuring,
    /// <summary>Second half: the check of the incoming streams, in groups.</summary>
    Arrival,
    /// <summary>Outcome on screen.</summary>
    Done,
}

/// <summary>A row of the camera table.</summary>
public sealed record PerformanceStreamRow(string Name, string Stream, string Shown, TonedText Lost, string Stutter, TonedText Received);

/// <summary>
/// The performance test, in two halves:
/// 1. for half a minute one reading per second of the counters of the streams on screen and of the
///    PC load: does this PC handle the layout without stutter? (<see cref="PerformanceTestRun"/>);
/// 2. for each camera one more session on the same address for twenty seconds, in groups
///    of three: does the stream arrive whole? (<see cref="StreamContinuityProbe"/>). It is the diagnostics of the
///    path between this PC and the source it is connected to.
///
/// The pace is set by the window: a timer on the UI thread that, while
/// <see cref="IsSampling"/>, reads the LibVLC counters and passes them to <see cref="TickAsync"/>.
/// The sessions of the second half are closed by <see cref="Dispose"/> (window closed) or by
/// a new test. The evaluations live in the services; here phases, timings and texts on screen.
///
/// Created and used from the UI thread.
/// </summary>
public sealed partial class PerformanceTestViewModel : ObservableObject, IDisposable
{
    /// <summary>Initial wait: the streams just (re)started have to settle down.</summary>
    public const int WarmupSeconds = 10;
    public const int TestSeconds = 30;
    /// <summary>Duration of the check of each stream: more than the 13 s cycle seen on a faulty channel.</summary>
    public const int ContinuitySeconds = 20;
    /// <summary>Streams checked together: each one is one more session on the source.</summary>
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

    /// <param name="cameras">The cameras on screen at opening: channel and name.</param>
    public PerformanceTestViewModel(IReadOnlyList<(int Channel, string Name)> cameras, PerformanceTestEffects effects)
    {
        _cameras = cameras;
        _effects = effects;
        RunningText = TextLookup.FormatCount(cameras.Count, PerformanceText.RunningTextOne, PerformanceText.RunningTextMany);
        RemainingText = SystemText = ResultText = string.Empty;
        CloseLabel = PerformanceText.CancelButton;
        CopyLabel = PerformanceText.CopyResultButton;
        Verdict = Arrival = TonedText.Empty;
        Findings = Suggestions = [];
        Streams = [];
    }

    // ------------------------------------------------------------------ State on screen

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSampling))]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    [NotifyCanExecuteChangedFor(nameof(CopyCommand))]
    [NotifyCanExecuteChangedFor(nameof(RepeatCommand))]
    public partial PerformanceTestPhase Phase { get; private set; }

    /// <summary>True in the initial wait and in the first half: the window runs the timer.</summary>
    public bool IsSampling => Phase is PerformanceTestPhase.Warmup or PerformanceTestPhase.Measuring;

    /// <summary>The test has no outcome yet: the panel of the running test is visible.</summary>
    public bool IsRunning => !HasResult;

    /// <summary>The outcome, "Copy result" and "Run again" are visible.</summary>
    public bool HasResult => Phase == PerformanceTestPhase.Done;

    /// <summary>What is being measured, during the test.</summary>
    public string RunningText { get; }

    /// <summary>How far the test has got, under the bar.</summary>
    [ObservableProperty]
    public partial string RemainingText { get; private set; }

    /// <summary>Progress from 0 to 1, over both halves.</summary>
    [ObservableProperty]
    public partial double Progress { get; private set; }

    /// <summary>"Cancel" during the test, "Close" once the outcome is ready.</summary>
    [ObservableProperty]
    public partial string CloseLabel { get; private set; }

    [ObservableProperty]
    public partial string CopyLabel { get; private set; }

    /// <summary>The verdict on the PC.</summary>
    [ObservableProperty]
    public partial TonedText Verdict { get; private set; }

    /// <summary>The verdict on the incoming streams.</summary>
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

    /// <summary>The outcome as text, for "Copy result" (and for the log).</summary>
    public string ResultText { get; private set; }

    private int ContinuityBatches => (_cameras.Count + ContinuityBatch - 1) / ContinuityBatch;

    private double TotalSeconds => TestSeconds + ContinuityBatches * ContinuitySeconds;

    // ------------------------------------------------------------------ Start and close

    /// <summary>
    /// Starts (or restarts) the test from the beginning: a stream check still running is cancelled,
    /// and its sessions closed.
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
        CloseLabel = PerformanceText.CancelButton;
        CopyLabel = PerformanceText.CopyResultButton;
        RemainingText = PerformanceText.WaitingForStreams;
        Phase = PerformanceTestPhase.Warmup;
    }

    /// <summary>Window closed: cancels the stream check, which closes its sessions at once.</summary>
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
    private void Copy() => CopyLabel = _effects.CopyToClipboard(ResultText) ? PerformanceText.Copied : PerformanceText.ClipboardBusy;

    // ------------------------------------------------------------------ first half: the PC

    /// <summary>
    /// A second has passed: the window passes the counters of the streams on screen. On the last reading
    /// of the first half the check of the incoming streams starts, and the task returned ends with
    /// it (with the outcome on screen, or right after a cancellation).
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

        // The bar covers both halves of the test
        Progress = Math.Min(1, now / TestSeconds) * TestSeconds / TotalSeconds;
        RemainingText = TextLookup.FormatCount(Math.Max(0, TestSeconds - (int)now), PerformanceText.PcLoadRemainingOne, PerformanceText.PcLoadRemainingMany);

        if (now < TestSeconds) return Task.CompletedTask;
        Phase = PerformanceTestPhase.Arrival;
        return CheckArrivalAsync(_run, _cts.Token);
    }

    /// <summary>One second of the initial wait; on the last, the starting point of frames and processor time.</summary>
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

    // ------------------------------------------------------------------ second half: the incoming streams

    /// <summary>
    /// Checks in groups how the streams arrive. Each check is one more RTSP session,
    /// closed as soon as it is done: in groups of three the session limits of the devices are not approached.
    /// </summary>
    private async Task CheckArrivalAsync(PerformanceTestRun run, CancellationToken token)
    {
        var results = new Dictionary<int, ContinuityResult>();
        var batches = _cameras.Chunk(ContinuityBatch).ToList();
        for (int b = 0; b < batches.Count && !token.IsCancellationRequested; b++)
        {
            RemainingText = TextLookup.Format(PerformanceText.CheckingStreams, string.Join(", ", batches[b].Select(c => c.Name)));
            await CheckBatchAsync(batches[b], b, results, token);
        }

        if (token.IsCancellationRequested) return;       // window closed or test repeated

        // The verdict on the PC comes after: the streams that already arrive incomplete must not be charged to it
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
                ? Task.FromResult(ContinuityResult.Failed(PerformanceText.CameraNotPlaying))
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

    // ------------------------------------------------------------------ outcome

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
            (c.Name, continuity.TryGetValue(c.Channel, out var r) ? r : ContinuityResult.Failed(PerformanceText.NotChecked))).ToList());
        Arrival = new TonedText(arrival.Headline, arrival.AllComplete ? TextTone.Success : TextTone.Warning);

        Findings = report.Findings.Concat(arrival.Findings).ToList();

        // The cameras on screen that never gave counters appear in the list too
        var measured = report.Streams.ToDictionary(s => s.Channel);
        Streams = _cameras.Select(camera => Row(camera, measured, continuity, culture)).ToList();

        SystemText = TextLookup.Format(PerformanceText.SystemSummary, report.SystemCpuAverage, report.SystemCpuPeak,
            report.AppCpuAverage, report.AppMemoryMb, report.FreeMemoryPercentMin, gpu);

        Suggestions = report.Suggestions.Concat(arrival.Suggestions).Distinct().ToList();

        ResultText = BuildResultText(report, arrival, continuity, gpu);
        Log.Info("PerformanceTest", ResultForLog(report, continuity));

        Progress = 1;
        CloseLabel = PerformanceText.CloseButton;
        Phase = PerformanceTestPhase.Done;
    }

    /// <summary>The row of a camera: how it went on screen and how its stream arrives.</summary>
    private PerformanceStreamRow Row((int Channel, string Name) camera, Dictionary<int, StreamResult> measured,
        Dictionary<int, ContinuityResult> continuity, CultureInfo culture)
    {
        string stream = StreamLabel(camera.Channel);
        var received = continuity.TryGetValue(camera.Channel, out var c) ? c : null;
        var receivedText = new TonedText(received?.Describe() ?? PerformanceText.NotChecked,
            received == null || !received.Measured ? TextTone.Muted
            : received.IsComplete ? TextTone.Primary : TextTone.Warning);

        if (!measured.TryGetValue(camera.Channel, out var s) || s.Level == PerformanceLevel.NoData)
            return new PerformanceStreamRow(camera.Name, stream, PerformanceText.NotMeasured, new TonedText("—", TextTone.Muted), "—", receivedText);

        return new PerformanceStreamRow(
            camera.Name,
            stream,
            s.ShownPerSecond.ToString("0.0", culture),
            new TonedText(s.LostPercent.ToString("0.#", culture) + "%", LostTone(s)),
            s.LocalStutterSeconds + " s",
            receivedText);
    }

    /// <summary>Gray if the stream already arrives incomplete (the lost ones are a consequence), otherwise the level.</summary>
    private static TextTone LostTone(StreamResult stream) => stream.SourceLimited ? TextTone.Muted : stream.Level switch
    {
        PerformanceLevel.Good => TextTone.Primary,
        PerformanceLevel.Borderline => TextTone.Warning,
        _ => TextTone.Danger
    };

    /// <summary>Text to copy: next to the name the stream, at the end how they arrived.</summary>
    private string BuildResultText(PerformanceReport report, ContinuitySummary arrival, Dictionary<int, ContinuityResult> continuity, string gpu)
    {
        var labelled = _cameras.ToDictionary(c => c.Channel, c => $"{c.Name} ({StreamLabel(c.Channel)})");
        return PerformanceTestRun.ToText(report, labelled)
               + Environment.NewLine + gpu
               + Environment.NewLine + arrival.Headline + Environment.NewLine
               + string.Join(Environment.NewLine, _cameras.Select(c =>
                     TextLookup.Format(PerformanceText.ReceivedLine, c.Name,
                         continuity.TryGetValue(c.Channel, out var r) ? r.Describe() : PerformanceText.NotChecked)))
               + Environment.NewLine;
    }

    /// <summary>
    /// The outcome for the log, in English whatever the interface language: the verdict and the
    /// measured numbers, per camera how it went on screen and how its stream arrived.
    /// </summary>
    private static string ResultForLog(PerformanceReport report, Dictionary<int, ContinuityResult> continuity)
    {
        var invariant = CultureInfo.InvariantCulture;
        var system = string.Create(invariant,
            $"Result {report.Level} over {report.DurationSeconds:0} s: processor {report.SystemCpuAverage:0}% on average, {report.SystemCpuPeak:0}% at peak, " +
            $"this program {report.AppCpuAverage:0}% and {report.AppMemoryMb:0} MB, free memory at least {report.FreeMemoryPercentMin:0}%, " +
            $"arrival gaps shared by several cameras {report.SharedArrivalGapSeconds} s");
        var screen = report.Streams.Select(s => string.Create(invariant,
            $"CH{s.Channel} {s.Level}: {s.ShownPerSecond:0.0} frames/s, lost {s.LostPercent:0.#}%, stutter {s.LocalStutterSeconds} s, " +
            $"arrival gaps {s.ArrivalGapSeconds} s, source limited {s.SourceLimited}"));
        var arrival = continuity.OrderBy(c => c.Key).Select(c => string.Create(invariant,
            $"CH{c.Key} arrival: measured {c.Value.Measured}, complete {c.Value.IsComplete}, pace {c.Value.Pace:0.00}, " +
            $"jumps {c.Value.Jumps.Count}, missing {c.Value.MissingSeconds:0.#} s, longest silence {c.Value.LongestSilenceSeconds:0.#} s"));
        return string.Join(" | ", screen.Prepend(system).Concat(arrival));
    }

    private string StreamLabel(int channel) => _effects.ActiveQuality(channel) switch
    {
        StreamQuality.SubStream => PerformanceText.StreamSub,
        StreamQuality.MainStream => PerformanceText.StreamMain,
        _ => "—"
    };
}
