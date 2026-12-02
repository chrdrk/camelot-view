using System.Runtime.InteropServices;
using CamelotView.Localization;

namespace CamelotView.Services;

/// <summary>
/// Su quale scheda video lavora il programma, nei PC che ne hanno due (integrata e dedicata).
///
/// Il programma non la sceglie: la decide Windows all'avvio, per utente e per percorso
/// dell'eseguibile (Impostazioni di Windows → Schermo → Grafica, o il programma del
/// produttore della scheda). Qui la si legge soltanto, per scriverla nel registro e nella
/// prova prestazioni: una misura fatta sulla scheda sbagliata non si confronta con le altre
/// (misurato: stessa app, 0,5 GB di RAM sulla dedicata e 1,6 GB sull'integrata).
///
/// Perché non c'è un'impostazione nel programma: Windows offre «basso consumo» e «alte
/// prestazioni», ma su un PC fisso con lo schermo collegato alla scheda dedicata le due
/// voci indicano entrambe la dedicata; per l'integrata serve la forma «scheda specifica»,
/// il cui formato non è documentato. E una volta scelta una scheda specifica, il programma
/// vede solo quella: da dentro non può più sapere che il PC ne ha un'altra.
/// </summary>
public static class GpuInfo
{
    private const int FactoryEnumAdapters1Slot = 12;
    private const int AdapterGetDesc1Slot = 10;
    private const uint SoftwareAdapterFlag = 2;

    private static readonly Guid Factory1Iid = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private static readonly Lazy<List<string>> Adapters = new(Detect);

    /// <summary>
    /// Le schede video che Windows mostra a questo programma, nell'ordine in cui le propone:
    /// la prima è quella su cui LibVLC decodifica e disegna il video. Vuota se non si riesce
    /// a leggerle.
    /// </summary>
    public static IReadOnlyList<string> VisibleAdapters => Adapters.Value;

    /// <summary>Una frase per la prova prestazioni, nella lingua dell'interfaccia.</summary>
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

    /// <summary>La stessa informazione per il registro, che non dipende dalla lingua dell'interfaccia.</summary>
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
            Log.Error("Gpu", "Elenco delle schede video non disponibile", ex);
            return [];
        }
    }

    /// <summary>
    /// Le interfacce COM di DXGI si chiamano per posizione nella tabella dei metodi: servono
    /// due metodi soli, dichiararle intere sarebbero decine di righe.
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

                // Non contano le schede simulate da Windows (Microsoft Basic Render Driver)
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
