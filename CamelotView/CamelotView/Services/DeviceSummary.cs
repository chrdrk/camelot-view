using System.Globalization;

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

        Add("Indirizzo", address);
        Add("Nome dispositivo", system?.DeviceName);
        Add("Tipo", $"{info.DeviceType} (DVRType {info.DvrType})");
        Add("Numero di serie", info.SerialNumber);
        Add("Versione firmware", string.Join("  ", new[] { system?.SoftwareVersion, system?.VersionDescription }
            .Where(s => !string.IsNullOrWhiteSpace(s))));
        Add("Compatibilità", FirmwareCompatibility.ForRecorder(system?.SoftwareVersion).Message);
        Add("Versione hardware", system?.HardwareVersion);
        Add("Canali", info.ChannelCount.ToString(CultureInfo.InvariantCulture));
        Add("Porte", $"HTTP {info.HttpPort} · RTSP {info.RtspPort} · RTMP {info.RtmpPort} · DVR {info.DvrPort}");

        // L'accesso riporta un numero di ingressi d'allarme poco credibile (29 sul dispositivo di
        // riferimento): quando c'è, si preferisce il valore dei parametri del dispositivo
        var alarmIn = system is { AlarmInCount: > 0 } ? system.AlarmInCount : info.AlarmInCount;
        var alarmOut = system is { AlarmOutCount: > 0 } ? system.AlarmOutCount : info.AlarmOutCount;
        Add("Ingressi/uscite allarme",
            $"{alarmIn} {(alarmIn == 1 ? "ingresso" : "ingressi")}, {alarmOut} {(alarmOut == 1 ? "uscita" : "uscite")}");
        Add("Uscita video locale", system?.LocalResolution);
        Add("Analisi smart", info.SupportSmart ? "supportata" : "non supportata");
        Add("IP dichiarati", string.Join(", ", info.NvrIps));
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
        (null, null) => "Dati di rete non disponibili",
        (null, _) => "Parametri di rete non letti",
        (_, null) => "Data/ora non lette",
        _ => string.Empty
    };

    /// <summary>Differenza fra l'ora del dispositivo e quella del PC, se conta (da due minuti in su).</summary>
    public static string DescribeDrift(DateTime deviceTime, DateTime now)
    {
        var delta = deviceTime - now;
        var minutes = Math.Abs(delta.TotalMinutes);
        if (minutes < 2) return string.Empty;
        return minutes < 120
            ? string.Create(CultureInfo.CurrentCulture, $"  ({delta.TotalMinutes:+0;-0} min rispetto al PC)")
            : string.Create(CultureInfo.CurrentCulture, $"  ({delta.TotalHours:+0.0;-0.0} h rispetto al PC)");
    }

    private static void AddNetwork(List<(string, string)> rows, NvrNetworkInfo net)
    {
        rows.Add(("Interfaccia", net.Interface));
        rows.Add(("Indirizzo IP", $"{net.Ip} / {net.Netmask}" + (net.Dhcp ? "  (DHCP)" : "  (statico)")));
        rows.Add(("Gateway", string.IsNullOrWhiteSpace(net.Gateway) ? "—" : net.Gateway));
        rows.Add(("DNS", (net.AutoDns ? "automatico — " : "manuale — ") +
                         string.Join(", ", new[] { net.Dns1, net.Dns2 }.Where(s => !string.IsNullOrWhiteSpace(s)).DefaultIfEmpty("nessuno"))));
        rows.Add(("MAC", net.Mac));
        rows.Add(("Porte del dispositivo",
            $"HTTP {net.HttpPort} · HTTPS {net.HttpsPort} · RTSP {net.RtspPort} · RTMP {net.RtmpPort} · DVR {net.DvrPort}" +
            (net.OnvifPort > 0 ? $" · ONVIF {net.OnvifPort}" : "")));
        rows.Add(("UPnP / PPPoE", $"{(net.UpnpEnabled ? "UPnP attivo" : "UPnP disattivo")} · {(net.PppoeEnabled ? "PPPoE attivo" : "PPPoE disattivo")}"));

        if (net.DdnsRead) rows.Add(("DDNS", DescribeDdns(net)));
        if (net.EmailRead) rows.Add(("E-mail", DescribeEmail(net)));
    }

    private static string DescribeDdns(NvrNetworkInfo net) => net.DdnsEnabled
        ? $"attivo — {net.DdnsServer}" +
          (string.IsNullOrWhiteSpace(net.DdnsDomain) ? "" : $", dominio {net.DdnsDomain}") +
          (string.IsNullOrWhiteSpace(net.DdnsUser) ? "" : $", utente {net.DdnsUser}")
        : $"disattivo (servizio impostato: {net.DdnsServer})";

    private static string DescribeEmail(NvrNetworkInfo net) => net.EmailEnabled
        ? $"configurata — SMTP {net.SmtpServer}:{net.SmtpPort}{(net.EmailSsl ? " (SSL)" : "")}" +
          (string.IsNullOrWhiteSpace(net.EmailSender) ? "" : $", mittente {net.EmailSender}") +
          (net.EmailRecipients.Count > 0 ? $", destinatari: {string.Join(", ", net.EmailRecipients)}" : "")
        : "non configurata";

    private static void AddTime(List<(string, string)> rows, NvrTimeInfo time, DateTime now)
    {
        rows.Add(("Ora del dispositivo", time.DeviceTime.HasValue
            ? time.DeviceTime.Value.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.CurrentCulture) + DescribeDrift(time.DeviceTime.Value, now)
            : "non disponibile"));
        rows.Add(("Fuso orario", string.IsNullOrWhiteSpace(time.TimeZoneDescription)
            ? $"tipo {time.TimeZoneType}"
            : time.TimeZoneDescription + (time.BiasEnabled ? $"  (scostamento {time.TimeOffsetMinutes} min)" : "")));
        rows.Add(("NTP", time.NtpEnabled
            ? $"attivo — server {(string.IsNullOrWhiteSpace(time.NtpServer) ? "non impostato" : time.NtpServer)}" +
              (time.NtpIntervalHours > 0 ? $", ogni {time.NtpIntervalHours} h" : "")
            : "disattivo"));
        if (time.DstRead)
            rows.Add(("Ora legale", time.DstEnabled ? $"attiva (+{time.DstBiasMinutes} min)" : "disattiva"));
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
        if (!disk.Present) return "nessun disco nello slot";
        var used = UsedMb(disk);
        return $"{FormatSize(used)} usati su {FormatSize(disk.CapacityMb)} — {FormatSize(disk.FreeMb)} liberi" +
               (disk.CapacityMb > 0 ? $" ({(double)used / disk.CapacityMb:P0} occupato)" : "");
    }

    /// <summary>Lo stato di un alloggiamento, come lo codifica il firmware.</summary>
    public static string DiskState(DiskInfo disk) =>
        (disk.Present ? DescribeDiskStatus(disk.Status) : "assente") + (disk.Recording ? " · in registrazione" : "");

    private static string DescribeDiskStatus(int status) => status switch
    {
        0 => "non inizializzato",
        6 => "normale",
        _ => $"stato {status}"
    };

    /// <summary>Il totale della scheda «Dischi» (almeno un alloggiamento).</summary>
    public static string DisksStatus(IReadOnlyCollection<DiskInfo> disks)
    {
        var present = disks.Where(d => d.Present).ToList();
        long totalMb = present.Sum(d => (long)d.CapacityMb);
        long freeMb = present.Sum(d => (long)d.FreeMb);
        return present.Count == 0
            ? $"{disks.Count} alloggiamenti, nessun disco presente"
            : $"{present.Count} disco/i su {disks.Count} alloggiamenti — {FormatSize(freeMb)} liberi su {FormatSize(totalMb)}";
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
        _ => $"tipo {protocol}"
    };

    /// <summary>Lo stato delle schede lette canale per canale: quanti letti e quanti no.</summary>
    public static string ChannelsRead(int channels, int failed) => failed == 0
        ? $"{channels} canali"
        : $"{channels - failed} canali letti, {failed} non disponibili";

    private static readonly string[] DayNames = ["Lun", "Mar", "Mer", "Gio", "Ven", "Sab", "Dom"];

    /// <summary>
    /// Le fasce di un piano di registrazione: i giorni consecutivi con lo stesso orario vengono
    /// raggruppati (es. «Lun–Dom 00:00–23:59»).
    /// </summary>
    public static string Schedule(RecordPlanInfo plan)
    {
        if (plan.RecordMode == 0) return "—";
        if (plan.Schedule.Length == 0) return "non disponibile";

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
        return slots.Count == 0 ? "nessuna fascia" : string.Join(", ", slots);
    }

    private static string DayName(int index) =>
        index >= 0 && index < DayNames.Length ? DayNames[index] : $"g{index + 1}";

    /// <summary>L'area sorvegliata dal rilevamento di movimento, dalla griglia delle celle.</summary>
    public static string MotionArea(MotionDetectionParams motion)
    {
        var rows = motion.Grid.Length;
        var cols = rows > 0 ? motion.Grid[0].Length : 0;
        var total = motion.Grid.Sum(r => r.Length);
        var active = motion.Grid.Sum(r => r.Count(v => v));

        if (total == 0) return "griglia non disponibile";
        return active == total
            ? $"tutta l'immagine ({rows}×{cols} celle)"
            : $"{active} celle su {total} ({rows}×{cols}, {(double)active / total:P0})";
    }

    // ------------------------------------------------------------------ Sessioni

    /// <summary>
    /// Le sessioni aperte sul registratore raggruppate per origine, la più numerosa per prima:
    /// quante, con quali utenti e l'ultimo accesso.
    /// </summary>
    public static List<(string Origin, int Count, string Users, string LastLogin)> SessionGroups(IEnumerable<OnlineUserInfo> sessions) =>
        sessions
            .GroupBy(u => u.IsLocal ? "Locale (davanti all'NVR)" : (string.IsNullOrWhiteSpace(u.LoginIp) ? "—" : u.LoginIp))
            .OrderByDescending(g => g.Count())
            .Select(g => (
                g.Key,
                g.Count(),
                string.Join(", ", g.Select(u => u.UserName).Distinct()),
                g.Select(u => u.LoginTime).Where(t => !string.IsNullOrWhiteSpace(t))
                    .OrderBy(t => t, StringComparer.Ordinal).LastOrDefault() ?? "—"))
            .ToList();
}
