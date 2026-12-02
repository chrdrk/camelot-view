using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.ViewModels;

/// <summary>
/// Where the network search reports what it finds. The model creates it on the UI thread
/// with <see cref="Progress{T}"/>: the updates come from the pool threads and are delivered
/// there, so the model stays on a single thread.
/// </summary>
/// <param name="DeviceFound">The address of a device with the RTSP port open.</param>
/// <param name="Percent">Progress of the search, from 0 to 100.</param>
/// <param name="Status">The status sentence ("Scanning …", "Scan completed").</param>
public sealed record DiscoveryProgress(IProgress<string> DeviceFound, IProgress<int> Percent, IProgress<string> Status);

/// <summary>
/// What the first-run wizard does outside the program: network to the recorder and
/// device search. The window code passes the real functions, the tests fake ones.
/// </summary>
/// <param name="OpenRecorder">The session with the recorder of the given configuration, initialized and not logged in.</param>
/// <param name="CheckVideo">The video check (RTSP DESCRIBE, no session) of a channel: the sentence for the user.</param>
/// <param name="ScanNetwork">Searches the devices in the local network and reports what it finds; it stops on cancellation.</param>
public sealed record FirstRunEffects(
    Func<AppConfig, NvrApiService> OpenRecorder,
    Func<AppConfig, int, CancellationToken, Task<string>> CheckVideo,
    Func<DiscoveryProgress, CancellationToken, Task> ScanNetwork);
