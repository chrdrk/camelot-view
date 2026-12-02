using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Windows;

/// <summary>
/// Prova prestazioni. Fasi, tempi, controllo dei flussi in arrivo ed esito stanno in
/// <see cref="PerformanceTestViewModel"/>; le valutazioni nei servizi. Qui restano il ritmo (un
/// temporizzatore sul thread dell'interfaccia, acceso finché il modello campiona), la lettura dei
/// contatori di LibVLC dei flussi a video, le dipendenze vere del modello (processo, carico del
/// PC, scheda video, appunti, sessioni di controllo) e la chiusura, che annulla il controllo dei
/// flussi e quindi chiude le sue sessioni.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "Una finestra WPF non si smaltisce con Dispose: modello e processo vengono rilasciati alla chiusura (evento Closed).")]
public partial class PerformanceTestWindow : Window
{
    private readonly IReadOnlyList<(int Channel, string Name)> _cameras;
    private readonly Func<int, StreamCounters?> _readCounters;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Process _process = Process.GetCurrentProcess();
    private readonly SystemLoad _systemLoad = new();
    private readonly PerformanceTestViewModel _model;

    /// <summary>La prova sulle telecamere a video (canale e nome): parte subito.</summary>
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
    /// La finestra su un modello costruito da fuori, con la lettura dei contatori data da fuori:
    /// serve alle prove dei collegamenti dello XAML, che non hanno LibVLC. Avviare il modello
    /// tocca a chi lo passa; la chiusura della finestra lo rilascia come nell'altro caso.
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

    /// <summary>Il temporizzatore gira solo nell'attesa iniziale e nel primo tempo (anche dopo «Ripeti»).</summary>
    private void Model_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PerformanceTestViewModel.IsSampling)) return;
        if (_model.IsSampling) _timer.Start();
        else _timer.Stop();
    }

    /// <summary>
    /// Un secondo: i contatori dei flussi a video al modello. L'ultimo tic del primo tempo aspetta
    /// il controllo dei flussi in arrivo; un suo errore inatteso arriva al gestore generale.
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

    // ---- Dipendenze vere del modello ----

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
            // Appunti occupati da un altro programma: si può riprovare
            return false;
        }
    }
}
