using System.Text.Json;
using System.Text.Json.Nodes;

namespace CamelotView.UiTests.Fakes;

/// <summary>
/// Le risposte del finto registratore alle letture dell'interfaccia web, nella forma che il
/// programma si aspetta (<c>Services/NvrApiService.cs</c>, <c>NvrDeviceReader.cs</c>, <c>NvrJson.cs</c>)
/// e che i test con JSON scritto a mano descrivono. Dati inventati.
/// </summary>
internal static class FakeWebResponses
{
    public static JsonNode For(string call, FakeRecorderModel model, int httpPort, int rtspPort) => call switch
    {
        "GetFactoryInfo" => Ok(new JsonObject
        {
            ["SoftwareVersion"] = model.FirmwareVersion,
            ["HardwareVersion"] = "FINTO-HW",
            ["VersionDescription"] = "Official Version",
        }),
        "frmDevicePara" => Ok(new JsonObject
        {
            ["DVRName"] = "Registratore finto",
            ["DVRID"] = 0,
            ["DiskNum"] = 1,
            ["CurLocalRes"] = "1920x1080",
            ["AlarmInPortNum"] = 4,
            ["AlarmOutPortNum"] = 1,
        }),
        "frmGetPreviewInfo" => Ok(new JsonObject
        {
            ["Channels"] = Array(AllChannels(model).Select(c => (JsonNode)new JsonArray(c?.Name ?? "", 1, 0))),
        }),
        "frmNetDevCFG" => Ok(new JsonObject
        {
            ["NetChannelList"] = Array(AllChannels(model).Select(c => (JsonNode)new JsonObject
            {
                ["IP"] = c?.CameraAddress ?? "",
                ["VideoPort"] = c?.CameraAddress != null ? 554 : 0,
                ["ProtocolType"] = c?.CameraAddress != null ? 21 : 0,
                ["Mac"] = c?.CameraAddress != null ? FakeRecorderModel.MadeUpHardwareAddress(c.Number) : "",
            })),
        }),
        "frmGetHDInfo" => Ok(new JsonObject
        {
            ["HDInfoList"] = new JsonArray(new JsonObject
            {
                ["HDNo"] = 0,
                ["SataHasDisk"] = 1,
                ["Capacity"] = 953_869,
                ["FreeSpace"] = 120_000,
                ["HdStatus"] = 0,
                ["HdRecordStatus"] = 1,
            }),
        }),
        "frmNetWorkCap" => Ok(new JsonObject { ["NetInterfaceCap"] = new JsonArray(new JsonArray(0, "eth0", 1)) }),
        "frmNetSetting_multi" => Ok(Network(httpPort, rtspPort)),
        "frmNetDDNSPara" => Ok(new JsonObject { ["EnableDDNS"] = 0, ["ServerName"] = "", ["DomainName"] = "", ["UserName"] = "" }),
        "frmEmailSetting" => Ok(new JsonObject { ["SmtpServer"] = "", ["SmtpPort"] = 25, ["EnableSSL"] = 0, ["RecvArray"] = new JsonArray() }),
        "frmDeviceTimeCtrl" => Ok(new JsonObject { ["Time"] = Now() }),
        "frmNetNtpPara" => Ok(new JsonObject
        {
            ["EnableNTP"] = 1,
            ["NTPServer"] = "ntp.example.com",
            ["TimeInterval"] = 24,
            ["TimeZoneType"] = 21,
            ["EnableBias"] = 0,
            ["TimeOffsetMinute"] = 0,
        }),
        "frmGetTimeZoneCap" => Ok(new JsonObject
        {
            ["TimeZone"] = new JsonArray(new JsonObject { ["TimeZoneType"] = 21, ["TimeZoneDescribe"] = "GMT+01:00" }),
        }),
        "frmDDSTPara" => Ok(new JsonObject { ["EnableDST"] = 1, ["DSTBias"] = 60 }),
        "frmUserManage" => Ok(new JsonObject
        {
            ["UserInfoList"] = new JsonArray(
                new JsonObject { ["UserName"] = model.UserName, ["Priority"] = 0 },
                new JsonObject { ["UserName"] = "ospite", ["Priority"] = 2 }),
        }),
        "frmUserOnline" => Ok(new JsonObject
        {
            ["LoginUserInfoList"] = new JsonArray(new JsonObject
            {
                ["UserName"] = model.UserName,
                ["LoginTime"] = "2026-01-02 03:04:05",
                ["LoginIP"] = "127.0.0.1",
                ["IsLocal"] = 0,
            }),
        }),
        // Questa risposta sul dispositivo vero non ha «Result»: solo «Data»
        "frmVideoPlanPara" => new JsonObject { ["Data"] = Plan() },
        "frmMotionDetPara" => Ok(new JsonObject
        {
            ["MotionDetetion"] = new JsonObject { ["EnableHandleMotion"] = 1, ["MotionSensitive"] = 3 },
            ["MotionScope"] = Array(Enumerable.Range(0, 18).Select(_ => (JsonNode)Array(Enumerable.Range(0, 22).Select(c => (JsonNode)(c % 2))))),
        }),
        // Lo stato degli allarmi: come molti firmware, non supportato
        _ => new JsonObject { ["Result"] = -1, ["ErrorString"] = "not support" },
    };

