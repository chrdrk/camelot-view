using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CamelotView.Services;

namespace CamelotView.Controls;

/// <summary>
/// What happens to a tile that leaves the layout. Usually it is <b>retired</b>:
/// hidden right away, stopped, and only once the stream is stopped detached from the player and
/// removed from the window (detached earlier, a stream still active would be left without a window
/// and LibVLC would open one of its own on the desktop). Entering the single view instead it is
/// <b>parked</b>: it stays hidden with the stream open for a while, so going back to the previous
/// layout the video is already there. When the time is up it is retired like the others.
/// </summary>
public sealed class TileLifetime(Grid grid)
{
    /// <summary>For how long a parked tile keeps its stream open.</summary>
    public static readonly TimeSpan ParkTime = TimeSpan.FromSeconds(60);

    private readonly Dictionary<int, Task> _retiring = new();
    private readonly Dictionary<int, (CameraPanel Panel, DispatcherTimer Timer)> _parked = new();

    /// <summary>The parked tiles, hidden and with the stream open.</summary>
    public IReadOnlyCollection<CameraPanel> Parked => _parked.Values.Select(p => p.Panel).ToList();

    /// <summary>
    /// The task with which the last retired tile of that channel is releasing the player, or
    /// null. A channel has only one player: a new tile takes it afterwards.
    /// </summary>
    public Task? PreviousOwner(int channel) => _retiring.GetValueOrDefault(channel);

    /// <summary>Retires the tile: hidden right away, removed from the window once the stream is stopped.</summary>
    public void Retire(CameraPanel panel)
    {
        Hide(panel);
        // Queued behind any tile of the same channel retired earlier and not yet detached
        _retiring[panel.Channel] = Task.WhenAll(_retiring.GetValueOrDefault(panel.Channel, Task.CompletedTask), DetachWhenStoppedAsync(panel));
    }

    /// <summary>
    /// Parks the tile: hidden, stream open. If nobody takes it back within
    /// <see cref="ParkTime"/>, <paramref name="expired"/> is called, which retires it.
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
            Log.Debug("TileLifetime", $"CH{panel.Channel}: time is up, the parked stream is closed");
            expired(panel);
        };
        _parked[panel.Channel] = (panel, timer);
        timer.Start();
    }

    /// <summary>Takes back the tile parked for that channel and makes it visible, or null.</summary>
    public CameraPanel? Unpark(int channel)
    {
        if (!_parked.Remove(channel, out var entry)) return null;
        entry.Timer.Stop();
        entry.Panel.Visibility = Visibility.Visible;
        entry.Panel.SetOverlayVisible(true);
        return entry.Panel;
    }

    /// <summary>
    /// Hides the tile and its bar. The bar lives in a separate window, laid over the
    /// video, which does not follow the visibility of the tile: it would stay on screen where it was.
    /// </summary>
    private static void Hide(CameraPanel panel)
    {
        panel.Visibility = Visibility.Collapsed;
        panel.SetOverlayVisible(false);
    }

    /// <summary>Removes all the parked tiles and hands them to <paramref name="release"/>.</summary>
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
            Log.Warning("TileLifetime", $"CH{panel.Channel}: stopping the stream failed", ex);
        }

        // Unhook the player from the VideoView before removing it from the window: it cleanly closes
        // the overlay window of LibVLCSharp.WPF
        panel.Detach();
        grid.Children.Remove(panel);
    }
}
