using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// Remembers where the main window was (screen, position, size) and puts it back
/// there at startup. Uses the Windows functions instead of WPF's Left/Top: they work in
/// real pixels and cope with screens with a different scale.
/// </summary>
public static class WindowPlacement
{
    private const int SwShowNormal = 1;
    private const int SwShowMaximized = 3;
    private const int WpfRestoreToMaximized = 2;
    private const uint MonitorDefaultToNull = 0;
    private const uint MonitorDefaultToNearest = 2;

    /// <summary>
    /// Takes a snapshot of the window position. <paramref name="maximizedOverride"/> serves in
    /// full screen, where the state to remember is the one the window had before.
    /// Returns null if Windows does not answer.
    /// </summary>
    public static WindowPlacementConfig? Capture(Window window, bool? maximizedOverride = null)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return null;

        var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(handle, ref placement)) return null;

        var rect = placement.rcNormalPosition;
        int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
        if (width <= 0 || height <= 0) return null;

        // The "normal" position may have stayed on a screen different from the one on which
        // the window really is (maximized): what counts is the screen the user sees
        var windowMonitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
        if (windowMonitor != IntPtr.Zero && MonitorFromRect(ref rect, MonitorDefaultToNearest) != windowMonitor)
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(windowMonitor, ref info))
            {
                var work = info.rcWork;
                var fitted = FitInto(rect.Left, rect.Top, width, height, work.Left, work.Top, work.Right, work.Bottom);
                rect = new RECT { Left = fitted.Left, Top = fitted.Top, Right = fitted.Left + fitted.Width, Bottom = fitted.Top + fitted.Height };
                width = fitted.Width;
                height = fitted.Height;
            }
        }

        bool maximized = maximizedOverride
            ?? (placement.showCmd == SwShowMaximized || (placement.flags & WpfRestoreToMaximized) != 0);

        return new WindowPlacementConfig { Left = rect.Left, Top = rect.Top, Width = width, Height = height, Maximized = maximized };
    }

    /// <summary>
    /// Puts the window back in the saved position and shows it, normal or maximized. It must
    /// be called as soon as the window exists and before WPF shows it. Returns false, without
    /// touching anything, if that position no longer falls on any connected screen.
    /// </summary>
    public static bool Apply(Window window, WindowPlacementConfig saved)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero || saved.Width <= 0 || saved.Height <= 0) return false;

        var rect = new RECT { Left = saved.Left, Top = saved.Top, Right = saved.Left + saved.Width, Bottom = saved.Top + saved.Height };
        if (MonitorFromRect(ref rect, MonitorDefaultToNull) == IntPtr.Zero) return false;

        var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(handle, ref placement)) return false;

        // In three steps, because WPF creates the window already maximized on the primary screen:
        // 1. it is moved, not maximized, onto the saved rectangle (changing only the "restore"
        //    position of a maximized window, it would stay on the primary screen);
        // 2. it is repeated: if the destination screen has a different scale, at the first pass WPF
        //    resizes the window for the new scale and the saved size is lost;
        // 3. if it was maximized it is maximized now, when it is already on the right screen.
        placement.flags = 0;
        placement.showCmd = SwShowNormal;
        placement.rcNormalPosition = rect;
        if (!SetWindowPlacement(handle, ref placement)) return false;
        SetWindowPlacement(handle, ref placement);

        if (saved.Maximized)
        {
            placement.showCmd = SwShowMaximized;
            SetWindowPlacement(handle, ref placement);
        }
        return true;
    }

    /// <summary>
    /// Brings a rectangle inside an area: shrinks it if it is larger and centers it.
    /// </summary>
    public static (int Left, int Top, int Width, int Height) FitInto(
        int left, int top, int width, int height, int areaLeft, int areaTop, int areaRight, int areaBottom)
    {
        int areaWidth = Math.Max(1, areaRight - areaLeft), areaHeight = Math.Max(1, areaBottom - areaTop);
        int w = Math.Min(width, areaWidth), h = Math.Min(height, areaHeight);
        bool inside = left >= areaLeft && top >= areaTop && left + w <= areaRight && top + h <= areaBottom;
        if (inside) return (left, top, w, h);
        return (areaLeft + (areaWidth - w) / 2, areaTop + (areaHeight - h) / 2, w, h);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT placement);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT placement);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr MonitorFromRect(ref RECT rect, uint flags);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);
}
