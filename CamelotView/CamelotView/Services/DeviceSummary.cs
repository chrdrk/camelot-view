using System.Globalization;
using CamelotView.Localization;

namespace CamelotView.Services;

/// <summary>
/// The "label: value" rows of the Device page, built from what the recorder declares.
/// Only text from data already read: no network and no interface, so it can be tested.
/// </summary>
public static class DeviceSummary
{
    /// <summary>The "Device" tab. Labels without a value do not appear.</summary>
    public static List<(string Label, string Value)> DeviceRows(string address, NvrDeviceInfo info, NvrSystemInfo? system)
    {
        var rows = new List<(string, string)>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) rows.Add((label, value));
        }

        Add(DeviceText.RowAddress, address);
        Add(DeviceText.RowDeviceName, system?.DeviceName);
        Add(DeviceText.RowType, $"{info.DeviceType} (DVRType {info.DvrType})");
        Add(DeviceText.RowSerialNumber, info.SerialNumber);
        Add(DeviceText.RowFirmwareVersion, string.Join("  ", new[] { system?.SoftwareVersion, system?.VersionDescription }
            .Where(s => !string.IsNullOrWhiteSpace(s))));
        Add(DeviceText.RowCompatibility, FirmwareCompatibility.ForRecorder(system?.SoftwareVersion).Message);
        Add(DeviceText.RowHardwareVersion, system?.HardwareVersion);
        Add(DeviceText.RowChannels, info.ChannelCount.ToString(CultureInfo.InvariantCulture));
        Add(DeviceText.RowPorts, $"HTTP {info.HttpPort} · RTSP {info.RtspPort} · RTMP {info.RtmpPort} · DVR {info.DvrPort}");

        // The login reports an implausible number of alarm inputs (29 on the reference
        // device): when present, the value from the device parameters is preferred
        var alarmIn = system is { AlarmInCount: > 0 } ? system.AlarmInCount : info.AlarmInCount;
        var alarmOut = system is { AlarmOutCount: > 0 } ? system.AlarmOutCount : info.AlarmOutCount;
        Add(DeviceText.RowAlarmInputsOutputs, AlarmInputsOutputs(alarmIn, alarmOut));
        Add(DeviceText.RowLocalVideoOutput, system?.LocalResolution);
        Add(DeviceText.RowSmartAnalysis, info.SupportSmart ? DeviceText.SmartSupported : DeviceText.SmartNotSupported);
        Add(DeviceText.RowDeclaredIps, string.Join(", ", info.NvrIps));
        return rows;
    }

    /// <summary>The number of alarm inputs and outputs, each with its noun ("4 inputs, 1 output").</summary>
    public static string AlarmInputsOutputs(int inputs, int outputs) =>
        TextLookup.FormatCount(inputs, DeviceText.AlarmInputOne, DeviceText.AlarmInputMany) + ", " +
        TextLookup.FormatCount(outputs, DeviceText.AlarmOutputOne, DeviceText.AlarmOutputMany);

    /// <summary>The "Network and time" tab: first the network, then the clock. What was not read is missing.</summary>
    /// <param name="now">The time of this PC, to tell how far the device's clock drifts.</param>
    public static List<(string Label, string Value)> NetworkRows(NvrNetworkInfo? net, NvrTimeInfo? time, DateTime now)
    {
        var rows = new List<(string, string)>();
        if (net != null) AddNetwork(rows, net);
        if (time != null) AddTime(rows, time, now);
        return rows;
    }

    /// <summary>What is missing in the "Network and time" tab; empty if everything was read.</summary>
    public static string NetworkStatus(NvrNetworkInfo? net, NvrTimeInfo? time) => (net, time) switch
    {
        (null, null) => DeviceText.NetworkDataNotAvailable,
        (null, _) => DeviceText.NetworkSettingsNotRead,
        (_, null) => DeviceText.DateTimeNotRead,
        _ => string.Empty
    };

    /// <summary>Difference between the device's time and the PC's, if it matters (from two minutes up).</summary>
    public static string DescribeDrift(DateTime deviceTime, DateTime now)
    {
        var delta = deviceTime - now;
        var minutes = Math.Abs(delta.TotalMinutes);
        if (minutes < 2) return string.Empty;
        return minutes < 120
            ? "  " + TextLookup.Format(DeviceText.DriftMinutes, delta.TotalMinutes)
            : "  " + TextLookup.Format(DeviceText.DriftHours, delta.TotalHours);
    }

    /// <summary>"enabled" or "disabled".</summary>
    private static string OnOff(bool enabled) => enabled ? DeviceText.Enabled : DeviceText.Disabled;

    private static void AddNetwork(List<(string, string)> rows, NvrNetworkInfo net)
    {
        rows.Add((DeviceText.RowInterface, net.Interface));
        rows.Add((DeviceText.RowIpAddress, $"{net.Ip} / {net.Netmask}" + (net.Dhcp ? "  (DHCP)" : "  " + DeviceText.IpStatic)));
        rows.Add(("Gateway", string.IsNullOrWhiteSpace(net.Gateway) ? "—" : net.Gateway));
        rows.Add(("DNS", (net.AutoDns ? DeviceText.DnsAutomatic : DeviceText.DnsManual) + " — " +
                         string.Join(", ", new[] { net.Dns1, net.Dns2 }.Where(s => !string.IsNullOrWhiteSpace(s)).DefaultIfEmpty(DeviceText.DnsNone))));
        rows.Add(("MAC", net.Mac));
        rows.Add((DeviceText.RowDevicePorts,
            $"HTTP {net.HttpPort} · HTTPS {net.HttpsPort} · RTSP {net.RtspPort} · RTMP {net.RtmpPort} · DVR {net.DvrPort}" +
            (net.OnvifPort > 0 ? $" · ONVIF {net.OnvifPort}" : "")));
        rows.Add(("UPnP / PPPoE", $"UPnP {OnOff(net.UpnpEnabled)} · PPPoE {OnOff(net.PppoeEnabled)}"));

        if (net.DdnsRead) rows.Add(("DDNS", DescribeDdns(net)));
        if (net.EmailRead) rows.Add((DeviceText.RowEmail, DescribeEmail(net)));
    }

    private static string DescribeDdns(NvrNetworkInfo net) => net.DdnsEnabled
        ? TextLookup.Format(DeviceText.DdnsEnabled, net.DdnsServer) +
          (string.IsNullOrWhiteSpace(net.DdnsDomain) ? "" : ", " + TextLookup.Format(DeviceText.DdnsDomain, net.DdnsDomain)) +
          (string.IsNullOrWhiteSpace(net.DdnsUser) ? "" : ", " + TextLookup.Format(DeviceText.DdnsUser, net.DdnsUser))
        : TextLookup.Format(DeviceText.DdnsDisabled, net.DdnsServer);

    private static string DescribeEmail(NvrNetworkInfo net) => net.EmailEnabled
        ? TextLookup.Format(DeviceText.EmailConfigured, net.SmtpServer, net.SmtpPort) + (net.EmailSsl ? " (SSL)" : "") +
          (string.IsNullOrWhiteSpace(net.EmailSender) ? "" : ", " + TextLookup.Format(DeviceText.EmailSender, net.EmailSender)) +
          (net.EmailRecipients.Count > 0 ? ", " + TextLookup.Format(DeviceText.EmailRecipients, string.Join(", ", net.EmailRecipients)) : "")
        : DeviceText.EmailNotConfigured;

    private static void AddTime(List<(string, string)> rows, NvrTimeInfo time, DateTime now)
    {
        rows.Add((DeviceText.RowDeviceTime, time.DeviceTime.HasValue
            ? time.DeviceTime.Value.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.CurrentCulture) + DescribeDrift(time.DeviceTime.Value, now)
            : DeviceText.ValueNotAvailable));
        rows.Add((DeviceText.RowTimeZone, string.IsNullOrWhiteSpace(time.TimeZoneDescription)
            ? TextLookup.Format(DeviceText.TypeNumber, time.TimeZoneType)
            : time.TimeZoneDescription + (time.BiasEnabled ? "  " + TextLookup.Format(DeviceText.TimeZoneOffset, time.TimeOffsetMinutes) : "")));
        rows.Add(("NTP", time.NtpEnabled
            ? TextLookup.Format(DeviceText.NtpEnabled, string.IsNullOrWhiteSpace(time.NtpServer) ? DeviceText.NtpServerNotSet : time.NtpServer) +
              (time.NtpIntervalHours > 0 ? ", " + TextLookup.Format(DeviceText.NtpInterval, time.NtpIntervalHours) : "")
            : DeviceText.Disabled));
        if (time.DstRead)
            rows.Add((DeviceText.RowDaylightSaving, time.DstEnabled
                ? TextLookup.Format(DeviceText.DaylightSavingEnabled, time.DstBiasMinutes)
                : DeviceText.DaylightSavingDisabled));
    }

    // ------------------------------------------------------------------ Disks

    /// <summary>A size given in MB, in the most readable unit.</summary>
    public static string FormatSize(long megabytes)
    {
        if (megabytes <= 0) return "0 MB";
        if (megabytes >= 1024L * 1024) return $"{megabytes / 1024.0 / 1024.0:F2} TB";
        if (megabytes >= 1024) return $"{megabytes / 1024.0:F1} GB";
        return $"{megabytes} MB";
    }

    /// <summary>The used space of a disk, in MB (never negative).</summary>
    public static long UsedMb(DiskInfo disk) => Math.Max(0, disk.CapacityMb - disk.FreeMb);

    /// <summary>The detail row of a slot: usage or "no disk".</summary>
    public static string DiskDetail(DiskInfo disk)
    {
        if (!disk.Present) return DeviceText.DiskSlotEmpty;
        var used = UsedMb(disk);
        return TextLookup.Format(DeviceText.DiskUsage, FormatSize(used), FormatSize(disk.CapacityMb), FormatSize(disk.FreeMb)) +
               (disk.CapacityMb > 0 ? " " + TextLookup.Format(DeviceText.DiskUsedPercent, (double)used / disk.CapacityMb) : "");
    }

    /// <summary>The state of a slot, as the firmware encodes it.</summary>
    public static string DiskState(DiskInfo disk) =>
        (disk.Present ? DescribeDiskStatus(disk.Status) : DeviceText.DiskAbsent) + (disk.Recording ? " · " + DeviceText.DiskRecording : "");

    private static string DescribeDiskStatus(int status) => status switch
    {
        0 => DeviceText.DiskNotInitialized,
        6 => DeviceText.DiskNormal,
        _ => TextLookup.Format(DeviceText.DiskStatusCode, status)
    };

    /// <summary>The total of the "Disks" tab (at least one slot).</summary>
    public static string DisksStatus(IReadOnlyCollection<DiskInfo> disks)
    {
        var present = disks.Where(d => d.Present).ToList();
        long totalMb = present.Sum(d => (long)d.CapacityMb);
        long freeMb = present.Sum(d => (long)d.FreeMb);
        var bays = TextLookup.FormatCount(disks.Count, DeviceText.BayCountOne, DeviceText.BayCountMany);
        return present.Count == 0
            ? TextLookup.Format(DeviceText.DisksNonePresent, bays)
            : TextLookup.Format(DeviceText.DisksSummary, TextLookup.FormatCount(present.Count, DeviceText.DiskCountOne, DeviceText.DiskCountMany),
                bays, FormatSize(freeMb), FormatSize(totalMb));
    }

    // ------------------------------------------------------------------ Channels, schedules, motion

    /// <summary>The protocol the recorder uses to talk to a channel's camera.</summary>
    public static string Protocol(int protocol) => protocol switch
    {
        0 => "ONVIF",
        1 => "I8",
        21 => "I8H",
        22 => "RTSP",
        25 => "SLINK",
        _ => TextLookup.Format(DeviceText.TypeNumber, protocol)
    };

    /// <summary>The state of the tabs read channel by channel: how many read and how many not.</summary>
    public static string ChannelsRead(int channels, int failed) => failed == 0
        ? TextLookup.FormatCount(channels, DeviceText.ChannelCountOne, DeviceText.ChannelCountMany)
        : TextLookup.Format(DeviceText.ChannelsPartial,
            TextLookup.FormatCount(channels - failed, DeviceText.ChannelsReadOne, DeviceText.ChannelsReadMany),
            TextLookup.FormatCount(failed, DeviceText.ChannelsNotAvailableOne, DeviceText.ChannelsNotAvailableMany));

    /// <summary>The abbreviated days of the week, from Monday: read at every use, in the interface language.</summary>
    private static string[] DayNames =>
    [
        DeviceText.DayMonday, DeviceText.DayTuesday, DeviceText.DayWednesday, DeviceText.DayThursday,
        DeviceText.DayFriday, DeviceText.DaySaturday, DeviceText.DaySunday
    ];

    /// <summary>
    /// The time slots of a recording schedule: consecutive days with the same hours are
    /// grouped (e.g. "Mon–Sun 00:00–23:59").
    /// </summary>
    public static string Schedule(RecordPlanInfo plan)
    {
        if (plan.RecordMode == 0) return "—";
        if (plan.Schedule.Length == 0) return DeviceText.ValueNotAvailable;

        var perDay = plan.Schedule.Select(DaySlots).ToArray();
        var parts = new List<string>();
        int start = 0;
        for (int d = 1; d <= perDay.Length; d++)
        {
            if (d < perDay.Length && perDay[d] == perDay[start]) continue;
            var label = d - start == 1 ? DayName(start) : $"{DayName(start)}–{DayName(d - 1)}";
            parts.Add($"{label} {perDay[start]}");
            start = d;
        }
        return string.Join("  ·  ", parts);
    }

    private static string DaySlots(int[][] day)
    {
        var slots = day
            .Where(slot => slot.Length >= 4 && !(slot[0] == 0 && slot[1] == 0 && slot[2] == 0 && slot[3] == 0)) // empty slot
            .Select(slot => $"{slot[0]:00}:{slot[1]:00}–{slot[2]:00}:{slot[3]:00}")
            .ToList();
        return slots.Count == 0 ? DeviceText.NoTimeSlot : string.Join(", ", slots);
    }

    private static string DayName(int index)
    {
        var days = DayNames;
        return index >= 0 && index < days.Length ? days[index] : TextLookup.Format(DeviceText.DayNumber, index + 1);
    }

    /// <summary>The area watched by motion detection, from the grid of cells.</summary>
    public static string MotionArea(MotionDetectionParams motion)
    {
        var rows = motion.Grid.Length;
        var cols = rows > 0 ? motion.Grid[0].Length : 0;
        var total = motion.Grid.Sum(r => r.Length);
        var active = motion.Grid.Sum(r => r.Count(v => v));

        if (total == 0) return DeviceText.MotionGridNotAvailable;
        return active == total
            ? TextLookup.Format(DeviceText.MotionWholeImage, rows, cols)
            : TextLookup.Format(TextLookup.Plural(active, DeviceText.MotionCellsOne, DeviceText.MotionCellsMany), active, total, rows, cols, (double)active / total);
    }

    // ------------------------------------------------------------------ Sessions

    /// <summary>
    /// The sessions open on the recorder grouped by origin, the largest first:
    /// how many, with which users and the last login.
    /// </summary>
    public static List<(string Origin, int Count, string Users, string LastLogin)> SessionGroups(IEnumerable<OnlineUserInfo> sessions) =>
        sessions
            .GroupBy(u => u.IsLocal ? DeviceText.SessionOriginLocal : (string.IsNullOrWhiteSpace(u.LoginIp) ? "—" : u.LoginIp))
            .OrderByDescending(g => g.Count())
            .Select(g => (
                g.Key,
                g.Count(),
                string.Join(", ", g.Select(u => u.UserName).Distinct()),
                g.Select(u => u.LoginTime).Where(t => !string.IsNullOrWhiteSpace(t))
                    .OrderBy(t => t, StringComparer.Ordinal).LastOrDefault() ?? "—"))
            .ToList();
}
