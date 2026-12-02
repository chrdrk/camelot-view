using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Windows;

/// <summary>
/// Performance test. Phases, times, check of the incoming streams and outcome live in
/// <see cref="PerformanceTestViewModel"/>; the evaluations in the services. What remains here: the pace (a
/// timer on the UI thread, running while the model samples), the reading of the
/// LibVLC counters of the streams on screen, the real dependencies of the model (process, load of the
/// PC, graphics card, clipboard, check sessions) and the close, which cancels the stream
/// check and so closes its sessions.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "A WPF window is not disposed with Dispose: model and process are released at the close (Closed event).")]
public partial class PerformanceTestWindow : Window
{
    private readonly IReadOnlyList<(int Channel, string Name)> _cameras;
    private readonly Func<int, StreamCounters?> _readCounters;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Process _process = Process.GetCurrentProcess();
    private readonly SystemLoad _systemLoad = new();
    private readonly PerformanceTestViewModel _model;

    /// <summary>The test on the cameras on screen (channel and name): it starts right away.</summary>
    public PerformanceTestWindow(CameraService cameraService, IReadOnlyList<(int Channel, string Name)> cameras)
    {
        InitializeComponent();
        _cameras = cameras;
        _readCounters = cameraService.GetStreamCounters;
        _model = new PerformanceTestViewModel(cameras, new PerformanceTestEffects(
            ReadProcess,
            _systemLoad.CpuPercentSinceLastCall,
            SystemLoad.FreeMemoryPercent,
            Environment.ProcessorCount,
            GpuInfo.Describe,
            CopyToClipboard,
            cameraService.GetActiveUrl,
            cameraService.GetActiveQuality,
            StreamContinuityProbe.Run,
            TimeProvider.System));
        Attach();
        _model.Start();
    }

    /// <summary>
    /// The window on a model built outside, with the reading of the counters given from outside:
    /// it serves the tests of the XAML bindings, which have no LibVLC. Starting the model
    /// is up to whoever passes it; closing the window releases it as in the other case.
    /// </summary>
    internal PerformanceTestWindow(PerformanceTestViewModel model, IReadOnlyList<(int Channel, string Name)> cameras,
        Func<int, StreamCounters?> readCounters)
    {
        InitializeComponent();
        _cameras = cameras;
        _readCounters = readCounters;
        _model = model;
        Attach();
    }

    private void Attach()
    {
        DataContext = _model;
        _timer.Tick += Timer_Tick;
        _model.PropertyChanged += Model_PropertyChanged;
        if (_model.IsSampling) _timer.Start();
        Closed += (s, e) =>
        {
            _timer.Stop();
            _model.PropertyChanged -= Model_PropertyChanged;
            _model.Dispose();
            _process.Dispose();
        };
    }

    /// <summary>The timer runs only in the initial wait and in the first part (also after "Run again").</summary>
    private void Model_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PerformanceTestViewModel.IsSampling)) return;
        if (_model.IsSampling) _timer.Start();
        else _timer.Stop();
    }

    /// <summary>
    /// One second: the counters of the streams on screen to the model. The last tick of the first part waits for
    /// the check of the incoming streams; an unexpected error of it reaches the general handler.
    /// </summary>
    private async void Timer_Tick(object? sender, EventArgs e)
    {
        if (!_model.IsSampling) return;
        await _model.TickAsync(ReadCounters());
    }

    private Dictionary<int, StreamCounters> ReadCounters()
    {
        var counters = new Dictionary<int, StreamCounters>();
        foreach (var (channel, _) in _cameras)
        {
            if (_readCounters(channel) is { } c)
                counters[channel] = c;
        }
        return counters;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // ---- Real dependencies of the model ----

    private ProcessUsage ReadProcess()
    {
        _process.Refresh();
        return new ProcessUsage(_process.TotalProcessorTime, _process.WorkingSet64 / (1024.0 * 1024.0));
    }

    private static bool CopyToClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException)
        {
            // Clipboard held by another program: it can be retried
            return false;
        }
    }
}
