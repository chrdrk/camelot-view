using System.Collections.Concurrent;
using System.Globalization;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// The performance test without a window: the model with a manual clock, invented counters
/// passed as the window's timer would, and fake stream checks in place of the RTSP sessions.
/// The tests run on a single thread, as on the interface (<see cref="UiThread"/>).
/// </summary>
public class PerformanceTestViewModelTests
{
    private const string Gpu = "Scheda video: finta";

    /// <summary>A clock that advances only when the test says so.</summary>
    internal sealed class ManualClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public void Advance(double seconds) => Interlocked.Add(ref _ticks, (long)(seconds * TimeSpan.TicksPerSecond));
    }

    private static ContinuityResult Complete() => new(true, null, 500, 20, 25, 1.0, [], 0, 0);

    internal static ContinuityResult WithJump() => new(true, null, 400, 20, 20, 1.0, [new ContinuityJump(8, 4)], 4, 0);

    /// <summary>The fake dependencies: they remember the checks opened, closed and the copied text.</summary>
    internal sealed class Fakes
    {
        public ManualClock Clock { get; } = new();
        public Dictionary<int, string> Urls { get; } = new() { [1] = "rtsp://192.0.2.10/ch01.264", [2] = "rtsp://192.0.2.10/ch02_sub.264", [3] = "rtsp://192.0.2.10/ch03.264" };
        public Dictionary<int, StreamQuality> Qualities { get; } = new() { [1] = StreamQuality.MainStream, [2] = StreamQuality.SubStream, [3] = StreamQuality.MainStream };
        public Dictionary<string, ContinuityResult> Answers { get; } = new(StringComparer.Ordinal);
        public ConcurrentQueue<(string Url, double Seconds)> Probes { get; } = new();
        public int OpenProbes;

        /// <summary>If set, every check waits for the go (or the cancellation).</summary>
        public ManualResetEventSlim? Gate { get; set; }
        public TaskCompletionSource ProbeReached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<string> Copied { get; } = [];
        public bool ClipboardBusy { get; set; }
        private double _cpuSeconds;

        public PerformanceTestEffects Effects() => new(
            () => new ProcessUsage(TimeSpan.FromSeconds(_cpuSeconds += 0.4), 800),
            () => 20,
            () => 50,
            4,
            () => Gpu,
            text => { Copied.Add(text); return !ClipboardBusy; },
            channel => Urls.GetValueOrDefault(channel),
            channel => Qualities.TryGetValue(channel, out var q) ? q : null,
            Probe,
            Clock);

        private ContinuityResult Probe(string url, double seconds, CancellationToken token)
        {
            Probes.Enqueue((url, seconds));
            Interlocked.Increment(ref OpenProbes);
            try
            {
                ProbeReached.TrySetResult();
                try
                {
                    Gate?.Wait(token);
                }
                catch (OperationCanceledException)
                {
                    return ContinuityResult.Failed("Controllo annullato");
                }
                return Answers.GetValueOrDefault(url) ?? Complete();
            }
            finally
            {
                Interlocked.Decrement(ref OpenProbes);
            }
        }
    }

    internal static readonly (int Channel, string Name)[] Cameras = [(1, "Ingresso"), (2, "Cortile"), (3, "Retro"), (5, "Garage")];

    private static (Fakes Fakes, PerformanceTestViewModel Model) Open((int Channel, string Name)[]? cameras = null)
    {
        var fakes = new Fakes();
        var model = new PerformanceTestViewModel(cameras ?? Cameras, fakes.Effects());
        model.Start();
        return (fakes, model);
    }

    /// <summary>
    /// Initial wait and first half, one tick per second like the window's timer:
    /// <paramref name="perSecond"/> gives the frames shown and lost of every stream with counters
    /// (channel 5 has none). Returns the task of the last tick, that is the stream check.
    /// </summary>
    internal static Task RunFirstHalf(PerformanceTestViewModel model, ManualClock clock, Func<int, (int Shown, int Lost)> perSecond)
    {
        int[] withCounters = [1, 2, 3];
        var totals = withCounters.ToDictionary(c => c, _ => (Shown: 0, Lost: 0, Bytes: 0L));
        Dictionary<int, StreamCounters> Counters() =>
            totals.ToDictionary(t => t.Key, t => new StreamCounters(t.Value.Shown, t.Value.Lost, 0, 0, t.Value.Bytes));

        for (int i = 0; i < PerformanceTestViewModel.WarmupSeconds; i++)
        {
            clock.Advance(1);
            Assert.Same(Task.CompletedTask, model.TickAsync(Counters()));
        }

        Task last = Task.CompletedTask;
        for (int second = 1; second <= PerformanceTestViewModel.TestSeconds; second++)
        {
            clock.Advance(1);
            foreach (var c in withCounters)
            {
                var (shown, lost) = perSecond(second);
                totals[c] = (totals[c].Shown + shown, totals[c].Lost + lost, totals[c].Bytes + 500_000);
            }
            last = model.TickAsync(Counters());
        }
        return last;
    }

    internal static (int, int) Regular(int second) => (second % 2 == 0 ? 27 : 23, 0);

    private static string Number(double value, string format) => value.ToString(format, CultureInfo.CurrentCulture);

    [Fact]
    public void At_start_it_waits_for_the_streams_and_has_no_result()
    {
        var (_, model) = Open();

        Assert.Equal(PerformanceTestPhase.Warmup, model.Phase);
        Assert.True(model.IsSampling);
        Assert.True(model.IsRunning);
        Assert.False(model.HasResult);
        Assert.Equal("Attendo che i flussi siano a regime…", model.RemainingText);
        Assert.StartsWith("Misuro la disposizione a video (4 telecamere): prima se questo PC la regge", model.RunningText, StringComparison.Ordinal);
        Assert.Equal(("Annulla", "Copia risultato", 0.0), (model.CloseLabel, model.CopyLabel, model.Progress));
        Assert.False(model.CopyCommand.CanExecute(null));
        Assert.False(model.RepeatCommand.CanExecute(null));
    }

    [Fact]
    public void After_ten_seconds_it_measures_and_counts_down_over_both_halves()
    {
        var (fakes, model) = Open();
        var none = new Dictionary<int, StreamCounters>();

        for (int i = 1; i < PerformanceTestViewModel.WarmupSeconds; i++) model.TickAsync(none);
        Assert.Equal(PerformanceTestPhase.Warmup, model.Phase);
        model.TickAsync(none);
        Assert.Equal(PerformanceTestPhase.Measuring, model.Phase);
        Assert.True(model.IsSampling);

        // A tick with no time elapsed does not count
        model.TickAsync(none);
        Assert.Equal("Attendo che i flussi siano a regime…", model.RemainingText);

        fakes.Clock.Advance(1);
        model.TickAsync(none);
        Assert.Equal("Carico del PC: restano 29 secondi", model.RemainingText);
        // 4 cameras = two check groups: 30 s of measurement out of 30 + 2 × 20
        Assert.Equal(1.0 / 70, model.Progress, 6);
        Assert.Empty(fakes.Probes);
    }

    [Fact]
    public void At_the_end_of_the_measurement_it_checks_the_streams_in_groups_of_three_and_shows_the_result() => UiThread.Run(async () =>
    {
        var (fakes, model) = Open();
        fakes.Answers[fakes.Urls[2]] = WithJump();
        fakes.Gate = new ManualResetEventSlim(false);

        var arrival = RunFirstHalf(model, fakes.Clock, Regular);

        Assert.Equal(PerformanceTestPhase.Arrival, model.Phase);
        Assert.False(model.IsSampling);
        Assert.False(model.HasResult);
        Assert.Equal("Flussi in arrivo: controllo Ingresso, Cortile, Retro", model.RemainingText);
        await fakes.ProbeReached.Task;

        // The bar advances with the time of the check
        fakes.Clock.Advance(10);
        for (int i = 0; i < 50 && model.Progress < 0.5; i++) await Task.Delay(100);
        Assert.Equal(40.0 / 70, model.Progress, 6);

        fakes.Gate.Set();
        await arrival;

        // First group: three sessions of 20 s; the second (Garage) has no stream on screen
        Assert.Equal(fakes.Urls.Values.Order(StringComparer.Ordinal), fakes.Probes.Select(p => p.Url).Order(StringComparer.Ordinal));
        Assert.All(fakes.Probes, p => Assert.Equal(PerformanceTestViewModel.ContinuitySeconds, p.Seconds));
        Assert.Equal(0, fakes.OpenProbes);

        Assert.Equal(PerformanceTestPhase.Done, model.Phase);
        Assert.True(model.HasResult);
        Assert.False(model.IsRunning);
        Assert.Equal((1.0, "Chiudi"), (model.Progress, model.CloseLabel));
        Assert.True(model.CopyCommand.CanExecute(null));
        Assert.True(model.RepeatCommand.CanExecute(null));

        Assert.Equal(new TonedText("Questo PC regge senza scatti", TextTone.Success), model.Verdict);
        Assert.Equal(new TonedText("Flussi in arrivo: 1 su 3 incompleto", TextTone.Warning), model.Arrival);
        Assert.Contains(model.Findings, f => f.StartsWith("«Cortile» arriva incompleta", StringComparison.Ordinal));
        Assert.True(model.HasSuggestions);
        Assert.Contains(model.Suggestions, s => s.StartsWith("Per i flussi incompleti", StringComparison.Ordinal));
        Assert.EndsWith(Gpu + ".", model.SystemText, StringComparison.Ordinal);
        Assert.StartsWith("Processore del PC: 20% in media", model.SystemText, StringComparison.Ordinal);

        var rows = model.Streams;
        Assert.Equal(["Ingresso", "Cortile", "Retro", "Garage"], rows.Select(r => r.Name));
        Assert.Equal(["principale", "secondario", "principale", "—"], rows.Select(r => r.Stream));
        Assert.Equal(new PerformanceStreamRow("Ingresso", "principale", Number(25, "0.0"), new TonedText("0%", TextTone.Primary), "0 s",
            new TonedText("completo", TextTone.Primary)), rows[0]);
        // Stream that arrives incomplete: the lost frames are a consequence, in gray
        Assert.Equal(TextTone.Muted, rows[1].Lost.Tone);
        Assert.Equal(new TonedText($"1 salto, mancano {Number(4, "0.#")} s", TextTone.Warning), rows[1].Received);
        Assert.Equal(new PerformanceStreamRow("Garage", "—", "non misurata", new TonedText("—", TextTone.Muted), "—",
            new TonedText("non controllato", TextTone.Muted)), rows[3]);
    });

    [Fact]
    public void The_text_to_copy_has_result_streams_graphics_card_and_received_streams() => UiThread.Run(async () =>
    {
        var (fakes, model) = Open();
        fakes.Answers[fakes.Urls[2]] = WithJump();
        await RunFirstHalf(model, fakes.Clock, Regular);

        var text = model.ResultText;
        Assert.StartsWith("Prova prestazioni (30 s): Questo PC regge senza scatti", text, StringComparison.Ordinal);
        Assert.Contains($"Ingresso (principale): {Number(25, "0.0")} fotogrammi/s", text, StringComparison.Ordinal);
        Assert.Contains("Cortile (secondario): ", text, StringComparison.Ordinal);
        string nl = Environment.NewLine;
        Assert.EndsWith(
            nl + Gpu + nl + "Flussi in arrivo: 1 su 3 incompleto" + nl +
            "Ingresso: flusso ricevuto completo" + nl +
            $"Cortile: flusso ricevuto 1 salto, mancano {Number(4, "0.#")} s" + nl +
            "Retro: flusso ricevuto completo" + nl +
            "Garage: flusso ricevuto non controllato" + nl,
            text, StringComparison.Ordinal);

        model.CopyCommand.Execute(null);
        Assert.Equal([text], fakes.Copied);
        Assert.Equal("Copiato", model.CopyLabel);

        fakes.ClipboardBusy = true;
        model.CopyCommand.Execute(null);
        Assert.Equal("Appunti occupati, riprova", model.CopyLabel);
    });

    [Fact]
    public void A_PC_that_loses_frames_has_the_result_in_red() => UiThread.Run(async () =>
    {
        var (fakes, model) = Open([(1, "Ingresso"), (3, "Retro")]);

        await RunFirstHalf(model, fakes.Clock, _ => (21, 5));

        Assert.Equal(new TonedText("Questo PC non regge: il video va a scatti", TextTone.Danger), model.Verdict);
        Assert.Equal(new TonedText("Flussi in arrivo: tutti completi", TextTone.Success), model.Arrival);
        Assert.All(model.Streams, r => Assert.Equal(TextTone.Danger, r.Lost.Tone));
        Assert.True(model.HasSuggestions);
    });

    [Fact]
    public void Closing_during_the_stream_check_closes_the_sessions_and_gives_no_result() => UiThread.Run(async () =>
    {
        var (fakes, model) = Open();
        fakes.Gate = new ManualResetEventSlim(false);

        var arrival = RunFirstHalf(model, fakes.Clock, Regular);
        await fakes.ProbeReached.Task;
        model.Dispose();                                        // the window closes
        await arrival;

        Assert.Equal(0, fakes.OpenProbes);
        Assert.Equal(3, fakes.Probes.Count);                    // the second group does not start
        Assert.False(model.HasResult);
        Assert.Equal(TonedText.Empty, model.Verdict);
        Assert.Equal("", model.ResultText);
    });

    [Fact]
    public void Closing_during_the_wait_starts_no_check()
    {
        var (fakes, model) = Open();
        for (int i = 0; i < 5; i++) model.TickAsync(new Dictionary<int, StreamCounters>());

        model.Dispose();
        model.Dispose();                                        // a second close does no harm

        Assert.Empty(fakes.Probes);
        Assert.False(model.HasResult);
    }

    [Fact]
    public void Repeat_starts_over_with_new_measurements() => UiThread.Run(async () =>
    {
        var (fakes, model) = Open([(1, "Ingresso")]);
        await RunFirstHalf(model, fakes.Clock, _ => (21, 5));
        Assert.Equal(TextTone.Danger, model.Verdict.Tone);
        model.CopyCommand.Execute(null);

        model.RepeatCommand.Execute(null);

        Assert.Equal(PerformanceTestPhase.Warmup, model.Phase);
        Assert.True(model.IsSampling);
        Assert.True(model.IsRunning);
        Assert.False(model.HasResult);
        Assert.Equal((0.0, "Annulla", "Copia risultato"), (model.Progress, model.CloseLabel, model.CopyLabel));
        Assert.Equal("Attendo che i flussi siano a regime…", model.RemainingText);
        Assert.False(model.RepeatCommand.CanExecute(null));

        // The second test does not carry over the lost frames of the first
        await RunFirstHalf(model, fakes.Clock, Regular);
        Assert.Equal(new TonedText("Questo PC regge senza scatti", TextTone.Success), model.Verdict);
        Assert.Equal(2, fakes.Probes.Count);
    });
}
