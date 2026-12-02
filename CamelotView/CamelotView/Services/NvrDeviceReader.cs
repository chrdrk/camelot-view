using System.Globalization;
using System.Text.Json;
using CamelotView.Models;
using static CamelotView.Services.NvrJson;

namespace CamelotView.Services;

/// <summary>
/// The reads of the recorder's state and configuration that the Device page
/// needs: recording plans, network, time, users, version. All read only,
/// through the session of <see cref="NvrApiService"/>.
/// </summary>
public sealed class NvrDeviceReader
{
    private readonly NvrApiService _api;

    public NvrDeviceReader(NvrApiService api) => _api = api;

    private static void Trace(string message) => Log.Info("NvrApi", message);

    /// <summary>
    /// Recording plan of a channel (<c>frmVideoPlanPara</c>, <c>Ch</c> 1-based, read only).
    /// The response has no <c>Result</c> field: only the presence of <c>Data</c> is evaluated.
    /// </summary>
    public async Task<RecordPlanInfo?> GetRecordPlanAsync(int channel)
    {
        using var doc = await _api.PostJsonAsync("frmVideoPlanPara", 0, channel);
        if (!TryGetDataLoose(doc, out var data)) return null;

        var plan = new RecordPlanInfo
        {
            Channel = channel,
            RecordMode = Num(data, "RecordMode"),
            PreRecordTime = Num(data, "PreRecordTime"),
            PostRecordTime = Num(data, "RecordTime")
        };

        if (data.TryGetProperty("RecordSched", out var sched) && sched.ValueKind == JsonValueKind.Array)
        {
            var days = new List<int[][]>();
            foreach (var day in sched.EnumerateArray())
            {
                if (day.ValueKind != JsonValueKind.Array) continue;
                var slots = new List<int[]>();
                foreach (var slot in day.EnumerateArray())
                {
                    if (slot.ValueKind != JsonValueKind.Array) continue;
                    slots.Add(slot.EnumerateArray()
                        .Select(v => v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0).ToArray());
                }
                days.Add(slots.ToArray());
            }
            plan.Schedule = days.ToArray();
        }

        return plan;
    }

    /// <summary>
    /// Network parameters of the NVR (<c>frmNetWorkCap</c> for the interface name,
    /// then <c>frmNetSetting_multi</c>), plus DDNS (<c>frmNetDDNSPara</c>) and e-mail
    /// (<c>frmEmailSetting</c>). No password is reported.
    /// </summary>
    public async Task<NvrNetworkInfo?> GetNetworkInfoAsync()
    {
        // The interface name is mandatory: with a numeric index the firmware
        // answers Result=-1 "get local eth cfg fail !"
        string iface;
        using (var cap = await _api.PostJsonAsync("frmNetWorkCap"))
            iface = TryGetData(cap, out var capData) ? InterfaceName(capData) : DefaultInterface;

        NvrNetworkInfo net;
        using (var doc = await _api.PostJsonAsync("frmNetSetting_multi",
                   new { Type = 0, Ch = -1, Data = new { NetworkCardIdx = iface } }, $"iface={iface}"))
        {
            if (!TryGetData(doc, out var d)) return null;
            net = ReadNetwork(d, iface);
        }

        using (var doc = await _api.PostJsonAsync("frmNetDDNSPara"))
        {
            if (TryGetData(doc, out var d)) ApplyDdns(net, d);
        }

        using (var doc = await _api.PostJsonAsync("frmEmailSetting"))
        {
            if (TryGetData(doc, out var d)) ApplyEmail(net, d);
        }

        return net;
    }

    private const string DefaultInterface = "eth0";

