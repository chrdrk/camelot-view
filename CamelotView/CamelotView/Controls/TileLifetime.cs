using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CamelotView.Services;

namespace CamelotView.Controls;

/// <summary>
/// Cosa succede a un riquadro che esce dalla disposizione. Di solito viene <b>congedato</b>:
/// nascosto subito, fermato, e solo a flusso fermo staccato dal player e tolto dalla finestra
/// (staccato prima, un flusso ancora attivo resterebbe senza finestra e LibVLC ne aprirebbe una
/// sua sul desktop). Entrando nella vista singola invece viene <b>messo da parte</b>: resta
/// nascosto con il flusso aperto per un po', così tornando alla disposizione di prima il video
/// c'è già. Scaduto il tempo viene congedato come gli altri.
/// </summary>
public sealed class TileLifetime(Grid grid)
{
    /// <summary>Per quanto un riquadro messo da parte tiene aperto il suo flusso.</summary>
    public static readonly TimeSpan ParkTime = TimeSpan.FromSeconds(60);

    private readonly Dictionary<int, Task> _retiring = new();
    private readonly Dictionary<int, (CameraPanel Panel, DispatcherTimer Timer)> _parked = new();

    /// <summary>I riquadri messi da parte, nascosti e con il flusso aperto.</summary>
    public IReadOnlyCollection<CameraPanel> Parked => _parked.Values.Select(p => p.Panel).ToList();

    /// <summary>
    /// Il compito con cui l'ultimo riquadro congedato di quel canale sta lasciando il player, o
    /// null. Il player di un canale è uno solo: un riquadro nuovo lo prende dopo.
    /// </summary>
    public Task? PreviousOwner(int channel) => _retiring.GetValueOrDefault(channel);

    /// <summary>Congeda il riquadro: nascosto subito, tolto dalla finestra a flusso fermo.</summary>
    public void Retire(CameraPanel panel)
    {
        Hide(panel);
        // In coda a un eventuale riquadro dello stesso canale congedato prima e non ancora staccato
        _retiring[panel.Channel] = Task.WhenAll(_retiring.GetValueOrDefault(panel.Channel, Task.CompletedTask), DetachWhenStoppedAsync(panel));
    }

    /// <summary>
    /// Mette da parte il riquadro: nascosto, flusso aperto. Se nessuno lo riprende entro
    /// <see cref="ParkTime"/> viene chiamato <paramref name="expired"/>, che lo congeda.
    /// </summary>
    public void Park(CameraPanel panel, Action<CameraPanel> expired)
    {
        if (_parked.Remove(panel.Channel, out var previous))
        {
            previous.Timer.Stop();
            expired(previous.Panel);
        }

        Hide(panel);
        var timer = new DispatcherTimer { Interval = ParkTime };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!_parked.TryGetValue(panel.Channel, out var entry) || !ReferenceEquals(entry.Panel, panel)) return;
            _parked.Remove(panel.Channel);
            Log.Debug("TileLifetime", $"CH{panel.Channel}: tempo scaduto, il flusso tenuto da parte si chiude");
            expired(panel);
        };
        _parked[panel.Channel] = (panel, timer);
        timer.Start();
    }

    /// <summary>Riprende il riquadro messo da parte per quel canale e lo rende visibile, o null.</summary>
    public CameraPanel? Unpark(int channel)
    {
        if (!_parked.Remove(channel, out var entry)) return null;
        entry.Timer.Stop();
        entry.Panel.Visibility = Visibility.Visible;
        entry.Panel.SetOverlayVisible(true);
        return entry.Panel;
    }

    /// <summary>
    /// Nasconde il riquadro e la sua barra. La barra sta in una finestra a parte, sovrapposta al
    /// video, che non segue la visibilità del riquadro: resterebbe a video dov'era.
    /// </summary>
    private static void Hide(CameraPanel panel)
    {
        panel.Visibility = Visibility.Collapsed;
        panel.SetOverlayVisible(false);
    }

    /// <summary>Toglie tutti i riquadri messi da parte e li passa a <paramref name="release"/>.</summary>
    public void ReleaseParked(Action<CameraPanel> release)
    {
        foreach (var (panel, timer) in _parked.Values.ToList())
        {
            timer.Stop();
            release(panel);
        }
        _parked.Clear();
    }

    private async Task DetachWhenStoppedAsync(CameraPanel panel)
    {
        try
        {
            await panel.StopAsync();
        }
        catch (Exception ex) when (ExpectedFailures.IsVlc(ex))
        {
            Log.Warning("TileLifetime", $"CH{panel.Channel}: arresto del flusso non riuscito", ex);
        }

        // Sgancia il player dal VideoView prima di toglierlo dalla finestra: chiude pulitamente
        // la finestra sovrapposta di LibVLCSharp.WPF
        panel.Detach();
        grid.Children.Remove(panel);
    }
}
