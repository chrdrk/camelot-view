using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

namespace CamelotView.UiTests.Fakes;

/// <summary>
/// The complete fake recorder, inside the test process: video and motion over RTSP, web
/// interface over HTTP, both on 127.0.0.1 only and on ports chosen by the system. It keeps a
/// log in memory, which the tests attach to the outcome when something goes wrong.
/// </summary>
public sealed class FakeRecorder : IDisposable
{
    private readonly ConcurrentQueue<string> _log = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public FakeRecorder(FakeRecorderModel? model = null)
    {
        Model = model ?? FakeRecorderModel.FourCameras();
        Rtsp = new FakeRtspServer(Model.UserName, Model.Password, MaxChannel(), Log);
        Web = new FakeWebInterface(Model, () => Rtsp.Port, Log);
        Log($"fake recorder: RTSP 127.0.0.1:{Rtsp.Port}, web 127.0.0.1:{Web.Port}, {Model.Channels.Count} channels");
    }

    public FakeRecorderModel Model { get; }

    public FakeRtspServer Rtsp { get; }

    public FakeWebInterface Web { get; }

    public string UserName => Model.UserName;

    public string Password => Model.Password;

    /// <summary>To be called after changing the model's channel list.</summary>
    public void ChannelsChanged() => Rtsp.Channels = MaxChannel();

    private int MaxChannel() => Model.Channels.Count == 0 ? 0 : Model.Channels.Max(c => c.Number);

    private void Log(string line) =>
        _log.Enqueue(string.Create(CultureInfo.InvariantCulture, $"{_clock.Elapsed.TotalSeconds,7:F2} {line}"));

    /// <summary>The fake recorder's log since start-up.</summary>
    public string Transcript() => string.Join(Environment.NewLine, _log);

    /// <summary>Waits until the program has closed all RTSP connections (after it has exited).</summary>
    public bool WaitForAllClosed(TimeSpan timeout) =>
        Wait.Until(() => Rtsp.OpenConnections == 0 && Rtsp.OpenSessions == 0, timeout);

    public void Dispose()
    {
        Web.Dispose();
        Rtsp.Dispose();
    }
}
