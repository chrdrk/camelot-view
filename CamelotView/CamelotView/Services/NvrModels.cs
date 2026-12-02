using System.Globalization;
using System.Text.Json;
using CamelotView.Localization;
using CamelotView.Models;

namespace CamelotView.Services;

// What the recorder declares about itself through its web interface: the types into which
// NvrApiService and NvrDeviceReader translate the responses.

/// <summary>
/// Information about the NVR device (from the frmUserLogin response)
/// </summary>
public class NvrDeviceInfo
{
    public string DeviceType { get; set; } = string.Empty;
    public int DvrType { get; set; }
    public string SerialNumber { get; set; } = string.Empty;
    public string HardwareVersion { get; set; } = string.Empty;
    public string SoftwareVersion { get; set; } = string.Empty;
    public int ChannelCount { get; set; }
    public int HttpPort { get; set; }
    public int RtspPort { get; set; }
    public int RtmpPort { get; set; }
    public int DvrPort { get; set; }
    public int AlarmInCount { get; set; }
    public int AlarmOutCount { get; set; }
    public bool SupportSmart { get; set; }
    public List<string> NvrIps { get; set; } = new();
    public string RawResponse { get; set; } = string.Empty;

    /// <summary>Builds the info from the login JSON (<c>{Result, Data:{...}}</c>).</summary>
    public static NvrDeviceInfo FromLoginResponse(JsonElement root, string raw)
    {
        var info = new NvrDeviceInfo { RawResponse = raw };
        if (!root.TryGetProperty("Data", out var d) || d.ValueKind != JsonValueKind.Object)
            return info;

        static int Int(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
        static string Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        info.DvrType = Int(d, "DVRType");
        info.DeviceType = info.DvrType switch
        {
            5 => "NVR",
            3 => RecorderText.DeviceTypeIpCamera,
            1 => "DVR",
            _ => TextLookup.Format(RecorderText.DeviceTypeNumber, info.DvrType)
        };
        info.SerialNumber = Str(d, "SerialNumber");
        info.ChannelCount = Int(d, "ChanNum");
        info.HttpPort = Int(d, "HttpPort");
        info.RtspPort = Int(d, "RTSPPort");
        info.RtmpPort = Int(d, "RTMPPort");
        info.DvrPort = Int(d, "DVRPort");
        info.AlarmInCount = Int(d, "AlarmInPortNum");
        info.AlarmOutCount = Int(d, "AlarmOutPortNum");
        info.SupportSmart = Int(d, "SupportSmart") != 0;
        if (d.TryGetProperty("NVRIp", out var ips) && ips.ValueKind == JsonValueKind.Array)
            info.NvrIps = ips.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList();
        return info;
    }
}

/// <summary>
/// Session registered on the NVR (frmUserOnline)
/// </summary>
public class OnlineUserInfo
{
    public string UserName { get; set; } = string.Empty;
    public string LoginTime { get; set; } = string.Empty;
    public string LoginIp { get; set; } = string.Empty;
    public bool IsLocal { get; set; }
}

/// <summary>
/// Motion detection parameters of a channel (frmMotionDetPara)
/// </summary>
public class MotionDetectionParams
{
    public int Channel { get; set; }
    public bool Enabled { get; set; }
    /// <summary>Sensitivity as the firmware exposes it (0..6 scale observed).</summary>
    public int Sensitivity { get; set; }
    /// <summary>Grid [row][column] of the monitored cells (18x22 observed).</summary>
    public bool[][] Grid { get; set; } = Array.Empty<bool[]>();
}

/// <summary>
/// Disk of the NVR (frmGetHDInfo)
/// </summary>
public class DiskInfo
{
    public int Index { get; set; }
    public bool Present { get; set; }
    public int CapacityMb { get; set; }
    public int FreeMb { get; set; }
    /// <summary>State as the firmware encodes it (6 observed = normal, in use).</summary>
    public int Status { get; set; }
    public bool Recording { get; set; }
}

/// <summary>
/// Motion detection event
/// </summary>
public class MotionEvent
{
    public int Channel { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime? EndTime { get; set; }
    public string EventType { get; set; } = "VideoMotion";
}

/// <summary>
/// Recording plan of a channel (frmVideoPlanPara, read only).
/// </summary>
public class RecordPlanInfo
{
    public int Channel { get; set; }

    /// <summary>0 = none, 1 = scheduled, 2 = on alarm, 3 = scheduled + alarm.</summary>
    public int RecordMode { get; set; }

    public int PreRecordTime { get; set; }
    public int PostRecordTime { get; set; }

    /// <summary>7 days (0 = Monday) × up to 8 slots <c>[hhStart, mmStart, hhEnd, mmEnd]</c>.</summary>
    public int[][][] Schedule { get; set; } = Array.Empty<int[][]>();

