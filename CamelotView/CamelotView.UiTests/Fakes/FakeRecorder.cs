using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

namespace CamelotView.UiTests.Fakes;

/// <summary>
/// Il finto registratore completo, dentro il processo dei test: video e movimento via RTSP,
/// interfaccia web via HTTP, entrambi solo su 127.0.0.1 e su porte scelte dal sistema. Tiene un
/// registro in memoria, che le prove allegano all'esito quando qualcosa non va.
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
        Log($"finto registratore: RTSP 127.0.0.1:{Rtsp.Port}, web 127.0.0.1:{Web.Port}, {Model.Channels.Count} canali");
    }

    public FakeRecorderModel Model { get; }

    public FakeRtspServer Rtsp { get; }

    public FakeWebInterface Web { get; }

    public string UserName => Model.UserName;

    public string Password => Model.Password;

    /// <summary>Da chiamare dopo aver cambiato l'elenco dei canali del modello.</summary>
    public void ChannelsChanged() => Rtsp.Channels = MaxChannel();

    private int MaxChannel() => Model.Channels.Count == 0 ? 0 : Model.Channels.Max(c => c.Number);

    private void Log(string line) =>
        _log.Enqueue(string.Create(CultureInfo.InvariantCulture, $"{_clock.Elapsed.TotalSeconds,7:F2} {line}"));

    /// <summary>Il registro del finto registratore dall'avvio.</summary>
    public string Transcript() => string.Join(Environment.NewLine, _log);

    /// <summary>Aspetta che il programma abbia chiuso tutti i collegamenti RTSP (dopo la sua chiusura).</summary>
    public bool WaitForAllClosed(TimeSpan timeout) =>
        Wait.Until(() => Rtsp.OpenConnections == 0 && Rtsp.OpenSessions == 0, timeout);

    public void Dispose()
    {
        Web.Dispose();
        Rtsp.Dispose();
    }
}
