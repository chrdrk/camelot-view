using System.Diagnostics;
using System.Globalization;
using System.Text;
using CamelotView.Localization;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// The recorder's diagnostics report: a series of reads (device, channels, disks,
/// sessions, motion detection) put into a text to attach to a report. Only
/// reads: it changes nothing on the device.
/// </summary>
public static class NvrDiagnostics
{
    // Invariant culture: the report ends up in a file attached to the reports,
    // it must have the same format on any Windows
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Width of the labels of the "Device" section: the values all start from the same column.</summary>
    private const int Label = 17;

    /// <summary>A text of the report with its values, in the invariant culture.</summary>
    private static string F(string format, params object?[] args) => string.Format(Inv, format, args);

    public static async Task<string> RunAsync(NvrApiService api)
    {
        var sb = new StringBuilder();
        sb.AppendLine(F(SettingsText.ReportTitle, api.BaseUrl, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv)));
        sb.AppendLine(SettingsText.ReportReadOnly);
        sb.AppendLine();

        var sw = Stopwatch.StartNew();
        var reused = api.IsLoggedIn;
        var loggedIn = reused || await api.LoginAsync();
        sb.AppendLine(Inv, $"Login: {(loggedIn ? "OK" : SettingsText.ReportLoginFailed)} {(reused ? SettingsText.ReportSessionReused : $"({sw.ElapsedMilliseconds} ms)")}");
        if (!loggedIn)
        {
            sb.AppendLine(F(SettingsText.ReportCannotContinue, api.LastLoginFailure, api.DescribeLoginFailure()));
            return sb.ToString();
        }

        await AppendDeviceAsync(sb, api);
        var channels = await api.GetChannelsAsync();
        AppendChannels(sb, channels);
        AppendDisks(sb, await api.GetDisksAsync());
        AppendSessions(sb, await api.GetOnlineUsersAsync());
        await AppendMotionAsync(sb, api, channels);

        sb.AppendLine();
        sb.AppendLine(F(SettingsText.ReportTotalDuration, sw.ElapsedMilliseconds));
        return sb.ToString();
    }

    private static async Task AppendDeviceAsync(StringBuilder sb, NvrApiService api)
    {
        var info = api.DeviceInfo!;
        var system = await new NvrDeviceReader(api).GetSystemInfoAsync();
        var verdict = FirmwareCompatibility.ForRecorder(system?.SoftwareVersion);

        sb.AppendLine();
        sb.AppendLine(SettingsText.ReportDeviceHeader);
        sb.AppendLine(Inv, $"{SettingsText.ReportType,-Label}{info.DeviceType} (DVRType={info.DvrType})");
        sb.AppendLine(Inv, $"{"Firmware:",-Label}{system?.SoftwareVersion} {system?.VersionDescription}");
        sb.AppendLine(Inv, $"{SettingsText.ReportCompatibility,-Label}{verdict.Level}: {verdict.Message}");
        sb.AppendLine(Inv, $"{SettingsText.ReportSerial,-Label}{info.SerialNumber}");
        sb.AppendLine(Inv, $"{SettingsText.ReportChannels,-Label}{info.ChannelCount}");
        sb.AppendLine(Inv, $"{SettingsText.ReportPorts,-Label}HTTP {info.HttpPort}, RTSP {info.RtspPort}, RTMP {info.RtmpPort}, DVR {info.DvrPort}");
        sb.AppendLine(Inv, $"{SettingsText.ReportAlarms,-Label}{DeviceSummary.AlarmInputsOutputs(info.AlarmInCount, info.AlarmOutCount)}");
        sb.AppendLine(Inv, $"{SettingsText.ReportSmart,-Label}{(info.SupportSmart ? SettingsText.ReportSupported : SettingsText.ReportNo)}");
        sb.AppendLine(Inv, $"{SettingsText.ReportDeclaredIps,-Label}{string.Join(", ", info.NvrIps)}");
    }

    private static void AppendChannels(StringBuilder sb, List<ChannelInfo> channels)
    {
        sb.AppendLine();
        sb.AppendLine(SettingsText.ReportChannelsHeader);
        foreach (var c in channels)
        {
            var ipc = c.HasIpc ? $"{c.IpcIp}:{c.IpcPort} proto={c.IpcProtocol}{(string.IsNullOrEmpty(c.IpcMac) ? "" : " mac=" + c.IpcMac)}" : SettingsText.ReportNoCamera;
            sb.AppendLine(Inv, $"CH{c.Channel:D2}  {c.Name,-32} {ipc}");
        }
        sb.AppendLine(F(TextLookup.Plural(channels.Count, SettingsText.ReportChannelsTotalOne, SettingsText.ReportChannelsTotalMany), channels.Count, channels.Count(c => c.HasIpc)));
    }

    private static void AppendDisks(StringBuilder sb, List<DiskInfo> disks)
    {
        sb.AppendLine();
        sb.AppendLine(SettingsText.ReportDisksHeader);
        foreach (var d in disks.Where(d => d.Present))
            sb.AppendLine(F(SettingsText.ReportDisk, d.Index, d.CapacityMb / 1024.0, d.FreeMb / 1024.0, d.Status, d.Recording ? SettingsText.ReportRecording : SettingsText.ReportNotRecording));
        if (!disks.Any(d => d.Present)) sb.AppendLine(SettingsText.ReportNoDisk);
    }

    private static void AppendSessions(StringBuilder sb, List<OnlineUserInfo> users)
    {
        sb.AppendLine();
        sb.AppendLine(SettingsText.ReportSessionsHeader);
        foreach (var g in users.GroupBy(u => (u.LoginIp, u.UserName, u.IsLocal)).OrderBy(g => g.Key.LoginIp))
        {
            var last = g.Max(u => u.LoginTime);
            sb.AppendLine(Inv, $"{g.Key.LoginIp,-16} {g.Key.UserName,-12} x{g.Count(),-3} {(g.Key.IsLocal ? SettingsText.ReportLocal : SettingsText.ReportRemote)}  {F(SettingsText.ReportLastLogin, last)}");
        }
        sb.AppendLine(F(TextLookup.Plural(users.Count, SettingsText.ReportSessionsTotalOne, SettingsText.ReportSessionsTotalMany), users.Count));
    }

    private static async Task AppendMotionAsync(StringBuilder sb, NvrApiService api, List<ChannelInfo> channels)
    {
        sb.AppendLine();
        sb.AppendLine(SettingsText.ReportMotionHeader);
        foreach (var c in channels.Where(c => c.HasIpc))
        {
            var mp = await api.GetMotionParamsAsync(c.Channel);
            if (mp == null)
            {
                sb.AppendLine(Inv, $"CH{c.Channel:D2}  {SettingsText.ReportReadFailed}");
                continue;
            }
            var rows = mp.Grid.Length;
            var cols = rows > 0 ? mp.Grid[0].Length : 0;
            var active = mp.Grid.Sum(r => r.Count(x => x));
            sb.AppendLine(Inv, $"CH{c.Channel:D2}  {(mp.Enabled ? SettingsText.ReportMotionOn : SettingsText.ReportMotionOff),-7} {F(SettingsText.ReportMotion, mp.Sensitivity, cols, rows, active)}");
        }
    }
}
