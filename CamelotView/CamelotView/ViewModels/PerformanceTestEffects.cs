using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.ViewModels;

/// <summary>The program as seen by the system at an instant: processor time used since start-up and memory.</summary>
public readonly record struct ProcessUsage(TimeSpan ProcessorTime, double WorkingSetMb);

/// <summary>
/// What the performance test reads or does outside its own computation: PC load, graphics card,
/// clipboard, the streams on screen and the check sessions. The window passes the real functions, the
/// tests fake ones: so a test opens no sessions and does not touch the clipboard.
/// </summary>
/// <param name="ReadProcess">Processor time and memory of this program, read now.</param>
/// <param name="SystemCpuPercentSinceLastCall">PC processor busy (%) since the previous call.</param>
/// <param name="FreeMemoryPercent">Free memory of the PC (%).</param>
/// <param name="ProcessorCount">Logical processors: the program's time is divided by these.</param>
/// <param name="DescribeGpu">The graphics card in use, in one sentence.</param>
/// <param name="CopyToClipboard">Puts the text on the clipboard; false if another program holds it.</param>
/// <param name="ActiveUrl">The address the tile of the channel is playing, or null.</param>
/// <param name="ActiveQuality">The stream (main or sub) the tile of the channel is playing, or null.</param>
/// <param name="ProbeStream">
/// The check of an incoming stream: one more RTSP session for the given seconds, always closed;
/// on cancellation it closes at once. Blocking: the model runs it on a pool thread.
/// </param>
/// <param name="Clock">The clock of the measurement.</param>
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