    /// <summary>The name of the first network card: <c>NetInterfaceCap = [[index, name, …], …]</c>.</summary>
    public static string InterfaceName(JsonElement data)
    {
        if (!data.TryGetProperty("NetInterfaceCap", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            return DefaultInterface;

        var first = list[0];
        bool named = first.ValueKind == JsonValueKind.Array && first.GetArrayLength() > 1 && first[1].ValueKind == JsonValueKind.String;
        return named ? first[1].GetString() ?? DefaultInterface : DefaultInterface;
    }

    /// <summary>The network parameters from a <c>frmNetSetting_multi</c> response.</summary>
    public static NvrNetworkInfo ReadNetwork(JsonElement d, string iface) => new()
    {
        Interface = iface,
        Ip = Str(d, "DVRIP"),
        Netmask = Str(d, "DVRIPMask"),
        Gateway = Str(d, "GatewayIpAddr"),
        Mac = Str(d, "MACAddr"),
        Dhcp = Flag(d, "UseDhcp"),
        AutoDns = Flag(d, "AutoGetDnsAddr"),
        Dns1 = Str(d, "DnsServer1IpAddr"),
        Dns2 = Str(d, "DnsServer2IpAddr"),
        HttpPort = Num(d, "HttpPortNo"),
        HttpsPort = Num(d, "HttpsPort"),
        RtspPort = Num(d, "RtspPort"),
        RtmpPort = Num(d, "RtmpPort"),
        DvrPort = Num(d, "DvrPort"),
        OnvifPort = Num(d, "wOnvifPort"),
        UpnpEnabled = Flag(d, "EnableUPNP"),
        PppoeEnabled = Flag(d, "EnablePPPOE")
    };

    /// <summary>The DDNS service from a <c>frmNetDDNSPara</c> response. The password is not read.</summary>
    public static void ApplyDdns(NvrNetworkInfo net, JsonElement d)
    {
        net.DdnsRead = true;
        net.DdnsEnabled = Flag(d, "EnableDDNS");
        net.DdnsServer = Str(d, "ServerName");
        net.DdnsDomain = Str(d, "DomainName");
        net.DdnsUser = Str(d, "UserName");
    }

    /// <summary>The sending of e-mails from a <c>frmEmailSetting</c> response. The password is not read.</summary>
    public static void ApplyEmail(NvrNetworkInfo net, JsonElement d)
    {
        net.EmailRead = true;
        net.EmailSender = Str(d, "SenderAddress");
        net.SmtpServer = Str(d, "SmtpServer");
        net.SmtpPort = Num(d, "SmtpPort");
        net.EmailSsl = Flag(d, "EnableSSL");
        // The firmware does not expose an "enabled" flag: it is deduced from the SMTP server
        net.EmailEnabled = !string.IsNullOrWhiteSpace(net.SmtpServer);

        if (!d.TryGetProperty("RecvArray", out var recipients) || recipients.ValueKind != JsonValueKind.Array) return;
        foreach (var recipient in recipients.EnumerateArray())
        {
            var address = recipient.ValueKind == JsonValueKind.Object ? Str(recipient, "RecvAddress") : string.Empty;
            if (!string.IsNullOrWhiteSpace(address)) net.EmailRecipients.Add(address);
        }
    }

    /// <summary>
    /// Device time and NTP/time zone configuration
    /// (<c>frmDeviceTimeCtrl</c>, <c>frmNetNtpPara</c>, <c>frmGetTimeZoneCap</c>, <c>frmDDSTPara</c>).
    /// </summary>
    public async Task<NvrTimeInfo?> GetTimeInfoAsync()
    {
        var info = new NvrTimeInfo();
        var any = false;

        using (var doc = await _api.PostJsonAsync("frmDeviceTimeCtrl", 0, 1))
        {
            if (TryGetData(doc, out var d) && d.TryGetProperty("Time", out var t) &&
                t.ValueKind == JsonValueKind.Array && t.GetArrayLength() >= 6)
            {
                try
                {
                    info.DeviceTime = new DateTime(t[0].GetInt32(), t[1].GetInt32(), t[2].GetInt32(),
                                                   t[3].GetInt32(), t[4].GetInt32(), t[5].GetInt32());
                    any = true;
                }
                catch (ArgumentOutOfRangeException)
                {
                    Trace("frmDeviceTimeCtrl: date/time out of range, ignored");
                }
            }
        }

        using (var doc = await _api.PostJsonAsync("frmNetNtpPara", 0, 1))
        {
            if (TryGetData(doc, out var d))
            {
                info.NtpEnabled = Flag(d, "EnableNTP");
                info.NtpServer = Str(d, "NTPServer");
                info.NtpIntervalHours = Num(d, "TimeInterval");
                info.TimeZoneType = Num(d, "TimeZoneType");
                info.BiasEnabled = Flag(d, "EnableBias");
                info.TimeOffsetMinutes = Num(d, "TimeOffsetMinute");
                any = true;
            }
        }

        using (var doc = await _api.PostJsonAsync("frmGetTimeZoneCap", 0, 1))
        {
            if (TryGetData(doc, out var d) && d.TryGetProperty("TimeZone", out var arr) &&
                arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var z in arr.EnumerateArray())
                {
                    if (Num(z, "TimeZoneType") == info.TimeZoneType)
                    {
                        info.TimeZoneDescription = Str(z, "TimeZoneDescribe");
                        break;
                    }
                }
            }
        }

        using (var doc = await _api.PostJsonAsync("frmDDSTPara", 0, 1))
        {
            if (TryGetData(doc, out var d))
            {
                info.DstRead = true;
                info.DstEnabled = Flag(d, "EnableDST");
                info.DstBiasMinutes = Num(d, "DSTBias");
                any = true;
            }
        }

        return any ? info : null;
    }

    /// <summary>
    /// List of the accounts configured on the NVR (<c>frmUserManage</c> Type 0, read only).
    /// The firmware does not return the passwords.
    /// </summary>
    public async Task<List<NvrUserAccount>?> GetUserAccountsAsync()
    {
        using var doc = await _api.PostJsonAsync("frmUserManage");
        if (!TryGetData(doc, out var data) ||
            !data.TryGetProperty("UserInfoList", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return null;

        var users = new List<NvrUserAccount>();
        foreach (var u in arr.EnumerateArray())
        {
            users.Add(new NvrUserAccount
            {
                UserName = Str(u, "UserName"),
                Priority = Num(u, "Priority")
            });
        }
        return users;
    }

    /// <summary>
    /// System information: firmware version (<c>GetFactoryInfo</c>) and
    /// general parameters of the device (<c>frmDevicePara</c>).
    /// </summary>
    public async Task<NvrSystemInfo?> GetSystemInfoAsync()
    {
        var info = new NvrSystemInfo();
        var any = false;

        using (var doc = await _api.PostJsonAsync("GetFactoryInfo", 0, 1))
        {
            if (TryGetData(doc, out var d))
            {
                info.SoftwareVersion = Str(d, "SoftwareVersion");
                info.HardwareVersion = Str(d, "HardwareVersion");
                info.VersionDescription = Str(d, "VersionDescription");
                any = true;
            }
        }

        using (var doc = await _api.PostJsonAsync("frmDevicePara"))
        {
            if (TryGetData(doc, out var d))
            {
                info.DeviceName = Str(d, "DVRName");
                info.DeviceId = Num(d, "DVRID");
                info.DiskCount = Num(d, "DiskNum");
                info.LocalResolution = Str(d, "CurLocalRes");
                // More reliable than those of the login: frmUserLogin reports
                // AlarmInPortNum=29 on the IPNVR116D, frmDevicePara 4 (how many it really has)
                info.AlarmInCount = Num(d, "AlarmInPortNum");
                info.AlarmOutCount = Num(d, "AlarmOutPortNum");
                any = true;
            }
        }

        return any ? info : null;
    }
}
