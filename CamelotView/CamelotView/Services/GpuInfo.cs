using System.Runtime.InteropServices;
using CamelotView.Localization;

namespace CamelotView.Services;

/// <summary>
/// Which graphics card the program works on, on PCs that have two (integrated and dedicated).
///
/// The program does not choose it: Windows decides it at start-up, per user and per path
/// of the executable (Windows Settings → Display → Graphics, or the card
/// manufacturer's program). Here it is only read, to write it to the log and into the
/// performance test: a measurement taken on the wrong card cannot be compared with the others
/// (measured: same app, 0.5 GB of RAM on the dedicated card and 1.6 GB on the integrated one).
///
/// Why there is no setting in the program: Windows offers "power saving" and "high
/// performance", but on a desktop PC with the screen connected to the dedicated card both
/// options point to the dedicated card; the integrated one needs the "specific GPU" form,
/// whose format is not documented. And once a specific card is chosen, the program
/// sees only that one: from inside it can no longer know that the PC has another.
/// </summary>
public static class GpuInfo
{
    private const int FactoryEnumAdapters1Slot = 12;
    private const int AdapterGetDesc1Slot = 10;
    private const uint SoftwareAdapterFlag = 2;

    private static readonly Guid Factory1Iid = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private static readonly Lazy<List<string>> Adapters = new(Detect);

    /// <summary>
    /// The graphics cards Windows shows to this program, in the order it offers them:
    /// the first is the one on which LibVLC decodes and draws the video. Empty if they cannot
    /// be read.
    /// </summary>
    public static IReadOnlyList<string> VisibleAdapters => Adapters.Value;

    /// <summary>A sentence for the performance test, in the interface language.</summary>
    public static string Describe()
    {
        var adapters = VisibleAdapters;
        return adapters.Count switch
        {
            0 => LiveText.GpuNotDetected,
            1 => TextLookup.Format(LiveText.GpuInUse, adapters[0]),
            _ => TextLookup.Format(LiveText.GpuInUseWithOthers, adapters[0], string.Join(", ", adapters.Skip(1)))
        };
    }

    /// <summary>The same information for the log, which does not depend on the interface language.</summary>
    public static string DescribeForLog()
    {
        var adapters = VisibleAdapters;
        return adapters.Count switch
        {
            0 => "Graphics card not detected",
            1 => $"Graphics card used for video: {adapters[0]}",
            _ => $"Graphics card used for video: {adapters[0]} (the PC also has: {string.Join(", ", adapters.Skip(1))})"
        };
    }

    private static List<string> Detect()
    {
        try
        {
            if (CreateDXGIFactory1(Factory1Iid, out var factory) < 0 || factory == IntPtr.Zero) return [];
            try
            {
                return Enumerate(factory);
            }
            finally
            {
                Marshal.Release(factory);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Error("Gpu", "List of graphics cards not available", ex);
            return [];
        }
    }

    /// <summary>
    /// The DXGI COM interfaces are called by position in the method table: only two
    /// methods are needed, declaring them in full would take dozens of lines.
    /// </summary>
    private static unsafe List<string> Enumerate(IntPtr factory)
    {
        var names = new List<string>();
        var factoryMethods = *(void***)factory;
        var enumAdapters1 = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)factoryMethods[FactoryEnumAdapters1Slot];

        for (uint index = 0; index < 16; index++)
        {
            IntPtr adapter;
            if (enumAdapters1(factory, index, &adapter) < 0 || adapter == IntPtr.Zero) break;
            try
            {
                var adapterMethods = *(void***)adapter;
                var getDesc1 = (delegate* unmanaged[Stdcall]<IntPtr, AdapterDesc1*, int>)adapterMethods[AdapterGetDesc1Slot];
                AdapterDesc1 desc;
                if (getDesc1(adapter, &desc) < 0) continue;

                // Cards simulated by Windows (Microsoft Basic Render Driver) do not count
                if ((desc.Flags & SoftwareAdapterFlag) != 0) continue;

                var name = new string(desc.Description).Trim();
                if (!names.Contains(name)) names.Add(name);
            }
            finally
            {
                Marshal.Release(adapter);
            }
        }
        return names;
    }

    /// <summary>DXGI_ADAPTER_DESC1.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct AdapterDesc1
    {
        public fixed char Description[128];
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }

    [DllImport("dxgi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CreateDXGIFactory1(in Guid riid, out IntPtr factory);
}
