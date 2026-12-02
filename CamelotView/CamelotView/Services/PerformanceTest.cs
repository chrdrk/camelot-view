using System.Globalization;
using System.Text;
using CamelotView.Localization;

namespace CamelotView.Services;

/// <summary>
/// Counters of a stream read from LibVLC (absolute values since the start of the stream).
/// <paramref name="ReadBytes"/> are the bytes received from the network: they say whether the data is
/// arriving, regardless of what the PC then manages to show.
/// </summary>
public readonly record struct StreamCounters(int Displayed, int Lost, int Corrupted, int Discontinuities, long ReadBytes = 0);

/// <summary>A reading during the test: counters of every channel and load of the PC in that interval.</summary>
public sealed record PerformanceSample(
    double IntervalSeconds,
    IReadOnlyDictionary<int, StreamCounters> Streams,
    double AppCpuPercent,
    double SystemCpuPercent,
    double AppMemoryMb,
    double FreeMemoryPercent);

public enum PerformanceLevel
{
    /// <summary>Smooth video, with headroom.</summary>
    Good,
    /// <summary>Some frames lost or resources almost exhausted.</summary>
    Borderline,
    /// <summary>Evident stutters.</summary>
    Insufficient,
    /// <summary>No measurable stream.</summary>
    NoData
}

/// <summary>
/// Outcome of a camera. Everything that is "local" concerns this PC: frames that arrived
/// but were not shown in time (<see cref="LostPercent"/>) and seconds in which the data arrived but
/// much less of it reached the screen (<see cref="LocalStutterSeconds"/>). The seconds in which the data
/// did not arrive at all (<see cref="ArrivalGapSeconds"/>) concern camera, recorder
/// or network, and the frames lost around there are not charged to the PC.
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
/// Performance test: collects one reading per second of the counters of the streams on screen
/// and decides whether the PC handles them <b>without stutters</b>. Only the computation is here
/// (covered by the tests); the reading of the counters and the interface are outside.
///
/// It distinguishes two things that look the same on screen:
/// - the PC cannot keep up: the data arrives regularly but the frames are lost or not shown;
/// - the data does not arrive: in that second much less than usual comes in from the network. If it happens
///   to several cameras in the same seconds, the one that cannot keep up is the recorder (or the network).
///
/// LibVLC updates the counters about once a second, so denser readings would not
/// give more detail: that is why the thresholds on the single second are wide (with an idle PC
/// a "normal" second ranges between 21 and 27 frames out of 25).
/// </summary>
public sealed class PerformanceTestRun
{
    /// <summary>Beyond this share of lost frames the stutters are visible.</summary>
    public const double LostInsufficientPercent = 5.0;
    /// <summary>
    /// Below this share the lost frames are background noise: LibVLC discards between
    /// 0.1% and 1% of them even on a completely idle PC (measured on regular streams at 25/s).
    /// </summary>
    public const double LostBorderlinePercent = 2.0;
    /// <summary>A second counts as a stutter if it shows less than this part of the stream's average.</summary>
    public const double StutterRatio = 0.6;
    /// <summary>
    /// A second counts as "data not arrived" if less than this part of the usual comes in.
    /// The threshold is low on purpose: on a still scene the key frame weighs as much as
    /// all the others of the second, so a reading that contains none is already worth
    /// half of the usual without anything missing (measured: with 0.4 it gave false alarms).
    /// </summary>
    public const double ArrivalGapRatio = 0.2;
    public const double CpuSaturatedPercent = 85.0;
    public const double CpuHighPercent = 70.0;
    public const double FreeMemoryLowPercent = 10.0;

    private readonly record struct Interval(double Seconds, int Shown, int Lost, long Bytes);

    private sealed class StreamTrack
    {
        public StreamCounters? Previous;
        /// <summary>One element per reading of the test; null if in that reading the stream was not measurable.</summary>
        public readonly List<Interval?> Intervals = new();
        public int Glitches;
    }

    private readonly Dictionary<int, StreamTrack> _streams = new();
    private readonly List<PerformanceSample> _samples = new();
    private bool _hasBaseline;