    public string ModeName => RecordMode switch
    {
        0 => DeviceText.RecordModeNone,
        1 => DeviceText.RecordModeScheduled,
        2 => DeviceText.RecordModeAlarm,
        3 => DeviceText.RecordModeScheduledAndAlarm,
        _ => TextLookup.Format(DeviceText.RecordModeNumber, RecordMode)
    };
}

/// <summary>
/// Network parameters of the NVR (frmNetSetting_multi + frmNetDDNSPara + frmEmailSetting).
/// The passwords are never reported.
/// </summary>
public class NvrNetworkInfo
{
    public string Interface { get; set; } = string.Empty;
    public string Ip { get; set; } = string.Empty;
    public string Netmask { get; set; } = string.Empty;
    public string Gateway { get; set; } = string.Empty;
    public string Mac { get; set; } = string.Empty;
    public bool Dhcp { get; set; }
    public bool AutoDns { get; set; }
    public string Dns1 { get; set; } = string.Empty;
    public string Dns2 { get; set; } = string.Empty;
    public int HttpPort { get; set; }
    public int HttpsPort { get; set; }
    public int RtspPort { get; set; }
    public int RtmpPort { get; set; }
    public int DvrPort { get; set; }
    public int OnvifPort { get; set; }
    public bool UpnpEnabled { get; set; }
    public bool PppoeEnabled { get; set; }

    public bool DdnsRead { get; set; }
    public bool DdnsEnabled { get; set; }
    public string DdnsServer { get; set; } = string.Empty;
    public string DdnsDomain { get; set; } = string.Empty;
    public string DdnsUser { get; set; } = string.Empty;

    public bool EmailRead { get; set; }
    public bool EmailEnabled { get; set; }
    public string EmailSender { get; set; } = string.Empty;
    public string SmtpServer { get; set; } = string.Empty;
    public int SmtpPort { get; set; }
    public bool EmailSsl { get; set; }
    public List<string> EmailRecipients { get; } = new();
}

/// <summary>
/// Device time, NTP, time zone and daylight saving time (read only).
/// </summary>
public class NvrTimeInfo
{
    public DateTime? DeviceTime { get; set; }
    public bool NtpEnabled { get; set; }
    public string NtpServer { get; set; } = string.Empty;
    public int NtpIntervalHours { get; set; }
    public int TimeZoneType { get; set; }
    public string TimeZoneDescription { get; set; } = string.Empty;
    public bool BiasEnabled { get; set; }
    public int TimeOffsetMinutes { get; set; }
    public bool DstRead { get; set; }
    public bool DstEnabled { get; set; }
    public int DstBiasMinutes { get; set; }
}

/// <summary>
/// Account configured on the NVR (frmUserManage). No password.
/// </summary>
public class NvrUserAccount
{
    public string UserName { get; set; } = string.Empty;

    /// <summary>0 = administrator, 1 = default, 2 = operator, 3 = normal user, 4 = none.</summary>
    public int Priority { get; set; }

    public string RoleName => Priority switch
    {
        0 => DeviceText.RoleAdministrator,
        1 => DeviceText.RoleDefault,
        2 => DeviceText.RoleOperator,
        3 => DeviceText.RoleNormalUser,
        4 => DeviceText.RoleNone,
        _ => TextLookup.Format(DeviceText.RoleLevel, Priority)
    };
}

/// <summary>
/// System information (GetFactoryInfo + frmDevicePara).
/// </summary>
public class NvrSystemInfo
{
    public string SoftwareVersion { get; set; } = string.Empty;
    public string HardwareVersion { get; set; } = string.Empty;
    public string VersionDescription { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public int DeviceId { get; set; }
    public int DiskCount { get; set; }
    public string LocalResolution { get; set; } = string.Empty;

    /// <summary>Alarm inputs according to <c>frmDevicePara</c> (more reliable than the login).</summary>
    public int AlarmInCount { get; set; }

    /// <summary>Alarm outputs according to <c>frmDevicePara</c>.</summary>
    public int AlarmOutCount { get; set; }
}

/// <summary>Why the login to the recorder's web interface failed.</summary>
public enum NvrLoginFailure
{
    None,

    /// <summary>No response: wrong address or port, recorder turned off or off the network.</summary>
    Unreachable,

    /// <summary>It answers, but does not have the web interface the program knows.</summary>
    NotSupported,

    /// <summary>It has the interface, but rejects the user name or password.</summary>
    WrongCredentials
}

/// <summary>
/// The recorder's web interface is not usable. The message is already written for
/// the user.
/// </summary>
public sealed class NvrUnavailableException : Exception
{
    public NvrLoginFailure Reason { get; }

    public NvrUnavailableException(string message, NvrLoginFailure reason) : base(message)
    {
        Reason = reason;
    }
}