    /// <summary>
    /// La ricerca delle registrazioni (<c>frmFlashVideoQuery</c>), con le chiavi minuscole di questa
    /// chiamata: chiede canali da 1 (<c>content</c>), il giorno (<c>date</c>) e la maschera dei tipi
    /// (<c>trig_type</c>); risponde canali da 0 e, per ognuno, <c>[tipo, inizio, fine, maschera]</c>
    /// in secondi dalla mezzanotte, o <c>[[0, 0, 0, 0]]</c> se non c'è niente.
    /// </summary>
    public static JsonNode RecordingSearch(string body, FakeRecorderModel model)
    {
        var (channels, day, mask) = ReadSearch(body);
        model.Recordings.Queries.Enqueue((day, channels));

        var withCamera = model.Channels.Where(c => c.CameraAddress != null).Select(c => c.Number).ToHashSet();
        return new JsonObject
        {
            ["result"] = 0,
            ["data"] = new JsonObject
            {
                ["search_result"] = Array(channels.Select(ch => (JsonNode)new JsonObject
                {
                    ["ch"] = ch - 1,
                    ["inquiry_type"] = mask,
                    ["data"] = SegmentList(model.Recordings.For(day, ch, withCamera.Contains(ch)).Where(s => (s.Type & mask) != 0), mask),
                })),
            },
        };
    }

    /// <summary>Canali, giorno e maschera della richiesta; un corpo malformato vale come ricerca vuota.</summary>
    private static (int[] Channels, DateOnly Day, int Mask) ReadSearch(string body)
    {
        try
        {
            var request = JsonNode.Parse(body);
            var channels = (request?["content"]?.AsArray() ?? []).Select(n => n?.GetValue<int>() ?? 0).Where(n => n > 0).ToArray();
            var date = request?["date"]?.AsArray().Select(n => n?.GetValue<int>() ?? 0).ToArray() ?? [];
            int mask = request?["trig_type"]?.GetValue<int>() ?? 0x7FFF;
            return (channels, date.Length == 3 ? new DateOnly(date[0], date[1], date[2]) : FakeRecordingCatalog.Today, mask);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentOutOfRangeException)
        {
            return ([], FakeRecordingCatalog.Today, 0x7FFF);
        }
    }

    private static JsonArray SegmentList(IEnumerable<FakeSegment> segments, int mask)
    {
        var list = Array(segments.Select(s => (JsonNode)new JsonArray(s.Type, (int)s.Start.TotalSeconds, (int)s.End.TotalSeconds, mask)));
        return list.Count > 0 ? list : new JsonArray(new JsonArray(0, 0, 0, 0));
    }

    private static JsonObject Ok(JsonObject data) => new() { ["Result"] = 0, ["Data"] = data };

    private static JsonArray Array(IEnumerable<JsonNode> items) => [.. items];

    /// <summary>I canali da 1 al più alto, con un buco dove il modello non ne ha (canale senza nome né telecamera).</summary>
    private static IEnumerable<FakeChannel?> AllChannels(FakeRecorderModel model)
    {
        var channels = model.Channels;
        int last = channels.Count == 0 ? 0 : channels.Max(c => c.Number);
        return Enumerable.Range(1, last).Select(n => channels.FirstOrDefault(c => c.Number == n));
    }

    private static JsonObject Network(int httpPort, int rtspPort) => new()
    {
        ["DVRIP"] = FakeRecorderModel.DocumentationAddress(10),
        ["DVRIPMask"] = "255.255.255.0",
        ["GatewayIpAddr"] = FakeRecorderModel.DocumentationAddress(1),
        ["MACAddr"] = FakeRecorderModel.MadeUpHardwareAddress(1),
        ["UseDhcp"] = 0,
        ["AutoGetDnsAddr"] = 0,
        ["DnsServer1IpAddr"] = FakeRecorderModel.DocumentationAddress(1),
        ["DnsServer2IpAddr"] = "",
        ["HttpPortNo"] = httpPort,
        ["HttpsPort"] = 443,
        ["RtspPort"] = rtspPort,
        ["RtmpPort"] = 1935,
        ["DvrPort"] = 6036,
        ["wOnvifPort"] = 8082,
        ["EnableUPNP"] = 0,
        ["EnablePPPOE"] = 0,
    };

    private static JsonArray Now()
    {
        var t = DateTime.Now;
        return new JsonArray(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second);
    }

    /// <summary>Registrazione continua tutti i giorni: sette giorni con una fascia ciascuno.</summary>
    private static JsonObject Plan() => new()
    {
        ["RecordMode"] = 0,
        ["PreRecordTime"] = 5,
        ["RecordTime"] = 30,
        ["RecordSched"] = Array(Enumerable.Range(0, 7).Select(_ => (JsonNode)new JsonArray(new JsonArray(1, 0, 0, 23, 59)))),
    };
}
