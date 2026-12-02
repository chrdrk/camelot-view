using System.Runtime.InteropServices;

namespace CamelotView.Services;

/// <summary>
/// Load of the PC as a whole (processor and memory), read from Windows. The performance
/// test uses it to understand whether the resources are lacking or the problem is elsewhere.
/// </summary>
public sealed class SystemLoad
{
    private ulong _idle, _total;
    private bool _hasPrevious;

    /// <summary>
    /// Percentage of processor used by the whole PC since the last call (0 at the first).
    /// </summary>
    public double CpuPercentSinceLastCall()
    {
        if (!GetSystemTimes(out var idleTime, out var kernelTime, out var userTime)) return 0;

        // The "kernel" time already includes the idle one
        ulong idle = idleTime.Value, total = kernelTime.Value + userTime.Value;
        double percent = 0;
        if (_hasPrevious && total > _total)
            percent = 100.0 * (1.0 - (double)(idle - _idle) / (total - _total));
        _idle = idle;
        _total = total;
        _hasPrevious = true;
        return Math.Clamp(percent, 0, 100);
    }

    /// <summary>Percentage of physical memory still free (100 if Windows does not answer).</summary>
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
