using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using CamelotView.Services;

namespace CamelotView.Controls;

/// <summary>
/// Keeps over its video the floating window LibVLCSharp uses for what is drawn on top of it
/// (the bar with name, state and buttons).
///
/// The library places that window in logical units, converted with the scale the floating
/// window itself has at that moment. With two monitors at different scales that scale can be
/// the one of the other monitor (a new window is born on the main one; a window is told of
/// the change only when most of it has crossed over): the position comes out multiplied by
/// the ratio of the scales, 1.5 between a monitor at 150% and one at 100%. The window ends
/// up elsewhere on the desktop, or outside every monitor, and stays there: asking again for
/// the same logical position changes nothing.
///
/// Here the two rectangles are compared in physical pixels, where there is nothing to
/// convert, and the window is moved with Win32 when they differ. A correction can itself
/// make Windows tell the window of a new scale and resize it: the events of the window lead
/// back here, until the rectangles agree.
/// </summary>
public sealed class OverlayWindowAligner
{
    private const int MaxCorrectionsInARow = 8;
    private static readonly TimeSpan PauseBeforeTryingAgain = TimeSpan.FromSeconds(5);

    private readonly FrameworkElement _video;
    private readonly FrameworkElement _content;
    private readonly Func<string> _name;
    private readonly OverlayCorrectionBudget _budget = new(MaxCorrectionsInARow, PauseBeforeTryingAgain);
    private Window? _overlay;
    private bool _checkQueued;

    /// <summary>
    /// Starts following a video for as long as its control lives (the control's own events
    /// keep the follower alive: there is nothing to hold or to release).
    /// </summary>
    /// <param name="video">The video control: the floating window must cover exactly its rectangle.</param>
    /// <param name="content">What is drawn over the video: the window that hosts it is the floating one.</param>
    /// <param name="name">The name of the tile, for the log.</param>
    public static void Follow(FrameworkElement video, FrameworkElement content, Func<string> name) =>
        _ = new OverlayWindowAligner(video, content, name);

    private OverlayWindowAligner(FrameworkElement video, FrameworkElement content, Func<string> name)
    {
        _video = video;
        _content = content;
        _name = name;
        // Raised at the end of every layout pass of the thread, this control's or not: it is
        // also how the library learns that the video has moved
        _video.LayoutUpdated += (_, _) => QueueCheck();
        _video.IsVisibleChanged += (_, _) => QueueCheck();
    }

    /// <summary>
    /// One check for any number of events, after whoever else reacts to the same events
    /// (the library moves the window in its own handlers).
    /// </summary>
    private void QueueCheck()
    {
        if (_checkQueued) return;
        _checkQueued = true;
        _video.Dispatcher.BeginInvoke(DispatcherPriority.Background, Check);
    }

    private void OnOverlayChanged(object? sender, EventArgs e) => QueueCheck();

    /// <summary>The floating window of the content now, with its events followed; null while there is none.</summary>
    private Window? FollowOverlay()
    {
        // Where the content is drawn, not whose child it is: it stays a logical child of the
        // video control, so Window.GetWindow would answer with the main window
        var source = PresentationSource.FromVisual(_content);
        var window = source?.RootVisual as Window;
        // Until the library has moved the content to its own window, it is drawn with the video
        if (window != null && ReferenceEquals(source, PresentationSource.FromVisual(_video))) window = null;
        if (ReferenceEquals(window, _overlay)) return _overlay;

        if (_overlay != null)
        {
            _overlay.LocationChanged -= OnOverlayChanged;
            _overlay.SizeChanged -= OnOverlayChanged;
            _overlay.DpiChanged -= OnOverlayChanged;
        }
        _overlay = window;
        if (window != null)
        {
            window.LocationChanged += OnOverlayChanged;
            window.SizeChanged += OnOverlayChanged;
            window.DpiChanged += OnOverlayChanged;
            Log.Debug("Overlay", $"{_name()}: following the window of the bar over the video");
        }
        return window;
    }

    private void Check()
    {
        _checkQueued = false;
        var overlay = FollowOverlay();
        if (overlay == null || !overlay.IsVisible || !_video.IsVisible || PresentationSource.FromVisual(_video) == null)
            return;
        var handle = new WindowInteropHelper(overlay).Handle;
        if (handle == IntPtr.Zero || !GetWindowRect(handle, out var bounds)) return;

        // PointToScreen answers in physical pixels, whatever the scale of the monitor
        var topLeft = _video.PointToScreen(new Point(0, 0));
        var bottomRight = _video.PointToScreen(new Point(_video.ActualWidth, _video.ActualHeight));
        var video = PixelRect.FromCorners(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
        var window = new PixelRect(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
        if (video.IsEmpty) return;
        if (OverlayPlacement.IsAligned(video, window))
        {
            _budget.Reset();
            return;
        }

        switch (_budget.Ask(Environment.TickCount64))
        {
            case OverlayCorrection.Correct:
                Log.Info("Overlay", $"{_name()}: the bar over the video was at {window}, the video is at {video}: moved back");
                SetWindowPos(handle, IntPtr.Zero, video.Left, video.Top, video.Width, video.Height,
                    SwpNoZOrder | SwpNoActivate | SwpNoOwnerZOrder);
                break;
            case OverlayCorrection.GiveUp:
                Log.Warning("Overlay", $"{_name()}: the bar over the video keeps moving away (now at {window}, video at {video}): left where it is");
                break;
        }
    }

    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZOrder = 0x0200;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect bounds);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
