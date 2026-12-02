using System.Text.Json;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// Lettura difensiva delle risposte JSON del registratore, che hanno la forma
/// <c>{Result: 0|-1, ErrorString?, Data?}</c>: il firmware omette i campi che non supporta e a
/// volte cambia tipo a un valore, quindi ogni lettura ha un ripiego invece di un errore.
/// </summary>
internal static class NvrJson
{
    public static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    public static int Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;

    public static bool Flag(JsonElement e, string name) => Num(e, name) != 0;

    /// <summary>Vero se il campo c'è ed è un numero.</summary>
    public static bool Has(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number;

    /// <summary>La parte <c>Data</c> di una risposta riuscita: serve <c>Result</c> = 0 e un oggetto <c>Data</c>.</summary>
    public static bool TryGetData(JsonDocument? doc, out JsonElement data)
    {
        data = default;
        if (doc == null) return false;
        var root = doc.RootElement;
        if (!root.TryGetProperty("Result", out var result) || result.ValueKind != JsonValueKind.Number || result.GetInt32() != 0)
            return false;
        return root.TryGetProperty("Data", out data) && data.ValueKind == JsonValueKind.Object;
    }

    /// <summary>
    /// Come <see cref="TryGetData"/>, ma accetta anche le risposte senza il campo <c>Result</c>:
    /// <c>frmVideoPlanPara</c> restituisce solo <c>Data</c>.
    /// </summary>
    public static bool TryGetDataLoose(JsonDocument? doc, out JsonElement data)
    {
        data = default;
        if (doc == null) return false;
        var root = doc.RootElement;
        if (root.TryGetProperty("Result", out var result) && result.ValueKind == JsonValueKind.Number && result.GetInt32() != 0)
            return false;
        return root.TryGetProperty("Data", out data) && data.ValueKind == JsonValueKind.Object;
    }
}

/// <summary>
/// I canali del registratore dalle due risposte che li descrivono: i nomi (<c>frmGetPreviewInfo</c>)
/// e le telecamere associate (<c>frmNetDevCFG</c>). Le due liste sono nell'ordine dei canali.
/// </summary>
public static class NvrChannels
{
    /// <summary>Nomi: <c>Data.Channels = [[nome, …], …]</c>. Un nome vuoto lascia quello che c'è.</summary>
    public static void ApplyNames(JsonElement data, List<ChannelInfo> channels)
    {
        if (!data.TryGetProperty("Channels", out var list) || list.ValueKind != JsonValueKind.Array) return;

        int index = 0;
        foreach (var entry in list.EnumerateArray())
        {
            if (index >= channels.Count) break;
            if (entry.ValueKind == JsonValueKind.Array && entry.GetArrayLength() > 0 && entry[0].ValueKind == JsonValueKind.String)
            {
                var name = entry[0].GetString();
                if (!string.IsNullOrWhiteSpace(name)) channels[index].Name = name.Trim();
            }
            index++;
        }
    }

    /// <summary>
    /// Telecamere associate: <c>Data.NetChannelList = [{IP, VideoPort, ProtocolType, Mac}, …]</c>; un
    /// indirizzo vuoto vuol dire canale libero, e i canali oltre la lista non hanno una telecamera.
    /// Ritorna falso se la risposta non contiene l'elenco: in quel caso non si sa quali canali
    /// siano usati e l'elenco non viene toccato.
    /// </summary>
    public static bool ApplyBindings(JsonElement data, List<ChannelInfo> channels)
    {
        if (!data.TryGetProperty("NetChannelList", out var list) || list.ValueKind != JsonValueKind.Array) return false;

        int index = 0;
        foreach (var entry in list.EnumerateArray())
        {
            if (index >= channels.Count) break;
            var channel = channels[index++];
            var ip = NvrJson.Str(entry, "IP");
            channel.IpcIp = string.IsNullOrWhiteSpace(ip) ? null : ip;
            channel.IpcPort = NvrJson.Num(entry, "VideoPort");
            channel.IpcProtocol = NvrJson.Num(entry, "ProtocolType");
            channel.IpcMac = NvrJson.Str(entry, "Mac");
            channel.HasIpc = channel.IpcIp != null;
        }
        for (; index < channels.Count; index++) channels[index].HasIpc = false;
        return true;
    }
}

/// <summary>
/// Gli intervalli registrati da una risposta di <c>frmFlashVideoQuery</c>:
/// <c>data.search_result = [{ch, data: [[tipo, inizio, fine, …], …]}, …]</c>, con il canale che
/// parte da 0 e i tempi in secondi dalla mezzanotte del giorno chiesto.
/// </summary>
public static class NvrRecordings
{
    private const int LastSecondOfDay = 86399;

    /// <summary>Aggiunge a <paramref name="result"/> gli intervalli della risposta. Ciò che non ha la forma attesa viene saltato.</summary>
    public static void AddSegments(JsonElement root, DateOnly date, IReadOnlyDictionary<int, string>? channelNames, List<RecordingSegment> result)
    {
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return;
        if (!data.TryGetProperty("search_result", out var found) || found.ValueKind != JsonValueKind.Array) return;

        foreach (var entry in found.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object) continue;
            int channel = NvrJson.Has(entry, "ch") ? NvrJson.Num(entry, "ch") + 1 : 0;
            if (channel <= 0 || !entry.TryGetProperty("data", out var segments) || segments.ValueKind != JsonValueKind.Array) continue;

            string name = channelNames != null && channelNames.TryGetValue(channel, out var known) ? known : $"CH{channel}";
            foreach (var segment in segments.EnumerateArray())
            {
                if (!TryReadSegment(segment, out int type, out int start, out int end)) continue;
                result.Add(new RecordingSegment
                {
                    Channel = channel,
                    ChannelName = name,
                    Date = date,
                    Start = TimeSpan.FromSeconds(start),
                    End = TimeSpan.FromSeconds(Math.Min(end, LastSecondOfDay)),
                    Type = (RecordingType)type
                });
            }
        }
    }

    /// <summary><c>[tipo, inizio, fine, …]</c>; <c>[0, 0, 0, …]</c> vuol dire «nessuna registrazione».</summary>
    private static bool TryReadSegment(JsonElement segment, out int type, out int start, out int end)
    {
        type = start = end = 0;
        if (segment.ValueKind != JsonValueKind.Array || segment.GetArrayLength() < 3) return false;
        if (!TryInt(segment[0], out type) || !TryInt(segment[1], out start) || !TryInt(segment[2], out end)) return false;
        if (type == 0 && start == 0 && end == 0) return false;
        return end >= start;
    }

    /// <summary>Un numero intero; falso per testo, decimali o altro, senza errori.</summary>
    private static bool TryInt(JsonElement value, out int number)
    {
        number = 0;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out number);
    }
}
