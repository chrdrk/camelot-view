using System.Text.Json;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// Defensive reading of the recorder's JSON responses, which have the form
/// <c>{Result: 0|-1, ErrorString?, Data?}</c>: the firmware omits the fields it does not support and
/// sometimes changes the type of a value, so every read has a fallback instead of an error.
/// </summary>
internal static class NvrJson
{
    public static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    public static int Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;

    public static bool Flag(JsonElement e, string name) => Num(e, name) != 0;

    /// <summary>True if the field is there and is a number.</summary>
    public static bool Has(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number;

    /// <summary>The <c>Data</c> part of a successful response: it takes <c>Result</c> = 0 and a <c>Data</c> object.</summary>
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
    /// Like <see cref="TryGetData"/>, but also accepts the responses without the <c>Result</c> field:
    /// <c>frmVideoPlanPara</c> returns only <c>Data</c>.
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
/// The recorder's channels from the two responses that describe them: the names (<c>frmGetPreviewInfo</c>)
/// and the associated cameras (<c>frmNetDevCFG</c>). The two lists are in channel order.
/// </summary>
public static class NvrChannels
{
    /// <summary>Names: <c>Data.Channels = [[name, …], …]</c>. An empty name leaves the one that is there.</summary>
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
    /// Associated cameras: <c>Data.NetChannelList = [{IP, VideoPort, ProtocolType, Mac}, …]</c>; an
    /// empty address means a free channel, and the channels beyond the list have no camera.
    /// Returns false if the response does not contain the list: in that case it is not known which channels
    /// are used and the list is not touched.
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
/// The recorded ranges from a <c>frmFlashVideoQuery</c> response:
/// <c>data.search_result = [{ch, data: [[type, start, end, …], …]}, …]</c>, with the channel
/// starting from 0 and the times in seconds from midnight of the requested day.
/// </summary>
public static class NvrRecordings
{
    private const int LastSecondOfDay = 86399;

    /// <summary>Adds the ranges of the response to <paramref name="result"/>. What does not have the expected shape is skipped.</summary>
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

    /// <summary><c>[type, start, end, …]</c>; <c>[0, 0, 0, …]</c> means "no recording".</summary>
    private static bool TryReadSegment(JsonElement segment, out int type, out int start, out int end)
    {
        type = start = end = 0;
        if (segment.ValueKind != JsonValueKind.Array || segment.GetArrayLength() < 3) return false;
        if (!TryInt(segment[0], out type) || !TryInt(segment[1], out start) || !TryInt(segment[2], out end)) return false;
        if (type == 0 && start == 0 && end == 0) return false;
        return end >= start;
    }

    /// <summary>An integer; false for text, decimals or anything else, without errors.</summary>
    private static bool TryInt(JsonElement value, out int number)
    {
        number = 0;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out number);
    }
}
