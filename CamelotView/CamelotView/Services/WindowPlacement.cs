using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// Ricorda dove stava la finestra principale (schermo, posizione, dimensioni) e ce la
/// rimette all'avvio. Usa le funzioni di Windows invece di Left/Top di WPF: lavorano in
/// pixel reali e reggono schermi con scala diversa.
/// </summary>
public static class WindowPlacement
{
    private const int SwShowNormal = 1;
    private const int SwShowMaximized = 3;
    private const int WpfRestoreToMaximized = 2;
    private const uint MonitorDefaultToNull = 0;
    private const uint MonitorDefaultToNearest = 2;

    /// <summary>
    /// Fotografa la posizione della finestra. <paramref name="maximizedOverride"/> serve nel
    /// tutto schermo, dove lo stato da ricordare è quello che la finestra aveva prima.
    /// Ritorna null se Windows non risponde.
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

        // La posizione «normale» può essere rimasta su uno schermo diverso da quello su cui
        // la finestra è davvero (ingrandita): conta lo schermo che l'utente vede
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
    /// Rimette la finestra nella posizione salvata e la mostra, normale o ingrandita. Va
    /// chiamata appena la finestra esiste e prima che WPF la mostri. Ritorna false, senza
    /// toccare nulla, se quella posizione non cade più su nessuno schermo collegato.
    /// </summary>
    public static bool Apply(Window window, WindowPlacementConfig saved)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero || saved.Width <= 0 || saved.Height <= 0) return false;

        var rect = new RECT { Left = saved.Left, Top = saved.Top, Right = saved.Left + saved.Width, Bottom = saved.Top + saved.Height };
        if (MonitorFromRect(ref rect, MonitorDefaultToNull) == IntPtr.Zero) return false;

        var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(handle, ref placement)) return false;

        // In tre passi, perché WPF crea la finestra già ingrandita sullo schermo principale:
        // 1. la si porta, non ingrandita, sul rettangolo salvato (cambiando solo la posizione
        //    «di riposo» di una finestra ingrandita, resterebbe sullo schermo principale);
        // 2. si ripete: se lo schermo di arrivo ha una scala diversa, al primo passaggio WPF
        //    ridimensiona la finestra per la nuova scala e le dimensioni salvate si perdono;
        // 3. se era ingrandita la si ingrandisce ora, che è già sullo schermo giusto.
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
    /// Porta un rettangolo dentro un'area: lo rimpicciolisce se è più grande e lo centra.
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
