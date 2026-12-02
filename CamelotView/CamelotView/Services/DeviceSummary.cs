using System.Globalization;
using CamelotView.Localization;

namespace CamelotView.Services;

/// <summary>
/// Le righe «voce: valore» della pagina Dispositivo, composte da ciò che il registratore dichiara.
/// Solo testo a partire dai dati già letti: niente rete e niente interfaccia, così si può provare.
/// </summary>
public static class DeviceSummary
{
    /// <summary>La scheda «Dispositivo». Le voci senza valore non compaiono.</summary>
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

        // L'accesso riporta un numero di ingressi d'allarme poco credibile (29 sul dispositivo di
        // riferimento): quando c'è, si preferisce il valore dei parametri del dispositivo
        var alarmIn = system is { AlarmInCount: > 0 } ? system.AlarmInCount : info.AlarmInCount;
        var alarmOut = system is { AlarmOutCount: > 0 } ? system.AlarmOutCount : info.AlarmOutCount;
        Add(DeviceText.RowAlarmInputsOutputs,
            TextLookup.Format(alarmIn == 1 ? DeviceText.AlarmInputOne : DeviceText.AlarmInputMany, alarmIn) + ", " +
            TextLookup.Format(alarmOut == 1 ? DeviceText.AlarmOutputOne : DeviceText.AlarmOutputMany, alarmOut));
        Add(DeviceText.RowLocalVideoOutput, system?.LocalResolution);
        Add(DeviceText.RowSmartAnalysis, info.SupportSmart ? DeviceText.SmartSupported : DeviceText.SmartNotSupported);
        Add(DeviceText.RowDeclaredIps, string.Join(", ", info.NvrIps));
        return rows;
    }

    /// <summary>La scheda «Rete e ora»: prima la rete, poi l'orologio. Ciò che non è stato letto manca.</summary>
    /// <param name="now">L'ora di questo PC, per dire di quanto si scosta l'orologio del dispositivo.</param>
    public static List<(string Label, string Value)> NetworkRows(NvrNetworkInfo? net, NvrTimeInfo? time, DateTime now)
    {
        var rows = new List<(string, string)>();
        if (net != null) AddNetwork(rows, net);
        if (time != null) AddTime(rows, time, now);
        return rows;
    }

    /// <summary>Cosa manca nella scheda «Rete e ora»; vuoto se è stato letto tutto.</summary>
    public static string NetworkStatus(NvrNetworkInfo? net, NvrTimeInfo? time) => (net, time) switch
    {
        (null, null) => DeviceText.NetworkDataNotAvailable,
        (null, _) => DeviceText.NetworkSettingsNotRead,
        (_, null) => DeviceText.DateTimeNotRead,
        _ => string.Empty
    };

    /// <summary>Differenza fra l'ora del dispositivo e quella del PC, se conta (da due minuti in su).</summary>
    public static string DescribeDrift(DateTime deviceTime, DateTime now)
    {
        var delta = deviceTime - now;
        var minutes = Math.Abs(delta.TotalMinutes);
        if (minutes < 2) return string.Empty;
        return minutes < 120
            ? "  " + TextLookup.Format(DeviceText.DriftMinutes, delta.TotalMinutes)
            : "  " + TextLookup.Format(DeviceText.DriftHours, delta.TotalHours);
    }

    /// <summary>«attivo» o «disattivo».</summary>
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

    // ------------------------------------------------------------------ Dischi

    /// <summary>Una dimensione data in MB, nell'unità più leggibile.</summary>
    public static string FormatSize(long megabytes)
    {
        if (megabytes <= 0) return "0 MB";
        if (megabytes >= 1024L * 1024) return $"{megabytes / 1024.0 / 1024.0:F2} TB";
        if (megabytes >= 1024) return $"{megabytes / 1024.0:F1} GB";
        return $"{megabytes} MB";
    }

    /// <summary>Lo spazio occupato di un disco, in MB (mai negativo).</summary>
    public static long UsedMb(DiskInfo disk) => Math.Max(0, disk.CapacityMb - disk.FreeMb);

    /// <summary>La riga di dettaglio di un alloggiamento: occupazione o «nessun disco».</summary>
    public static string DiskDetail(DiskInfo disk)
    {
        if (!disk.Present) return DeviceText.DiskSlotEmpty;
        var used = UsedMb(disk);
        return TextLookup.Format(DeviceText.DiskUsage, FormatSize(used), FormatSize(disk.CapacityMb), FormatSize(disk.FreeMb)) +
               (disk.CapacityMb > 0 ? " " + TextLookup.Format(DeviceText.DiskUsedPercent, (double)used / disk.CapacityMb) : "");
    }

    /// <summary>Lo stato di un alloggiamento, come lo codifica il firmware.</summary>
    public static string DiskState(DiskInfo disk) =>
        (disk.Present ? DescribeDiskStatus(disk.Status) : DeviceText.DiskAbsent) + (disk.Recording ? " · " + DeviceText.DiskRecording : "");

    private static string DescribeDiskStatus(int status) => status switch
    {
        0 => DeviceText.DiskNotInitialized,
        6 => DeviceText.DiskNormal,
        _ => TextLookup.Format(DeviceText.DiskStatusCode, status)
    };

    /// <summary>Il totale della scheda «Dischi» (almeno un alloggiamento).</summary>
    public static string DisksStatus(IReadOnlyCollection<DiskInfo> disks)
    {
        var present = disks.Where(d => d.Present).ToList();
        long totalMb = present.Sum(d => (long)d.CapacityMb);
        long freeMb = present.Sum(d => (long)d.FreeMb);
        return present.Count == 0
            ? TextLookup.Format(DeviceText.DisksNonePresent, disks.Count)
            : TextLookup.Format(DeviceText.DisksSummary, present.Count, disks.Count, FormatSize(freeMb), FormatSize(totalMb));
    }

    // ------------------------------------------------------------------ Canali, piani, movimento

    /// <summary>Il protocollo con cui il registratore parla con la telecamera di un canale.</summary>
    public static string Protocol(int protocol) => protocol switch
    {
        0 => "ONVIF",
        1 => "I8",
        21 => "I8H",
        22 => "RTSP",
        25 => "SLINK",
        _ => TextLookup.Format(DeviceText.TypeNumber, protocol)
    };

    /// <summary>Lo stato delle schede lette canale per canale: quanti letti e quanti no.</summary>
    public static string ChannelsRead(int channels, int failed) => failed == 0
        ? TextLookup.Format(DeviceText.ChannelsAll, channels)
        : TextLookup.Format(DeviceText.ChannelsPartial, channels - failed, failed);

    /// <summary>I giorni della settimana abbreviati, da lunedì: letti a ogni uso, nella lingua dell'interfaccia.</summary>
    private static string[] DayNames =>
    [
        DeviceText.DayMonday, DeviceText.DayTuesday, DeviceText.DayWednesday, DeviceText.DayThursday,
        DeviceText.DayFriday, DeviceText.DaySaturday, DeviceText.DaySunday
    ];

    /// <summary>
    /// Le fasce di un piano di registrazione: i giorni consecutivi con lo stesso orario vengono
    /// raggruppati (es. «Lun–Dom 00:00–23:59»).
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
            .Where(slot => slot.Length >= 4 && !(slot[0] == 0 && slot[1] == 0 && slot[2] == 0 && slot[3] == 0)) // fascia vuota
            .Select(slot => $"{slot[0]:00}:{slot[1]:00}–{slot[2]:00}:{slot[3]:00}")
            .ToList();
        return slots.Count == 0 ? DeviceText.NoTimeSlot : string.Join(", ", slots);
    }

    private static string DayName(int index)
    {
        var days = DayNames;
        return index >= 0 && index < days.Length ? days[index] : TextLookup.Format(DeviceText.DayNumber, index + 1);
    }

    /// <summary>L'area sorvegliata dal rilevamento di movimento, dalla griglia delle celle.</summary>
    public static string MotionArea(MotionDetectionParams motion)
    {
        var rows = motion.Grid.Length;
        var cols = rows > 0 ? motion.Grid[0].Length : 0;
        var total = motion.Grid.Sum(r => r.Length);
        var active = motion.Grid.Sum(r => r.Count(v => v));

        if (total == 0) return DeviceText.MotionGridNotAvailable;
        return active == total
            ? TextLookup.Format(DeviceText.MotionWholeImage, rows, cols)
            : TextLookup.Format(DeviceText.MotionCells, active, total, rows, cols, (double)active / total);
    }

    // ------------------------------------------------------------------ Sessioni

    /// <summary>
    /// Le sessioni aperte sul registratore raggruppate per origine, la più numerosa per prima:
    /// quante, con quali utenti e l'ultimo accesso.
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
