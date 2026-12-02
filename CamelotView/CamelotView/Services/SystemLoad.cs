using System.Runtime.InteropServices;

namespace CamelotView.Services;

/// <summary>
/// Carico del PC nel suo insieme (processore e memoria), letto da Windows. Serve alla prova
/// prestazioni per capire se a mancare sono le risorse o se il problema è altrove.
/// </summary>
public sealed class SystemLoad
{
    private ulong _idle, _total;
    private bool _hasPrevious;

    /// <summary>
    /// Percentuale di processore usata da tutto il PC dall'ultima chiamata (0 alla prima).
    /// </summary>
    public double CpuPercentSinceLastCall()
    {
        if (!GetSystemTimes(out var idleTime, out var kernelTime, out var userTime)) return 0;

        // Il tempo «kernel» comprende già quello inattivo
        ulong idle = idleTime.Value, total = kernelTime.Value + userTime.Value;
        double percent = 0;
        if (_hasPrevious && total > _total)
            percent = 100.0 * (1.0 - (double)(idle - _idle) / (total - _total));
        _idle = idle;
        _total = total;
        _hasPrevious = true;
        return Math.Clamp(percent, 0, 100);
    }

    /// <summary>Percentuale di memoria fisica ancora libera (100 se Windows non risponde).</summary>
    public static double FreeMemoryPercent()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref status) || status.ullTotalPhys == 0) return 100;
        return 100.0 * status.ullAvailPhys / status.ullTotalPhys;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint Low;
        public uint High;
        public readonly ulong Value => ((ulong)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);
}
