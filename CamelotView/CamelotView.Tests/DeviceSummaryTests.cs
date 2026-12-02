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

        Assert.Equal("192.0.2.10:80", Value(rows, "Address"));
        Assert.Equal("16", Value(rows, "Channels"));
        Assert.DoesNotContain(rows, r => r.Label is "Serial number" or "Device name" or "Hardware version" or "Declared IPs");
        Assert.Contains("does not declare its firmware version", Value(rows, "Compatibility"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_alarm_inputs_are_taken_from_the_device_parameters_when_present()
    {
        var info = new NvrDeviceInfo { AlarmInCount = 29, AlarmOutCount = 1 };
        var system = new NvrSystemInfo { AlarmInCount = 4, AlarmOutCount = 0, SoftwareVersion = "1.2.2 2017-09-27", VersionDescription = "Official Version" };

        var rows = DeviceSummary.DeviceRows("192.0.2.10:80", info, system);

        Assert.Equal("4 inputs, 1 output", Value(rows, "Alarm inputs/outputs"));
        Assert.Equal("1.2.2 2017-09-27  Official Version", Value(rows, "Firmware version"));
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

        Assert.Equal("192.0.2.10 / 255.255.255.0  (static)", Value(rows, "IP address"));
        Assert.Equal("—", Value(rows, "Gateway"));
        Assert.Equal("manual — 192.0.2.1", Value(rows, "DNS"));
        Assert.EndsWith("· ONVIF 8082", Value(rows, "Device ports"), StringComparison.Ordinal);
        Assert.Equal("UPnP enabled · PPPoE disabled", Value(rows, "UPnP / PPPoE"));
        Assert.DoesNotContain(rows, r => r.Label is "DDNS" or "Email" or "NTP");     // not read: they do not appear
    }

    [Fact]
    public void DDNS_and_email_appear_only_if_read()
    {
        var net = new NvrNetworkInfo { DdnsRead = true, DdnsEnabled = true, DdnsServer = "ddns.example.com", DdnsDomain = "casa", EmailRead = true };

        var rows = DeviceSummary.NetworkRows(net, null, Now);

        Assert.Equal("enabled — ddns.example.com, domain casa", Value(rows, "DDNS"));
        Assert.Equal("not configured", Value(rows, "Email"));
    }

    [Fact]
    public void The_device_clock_is_compared_with_the_PC_clock()
    {
        var time = new NvrTimeInfo { DeviceTime = Now.AddMinutes(-7), NtpEnabled = true, NtpServer = "", TimeZoneType = 3 };

        var rows = DeviceSummary.NetworkRows(null, time, Now);

        Assert.Contains("-7 min compared to the PC", Value(rows, "Device time"), StringComparison.Ordinal);
        Assert.Equal("enabled — server not set", Value(rows, "NTP"));
        Assert.Equal("type 3", Value(rows, "Time zone"));
        Assert.DoesNotContain(rows, r => r.Label == "Daylight saving time");
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "")]                              // under two minutes nothing is said
    [InlineData(-90, "  (-90 min compared to the PC)")]
    [InlineData(45, "  (+45 min compared to the PC)")]
    public void The_clock_drift_is_mentioned_only_if_it_matters(int minutes, string expected)
    {
        Assert.Equal(expected, DeviceSummary.DescribeDrift(Now.AddMinutes(minutes), Now));
    }

    [Fact]
    public void A_drift_of_hours_is_given_in_hours()
    {
        Assert.Contains("h compared to the PC", DeviceSummary.DescribeDrift(Now.AddHours(3), Now), StringComparison.Ordinal);
    }

    [Fact]
    public void The_card_status_says_what_is_missing()
    {
        var net = new NvrNetworkInfo();
        var time = new NvrTimeInfo();

        Assert.Equal(string.Empty, DeviceSummary.NetworkStatus(net, time));
        Assert.Equal("Network data not available", DeviceSummary.NetworkStatus(null, null));
        Assert.Equal("Network settings not read", DeviceSummary.NetworkStatus(null, time));
        Assert.Equal("Date/time not read", DeviceSummary.NetworkStatus(net, null));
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

        Assert.Equal(("no disk in the slot", "empty"), (DeviceSummary.DiskDetail(empty), DeviceSummary.DiskState(empty)));
        Assert.Equal("normal · recording", DeviceSummary.DiskState(recording));
        Assert.Equal(0, DeviceSummary.UsedMb(recording));                 // more free space than capacity: nothing negative
        Assert.Equal("1 bays, no disk present", DeviceSummary.DisksStatus([empty]));
        Assert.StartsWith("1 disk(s) in 2 bays — ", DeviceSummary.DisksStatus([empty, recording]), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(21, "I8H")]
    [InlineData(0, "ONVIF")]
    [InlineData(99, "type 99")]
    public void The_camera_protocol_has_a_name(int protocol, string expected)
    {
        Assert.Equal(expected, DeviceSummary.Protocol(protocol));
    }

    [Fact]
    public void The_per_channel_reads_say_how_many_failed()
    {
        Assert.Equal("9 channels", DeviceSummary.ChannelsRead(9, 0));
        Assert.Equal("7 channels read, 2 not available", DeviceSummary.ChannelsRead(9, 2));
    }

    private static int[][] Day(params int[][] slots) => slots;

    [Fact]
    public void The_slots_of_equal_consecutive_days_are_grouped()
    {
        var always = Day([0, 0, 23, 59], [0, 0, 0, 0]);
        var office = Day([8, 0, 18, 30]);
        var none = Day([0, 0, 0, 0]);
        var plan = new RecordPlanInfo { RecordMode = 1, Schedule = [office, office, office, office, office, none, always] };

        Assert.Equal("Mon–Fri 08:00–18:30  ·  Sat no time slot  ·  Sun 00:00–23:59", DeviceSummary.Schedule(plan));
        Assert.Equal("—", DeviceSummary.Schedule(new RecordPlanInfo { RecordMode = 0, Schedule = [office] }));
        Assert.Equal("not available", DeviceSummary.Schedule(new RecordPlanInfo { RecordMode = 1 }));
        Assert.Equal("Mon–Sun no time slot  ·  d8 08:00–18:30",
            DeviceSummary.Schedule(new RecordPlanInfo { RecordMode = 1, Schedule = [none, none, none, none, none, none, none, office] }));
    }

    [Fact]
    public void The_motion_area_from_the_grid()
    {
        Assert.Equal("grid not available", DeviceSummary.MotionArea(new MotionDetectionParams()));
        Assert.Equal("whole image (2×2 cells)", DeviceSummary.MotionArea(new MotionDetectionParams { Grid = [[true, true], [true, true]] }));
        Assert.StartsWith("3 of 4 cells (2×2, ", DeviceSummary.MotionArea(new MotionDetectionParams { Grid = [[true, true], [true, false]] }), StringComparison.Ordinal);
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
        Assert.Contains(("Local (at the NVR)", 1, "admin", "—"), groups);
        Assert.Contains(("—", 1, "admin", "—"), groups);
    }
}
