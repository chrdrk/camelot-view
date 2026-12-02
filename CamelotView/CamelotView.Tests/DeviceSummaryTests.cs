using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>The rows of the Device page, from hand-written data.</summary>
public class DeviceSummaryTests
{
    private static readonly DateTime Now = new(2025, 1, 2, 12, 0, 0);

    private static string Value(List<(string Label, string Value)> rows, string label) => rows.Single(r => r.Label == label).Value;

    [Fact]
    public void The_device_card_shows_only_the_entries_that_have_a_value()
    {
        var info = new NvrDeviceInfo { SerialNumber = "", ChannelCount = 16, HttpPort = 80, RtspPort = 554 };

        var rows = DeviceSummary.DeviceRows("192.0.2.10:80", info, system: null);

        Assert.Equal("192.0.2.10:80", Value(rows, "Indirizzo"));
        Assert.Equal("16", Value(rows, "Canali"));
        Assert.DoesNotContain(rows, r => r.Label is "Numero di serie" or "Nome dispositivo" or "Versione hardware" or "IP dichiarati");
        Assert.Contains("non dichiara la versione", Value(rows, "Compatibilità"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_alarm_inputs_are_taken_from_the_device_parameters_when_present()
    {
        var info = new NvrDeviceInfo { AlarmInCount = 29, AlarmOutCount = 1 };
        var system = new NvrSystemInfo { AlarmInCount = 4, AlarmOutCount = 0, SoftwareVersion = "1.2.2 2017-09-27", VersionDescription = "Official Version" };

        var rows = DeviceSummary.DeviceRows("192.0.2.10:80", info, system);

        Assert.Equal("4 ingressi, 1 uscita", Value(rows, "Ingressi/uscite allarme"));
        Assert.Equal("1.2.2 2017-09-27  Official Version", Value(rows, "Versione firmware"));
    }

    [Fact]
    public void The_network_card_says_how_the_address_is_configured()
    {
        var net = new NvrNetworkInfo
        {
            Interface = "eth0",
            Ip = "192.0.2.10",
            Netmask = "255.255.255.0",
            Dhcp = false,
            AutoDns = false,
            Dns1 = "192.0.2.1",
            HttpPort = 80,
            RtspPort = 554,
            OnvifPort = 8082,
            UpnpEnabled = true
        };

        var rows = DeviceSummary.NetworkRows(net, time: null, Now);

        Assert.Equal("192.0.2.10 / 255.255.255.0  (statico)", Value(rows, "Indirizzo IP"));
        Assert.Equal("—", Value(rows, "Gateway"));
        Assert.Equal("manuale — 192.0.2.1", Value(rows, "DNS"));
        Assert.EndsWith("· ONVIF 8082", Value(rows, "Porte del dispositivo"), StringComparison.Ordinal);
        Assert.Equal("UPnP attivo · PPPoE disattivo", Value(rows, "UPnP / PPPoE"));
        Assert.DoesNotContain(rows, r => r.Label is "DDNS" or "E-mail" or "NTP");     // not read: they do not appear
    }

    [Fact]
    public void DDNS_and_email_appear_only_if_read()
    {
        var net = new NvrNetworkInfo { DdnsRead = true, DdnsEnabled = true, DdnsServer = "ddns.example.com", DdnsDomain = "casa", EmailRead = true };

        var rows = DeviceSummary.NetworkRows(net, null, Now);

        Assert.Equal("attivo — ddns.example.com, dominio casa", Value(rows, "DDNS"));
        Assert.Equal("non configurata", Value(rows, "E-mail"));
    }

    [Fact]
    public void The_device_clock_is_compared_with_the_PC_clock()
    {
        var time = new NvrTimeInfo { DeviceTime = Now.AddMinutes(-7), NtpEnabled = true, NtpServer = "", TimeZoneType = 3 };

        var rows = DeviceSummary.NetworkRows(null, time, Now);

        Assert.Contains("-7 min rispetto al PC", Value(rows, "Ora del dispositivo"), StringComparison.Ordinal);
        Assert.Equal("attivo — server non impostato", Value(rows, "NTP"));
        Assert.Equal("tipo 3", Value(rows, "Fuso orario"));
        Assert.DoesNotContain(rows, r => r.Label == "Ora legale");
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "")]                              // under two minutes nothing is said
    [InlineData(-90, "  (-90 min rispetto al PC)")]
    [InlineData(45, "  (+45 min rispetto al PC)")]
    public void The_clock_drift_is_mentioned_only_if_it_matters(int minutes, string expected)
    {
        Assert.Equal(expected, DeviceSummary.DescribeDrift(Now.AddMinutes(minutes), Now));
    }

    [Fact]
    public void A_drift_of_hours_is_given_in_hours()
    {
        Assert.Contains("h rispetto al PC", DeviceSummary.DescribeDrift(Now.AddHours(3), Now), StringComparison.Ordinal);
    }

    [Fact]
    public void The_card_status_says_what_is_missing()
    {
        var net = new NvrNetworkInfo();
        var time = new NvrTimeInfo();

        Assert.Equal(string.Empty, DeviceSummary.NetworkStatus(net, time));
        Assert.Equal("Dati di rete non disponibili", DeviceSummary.NetworkStatus(null, null));
        Assert.Equal("Parametri di rete non letti", DeviceSummary.NetworkStatus(null, time));
        Assert.Equal("Data/ora non lette", DeviceSummary.NetworkStatus(net, null));
    }

    [Theory]
    [InlineData(0, "0 MB")]
    [InlineData(-5, "0 MB")]
    [InlineData(512, "512 MB")]
    public void Small_sizes_stay_in_MB(long megabytes, string expected)
    {
        Assert.Equal(expected, DeviceSummary.FormatSize(megabytes));
    }

    [Fact]
    public void Large_sizes_move_to_GB_and_TB()
    {
        Assert.EndsWith(" GB", DeviceSummary.FormatSize(2048), StringComparison.Ordinal);
        Assert.EndsWith(" TB", DeviceSummary.FormatSize(3L * 1024 * 1024), StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_bay_and_a_disk_that_records()
    {
        var empty = new DiskInfo { Present = false };
        var recording = new DiskInfo { Present = true, CapacityMb = 1000, FreeMb = 1200, Status = 6, Recording = true };

        Assert.Equal(("nessun disco nello slot", "assente"), (DeviceSummary.DiskDetail(empty), DeviceSummary.DiskState(empty)));
        Assert.Equal("normale · in registrazione", DeviceSummary.DiskState(recording));
        Assert.Equal(0, DeviceSummary.UsedMb(recording));                 // more free space than capacity: nothing negative
        Assert.Equal("1 alloggiamenti, nessun disco presente", DeviceSummary.DisksStatus([empty]));
        Assert.StartsWith("1 disco/i su 2 alloggiamenti — ", DeviceSummary.DisksStatus([empty, recording]), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(21, "I8H")]
    [InlineData(0, "ONVIF")]
    [InlineData(99, "tipo 99")]
    public void The_camera_protocol_has_a_name(int protocol, string expected)
    {
        Assert.Equal(expected, DeviceSummary.Protocol(protocol));
    }

    [Fact]
    public void The_per_channel_reads_say_how_many_failed()
    {
        Assert.Equal("9 canali", DeviceSummary.ChannelsRead(9, 0));
        Assert.Equal("7 canali letti, 2 non disponibili", DeviceSummary.ChannelsRead(9, 2));
    }

    private static int[][] Day(params int[][] slots) => slots;

    [Fact]
    public void The_slots_of_equal_consecutive_days_are_grouped()
    {
        var always = Day([0, 0, 23, 59], [0, 0, 0, 0]);
        var office = Day([8, 0, 18, 30]);
        var none = Day([0, 0, 0, 0]);
        var plan = new RecordPlanInfo { RecordMode = 1, Schedule = [office, office, office, office, office, none, always] };

        Assert.Equal("Lun–Ven 08:00–18:30  ·  Sab nessuna fascia  ·  Dom 00:00–23:59", DeviceSummary.Schedule(plan));
        Assert.Equal("—", DeviceSummary.Schedule(new RecordPlanInfo { RecordMode = 0, Schedule = [office] }));
        Assert.Equal("non disponibile", DeviceSummary.Schedule(new RecordPlanInfo { RecordMode = 1 }));
        Assert.Equal("Lun–Dom nessuna fascia  ·  g8 08:00–18:30",
            DeviceSummary.Schedule(new RecordPlanInfo { RecordMode = 1, Schedule = [none, none, none, none, none, none, none, office] }));
    }

    [Fact]
    public void The_motion_area_from_the_grid()
    {
        Assert.Equal("griglia non disponibile", DeviceSummary.MotionArea(new MotionDetectionParams()));
        Assert.Equal("tutta l'immagine (2×2 celle)", DeviceSummary.MotionArea(new MotionDetectionParams { Grid = [[true, true], [true, true]] }));
        Assert.StartsWith("3 celle su 4 (2×2, ", DeviceSummary.MotionArea(new MotionDetectionParams { Grid = [[true, true], [true, false]] }), StringComparison.Ordinal);
    }

    [Fact]
    public void Sessions_are_grouped_by_origin_the_largest_on_top()
    {
        var groups = DeviceSummary.SessionGroups(
        [
            new OnlineUserInfo { UserName = "admin", IsLocal = true },
            new OnlineUserInfo { UserName = "admin", LoginIp = "192.0.2.50", LoginTime = "2025-01-02 11:00:00" },
            new OnlineUserInfo { UserName = "ospite", LoginIp = "192.0.2.50", LoginTime = "2025-01-02 11:30:00" },
            new OnlineUserInfo { UserName = "admin", LoginIp = " " },
        ]);

        Assert.Equal(("192.0.2.50", 2, "admin, ospite", "2025-01-02 11:30:00"), groups[0]);
        Assert.Contains(("Locale (davanti all'NVR)", 1, "admin", "—"), groups);
        Assert.Contains(("—", 1, "admin", "—"), groups);
    }
}