    public int SampleCount => _samples.Count;

    /// <summary>
    /// Adds a reading. The first one only serves as a starting point for the counters.
    /// </summary>
    public void Add(PerformanceSample sample)
    {
        bool baseline = !_hasBaseline;
        _hasBaseline = true;
        foreach (var channel in sample.Streams.Keys)
        {
            if (_streams.ContainsKey(channel)) continue;
            var added = new StreamTrack();
            // Stream that appeared after the test started: the previous readings stay empty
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
                        // Counters restarted from zero: the stream reconnected during the test
                        track.Glitches++;
                    }
                    else
                    {
                        // A byte counter that goes backwards (counter wrap-around) counts as "don't know"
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
    /// Channels whose stream already arrives incomplete at this PC (from the check of the frame
    /// times, <see cref="StreamContinuityProbe"/>). A stream delivered slowed down or in
    /// jumps makes even the fastest PC lose frames, because they arrive late: for
    /// those channels lost frames and stutters are not charged to the PC.
    /// </param>
    public PerformanceReport Evaluate(IReadOnlySet<int>? incompleteArrival = null)
    {
        // For each reading, how many cameras were not receiving data
        var gapsPerSample = new int[_samples.Count];
        int streamsWithArrivalData = 0;
        var results = new List<StreamResult>();
        foreach (var (channel, track) in _streams.OrderBy(s => s.Key))
            results.Add(EvaluateStream(channel, track, incompleteArrival?.Contains(channel) == true, gapsPerSample, ref streamsWithArrivalData));

        var load = Load.From(_samples);

        // Seconds in which at least half of the cameras (and at least two) were without data together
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
            findings.Add(PerformanceText.NoMeasurableStream);
            suggestions.Add(PerformanceText.SuggestCheckConnected);
            return Report(PerformanceLevel.NoData);
        }

        int measuredCount = measured.Count;
        int missing = results.Count - measuredCount;

        // The verdict on the PC is made only on the streams that reach it whole
        int excluded = measured.Count(r => r.SourceLimited);
        if (excluded > 0 && excluded < measuredCount)
            measured = measured.Where(r => !r.SourceLimited).ToList();

        var verdict = JudgePc(measured, load, findings, suggestions);

        if (load.FreeMin < FreeMemoryLowPercent)
        {
            if (verdict == PerformanceLevel.Good) verdict = PerformanceLevel.Borderline;
            findings.Add(TextLookup.Format(PerformanceText.MemoryAlmostFull, load.FreeMin));
            suggestions.Add(PerformanceText.SuggestCloseProgramsMemory);
        }

        DescribeArrival(measured, sharedGaps, findings, suggestions);
        DescribeExcluded(excluded, measuredCount, findings);
        if (missing > 0)
            findings.Add(TextLookup.FormatCount(missing, PerformanceText.CamerasNotPlayingOne, PerformanceText.CamerasNotPlayingMany));

        return Report(verdict);
    }

    /// <summary>The load of the PC during the test, from the readings made once a second.</summary>
    private readonly record struct Load(double Duration, double AppCpu, double SystemCpu, double SystemPeak, double Memory, double FreeMin)
    {
        public static Load From(List<PerformanceSample> samples) => samples.Count == 0
            ? new Load(0, 0, 0, 0, 0, 100)
            : new Load(samples.Sum(s => s.IntervalSeconds), samples.Average(s => s.AppCpuPercent), samples.Average(s => s.SystemCpuPercent),
                samples.Max(s => s.SystemCpuPercent), samples.Max(s => s.AppMemoryMb), samples.Min(s => s.FreeMemoryPercent));
    }

    /// <summary>
    /// The measurement of a stream: frames shown per second, how many lost here, how many seconds
    /// with stutters, how many seconds without incoming data. Marks in <paramref name="gapsPerSample"/> the
    /// readings in which no data was reaching this stream.
    /// </summary>
    private static StreamResult EvaluateStream(int channel, StreamTrack track, bool sourceLimited, int[] gapsPerSample, ref int streamsWithArrivalData)
    {
        var valid = track.Intervals.Where(i => i.HasValue).Select(i => i!.Value).ToList();
        double seconds = valid.Sum(i => i.Seconds);
        int shown = valid.Sum(i => i.Shown), lost = valid.Sum(i => i.Lost);
        if (seconds <= 0 || shown + lost == 0)
            return new StreamResult(channel, 0, 0, 0, 0, track.Glitches, PerformanceLevel.NoData);

        // Usual rate of the incoming data: the median is not affected by the empty seconds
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
    /// Goes through the readings of a stream and separates what depends on the source from what depends on the
    /// PC: the seconds without incoming data (gaps), and outside the gaps the lost frames and the seconds
    /// with stutters.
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
                // The frames lost right after a gap are the tail of the gap (they all arrive
                // together and late) and do not count. The others are charged to the PC
                lostLocal += interval.Lost;
                if (interval.Seconds > 0 && interval.Shown / interval.Seconds < average * StutterRatio) localStutter++;
            }
            previousWasGap = gap;
        }
        return (gaps, localStutter, lostLocal);
    }

    /// <summary>True if in that reading the data that arrived is much less than usual.</summary>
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

    /// <summary>The verdict on the PC from the streams that reach it whole, with the sentences that explain it.</summary>
    private static PerformanceLevel JudgePc(List<StreamResult> measured, Load load, List<string> findings, List<string> suggestions)
    {
        var level = measured.Max(r => r.Level);
        int struggling = measured.Count(r => r.Level != PerformanceLevel.Good);
        bool cpuSaturated = load.SystemCpu >= CpuSaturatedPercent;
        bool cpuHigh = load.SystemCpu >= CpuHighPercent;
        double worstLost = measured.Max(r => r.LostPercent);

        // Few cameras struggling while all the others are not, with an idle processor: a PC
        // under strain would struggle on all of them. The defect is in those streams
        bool isolated = struggling > 0 && measured.Count >= 3 && struggling * 3 <= measured.Count && !cpuSaturated;

        if (isolated)
        {
            findings.Add(TextLookup.Format(PerformanceText.IsolatedHandlesLayout, measured.Count - struggling, measured.Count, load.SystemCpu));
            findings.Add(struggling == 1
                ? TextLookup.Format(PerformanceText.IsolatedOneStutters, worstLost)
                : TextLookup.Format(PerformanceText.IsolatedSomeStutter, struggling, worstLost));
            suggestions.Add(PerformanceText.SuggestCheckEncoding);
            return cpuHigh ? PerformanceLevel.Borderline : PerformanceLevel.Good;
        }

        if (struggling > 0)
        {
            findings.Add(TextLookup.Format(TextLookup.Plural(struggling, PerformanceText.PcCannotKeepUpOne, PerformanceText.PcCannotKeepUpMany), struggling, measured.Count, worstLost));
            DescribeLimit(cpuSaturated, load.SystemCpu, findings, suggestions);
            return level;
        }

        findings.Add(TextLookup.FormatCount(measured.Count, PerformanceText.HandlesLayoutNoStutterOne, PerformanceText.HandlesLayoutNoStutterMany));
        if (cpuHigh)
        {
            findings.Add(TextLookup.Format(PerformanceText.CpuBusy, load.SystemCpu));
            suggestions.Add(PerformanceText.SuggestCloseHeavyPrograms);
            return PerformanceLevel.Borderline;
        }

        findings.Add(TextLookup.Format(PerformanceText.Headroom, load.SystemCpu, load.AppCpu));
        return level;
    }

    /// <summary>When it is the PC that cannot keep up: where the limit is, processor or graphics card.</summary>
    private static void DescribeLimit(bool cpuSaturated, double systemCpu, List<string> findings, List<string> suggestions)
    {
        if (cpuSaturated)
        {
            findings.Add(TextLookup.Format(PerformanceText.CpuSaturated, systemCpu));
            suggestions.Add(PerformanceText.SuggestAutoQuality);
            suggestions.Add(PerformanceText.SuggestFewerCameras);
            suggestions.Add(PerformanceText.SuggestHardwareDecoding);
        }
        else
        {
            findings.Add(TextLookup.Format(PerformanceText.CpuNotSaturated, systemCpu));
            suggestions.Add(PerformanceText.SuggestOtherGpu);
            suggestions.Add(PerformanceText.SuggestTurnOffHardwareDecoding);
            suggestions.Add(PerformanceText.SuggestUpdateDrivers);
        }
    }

    /// <summary>Data not arrived: it does not change the verdict on the PC, but it must be said because it is visible on screen.</summary>
    private static void DescribeArrival(List<StreamResult> measured, int sharedGaps, List<string> findings, List<string> suggestions)
    {
        int withGaps = measured.Count(r => r.ArrivalGapSeconds > 0);
        if (sharedGaps > 0)
        {
            findings.Add(TextLookup.FormatCount(sharedGaps, PerformanceText.SharedGapsOne, PerformanceText.SharedGapsMany));
            suggestions.Add(PerformanceText.SuggestLightenRecorder);
        }
        else if (withGaps > 0)
        {
            findings.Add(TextLookup.FormatCount(withGaps, PerformanceText.StreamsWithGapsOne, PerformanceText.StreamsWithGapsMany));
            suggestions.Add(PerformanceText.SuggestCheckNetworkRecorder);
        }
    }

    /// <summary>The streams that arrive already incomplete and for this reason do not count in the verdict on the PC.</summary>
    private static void DescribeExcluded(int excluded, int measuredCount, List<string> findings)
    {
        if (excluded > 0 && excluded < measuredCount)
            findings.Add(TextLookup.FormatCount(excluded, PerformanceText.ExcludedOne, PerformanceText.ExcludedMany));
        else if (excluded > 0)
            findings.Add(PerformanceText.ExcludedAll);
    }

    /// <summary>Title of the outcome, for the interface and for the text to copy.</summary>
    public static string Title(PerformanceLevel level) => level switch
    {
        PerformanceLevel.Good => PerformanceText.TitleGood,
        PerformanceLevel.Borderline => PerformanceText.TitleBorderline,
        PerformanceLevel.Insufficient => PerformanceText.TitleInsufficient,
        _ => PerformanceText.TitleFailed
    };

    /// <summary>The result as plain text, to paste into a report.</summary>
    public static string ToText(PerformanceReport report, IReadOnlyDictionary<int, string> names)
    {
        var text = new StringBuilder();
        var culture = CultureInfo.CurrentCulture;
        text.AppendLine(TextLookup.Format(PerformanceText.ReportTitle, report.DurationSeconds, Title(report.Level)));
        foreach (var finding in report.Findings) text.AppendLine(culture, $"- {finding}");
        text.AppendLine();
        foreach (var s in report.Streams)
        {
            string name = names.TryGetValue(s.Channel, out var n) ? n : $"CH{s.Channel}";
            if (s.Level == PerformanceLevel.NoData)
                text.AppendLine(TextLookup.Format(PerformanceText.ReportStreamNotMeasured, name));
            else
                text.AppendLine(TextLookup.Format(PerformanceText.ReportStream, name, s.ShownPerSecond, s.LostPercent, s.LocalStutterSeconds,
                    s.SourceLimited ? PerformanceText.ReportFromSource : string.Empty));
        }
        text.AppendLine();
        text.AppendLine(TextLookup.Format(PerformanceText.ReportProcessor, report.SystemCpuAverage, report.SystemCpuPeak, report.AppCpuAverage));
        text.AppendLine(TextLookup.Format(PerformanceText.ReportMemory, report.AppMemoryMb, report.FreeMemoryPercentMin));
        if (report.Suggestions.Count > 0)
        {
            text.AppendLine();
            text.AppendLine(PerformanceText.ReportSuggestions);
            foreach (var suggestion in report.Suggestions) text.AppendLine(culture, $"- {suggestion}");
        }
        return text.ToString();
    }
}
