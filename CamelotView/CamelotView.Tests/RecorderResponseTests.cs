using System.Text.Json;
using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>HTTP Digest authentication, checked against the example of the specification (RFC 2617, §3.5).</summary>
public class HttpDigestTests
{
    private const string Challenge =
        "Digest realm=\"testrealm@host.com\", qop=\"auth,auth-int\", nonce=\"dcd98b7102dd2f0e8b11d0f600bfb0c093\", opaque=\"5ccc069c403ebaf9f0171e9517f40e41\"";

    [Fact]
    public void The_response_is_the_one_of_the_specification_example()
    {
        var digest = new HttpDigest();
        digest.ReadChallenge(Challenge);

        var header = digest.BuildHeader("Mufasa", "Circle Of Life", "GET", "/dir/index.html", clientNonce: "0a4f113b");

        Assert.Contains("response=\"6629fae49393a05397450978507c4ef1\"", header, StringComparison.Ordinal);
        Assert.Contains("username=\"Mufasa\"", header, StringComparison.Ordinal);
        Assert.Contains("nc=00000001", header, StringComparison.Ordinal);
        Assert.Contains("qop=auth", header, StringComparison.Ordinal);                 // the first form offered
        Assert.Contains("opaque=\"5ccc069c403ebaf9f0171e9517f40e41\"", header, StringComparison.Ordinal);
        Assert.DoesNotContain("Circle Of Life", header, StringComparison.Ordinal);    // the password does not travel
    }

    [Fact]
    public void The_request_counter_advances_and_restarts_on_a_new_challenge()
    {
        var digest = new HttpDigest();
        digest.ReadChallenge(Challenge);

        Assert.Contains("nc=00000001", digest.BuildHeader("u", "p", "POST", "/a"), StringComparison.Ordinal);
        Assert.Contains("nc=00000002", digest.BuildHeader("u", "p", "POST", "/a"), StringComparison.Ordinal);

        digest.ReadChallenge(Challenge);
        Assert.Contains("nc=00000001", digest.BuildHeader("u", "p", "POST", "/a"), StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_challenge_there_is_nothing_to_answer()
    {
        var digest = new HttpDigest();

        Assert.False(digest.HasChallenge);
        Assert.Equal(string.Empty, digest.BuildHeader("u", "p", "POST", "/a"));
    }

    [Fact]
    public void A_challenge_without_qop_uses_the_simple_form()
    {
        var digest = new HttpDigest();
        digest.ReadChallenge("Digest realm=\"r\", nonce=\"n\"");

        var header = digest.BuildHeader("u", "p", "GET", "/x");

        Assert.DoesNotContain("qop=", header, StringComparison.Ordinal);
        Assert.DoesNotContain("cnonce=", header, StringComparison.Ordinal);
        // MD5(MD5("u:r:p"):n:MD5("GET:/x"))
        Assert.Contains("response=\"", header, StringComparison.Ordinal);
    }
}

/// <summary>The recorder's channels from the two responses that describe them. Hand-written JSON.</summary>
public class NvrChannelsTests
{
    private static List<ChannelInfo> Channels(int count) =>
        Enumerable.Range(1, count).Select(i => new ChannelInfo { Channel = i, Name = $"Camera {i}" }).ToList();

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void The_names_are_taken_in_channel_order()
    {
        var channels = Channels(3);

        NvrChannels.ApplyNames(Json("""{"Channels": [["Ingresso", 1, 0], ["  Cortile  ", 0], [""]]}"""), channels);

        Assert.Equal(["Ingresso", "Cortile", "Camera 3"], channels.Select(c => c.Name));   // an empty name leaves the one already there
    }

    [Fact]
    public void A_list_longer_than_the_channels_or_of_odd_shape_does_no_harm()
    {
        var channels = Channels(2);

        NvrChannels.ApplyNames(Json("""{"Channels": [["A"], 7, ["C"], ["D"]]}"""), channels);
        NvrChannels.ApplyNames(Json("""{"Channels": "non è una lista"}"""), channels);
        NvrChannels.ApplyNames(Json("""{}"""), channels);

        Assert.Equal(["A", "Camera 2"], channels.Select(c => c.Name));
    }

    [Fact]
    public void The_bound_cameras_tell_which_channels_are_in_use()
    {
        var channels = Channels(4);

        bool known = NvrChannels.ApplyBindings(Json("""
            {"NetChannelList": [
                {"IP": "192.0.2.11", "VideoPort": 554, "ProtocolType": 21, "Mac": "x"},
                {"IP": "", "VideoPort": 0, "ProtocolType": 0},
                {"IP": "192.0.2.13"}
            ]}
            """), channels);

        Assert.True(known);
        Assert.Equal([true, false, true, false], channels.Select(c => c.HasIpc));       // the fourth is past the list
        Assert.Equal("192.0.2.11", channels[0].IpcIp);
        Assert.Equal((554, 21), (channels[0].IpcPort, channels[0].IpcProtocol));
        Assert.Null(channels[1].IpcIp);
        Assert.Equal(0, channels[2].IpcPort);                                            // missing field: zero, not an error
    }

    [Fact]
    public void Without_the_list_it_is_unknown_which_channels_are_in_use_and_nothing_is_touched()
    {
        var channels = Channels(2);

        Assert.False(NvrChannels.ApplyBindings(Json("""{"Altro": 1}"""), channels));
        Assert.All(channels, c => Assert.True(c.HasIpc));        // as they were
    }
}

/// <summary>The recorded intervals from the search response. Hand-written JSON, in the observed shape.</summary>
public class NvrRecordingsTests
{
    private static readonly DateOnly Day = new(2025, 1, 2);

    private static List<RecordingSegment> Parse(string json, IReadOnlyDictionary<int, string>? names = null)
    {
        var result = new List<RecordingSegment>();
        NvrRecordings.AddSegments(JsonDocument.Parse(json).RootElement, Day, names, result);
        return result;
    }

    [Fact]
    public void The_intervals_are_read_with_the_channel_starting_from_one()
    {
        var segments = Parse("""
            {"data": {"search_result": [
                {"ch": 0, "data": [[1, 3600, 7200, 255], [2, 36000, 36060, 255]]},
                {"ch": 4, "data": [[1, 0, 86400, 255]]}
            ]}}
            """, new Dictionary<int, string> { [1] = "Ingresso" });

        Assert.Equal(3, segments.Count);
        Assert.Equal((1, "Ingresso", TimeSpan.FromHours(1), TimeSpan.FromHours(2)), (segments[0].Channel, segments[0].ChannelName, segments[0].Start, segments[0].End));
        Assert.Equal(RecordingType.Motion, segments[1].Type);
        Assert.Equal(Day, segments[1].Date);
        Assert.Equal((5, "CH5"), (segments[2].Channel, segments[2].ChannelName));       // no known name: CH and number
        Assert.Equal(new TimeSpan(23, 59, 59), segments[2].End);                          // the end does not leave the day
    }

    [Fact]
    public void No_recording_and_impossible_intervals_are_skipped()
    {
        var segments = Parse("""
            {"data": {"search_result": [
                {"ch": 1, "data": [[0, 0, 0, 0], [1, 500, 100, 255], [1, 100, 200, 255]]}
            ]}}
            """);

        var only = Assert.Single(segments);
        Assert.Equal((2, TimeSpan.FromSeconds(100)), (only.Channel, only.Start));
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"data": 5}""")]
    [InlineData("""{"data": {"search_result": "niente"}}""")]
    [InlineData("""{"data": {"search_result": [7, {"data": [[1, 0, 10]]}, {"ch": "x", "data": [[1, 0, 10]]}, {"ch": 2}]}}""")]
    [InlineData("""{"data": {"search_result": [{"ch": 2, "data": [5, [1, 2], ["a", 0, 10], [1, 0.5, 10]]}]}}""")]
    public void A_response_of_unexpected_shape_gives_neither_errors_nor_intervals(string json)
    {
        Assert.Empty(Parse(json));
    }
}

/// <summary>The recorder's network parameters from the responses of the Device page.</summary>
public class NvrNetworkTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    [Theory]
    [InlineData("""{"NetInterfaceCap": [[0, "eth1", 1]]}""", "eth1")]
    [InlineData("""{"NetInterfaceCap": []}""", "eth0")]
    [InlineData("""{"NetInterfaceCap": [[0]]}""", "eth0")]
    [InlineData("""{"NetInterfaceCap": [[0, 7]]}""", "eth0")]
    [InlineData("""{}""", "eth0")]
    public void The_network_interface_name_has_a_fallback(string json, string expected)
    {
        Assert.Equal(expected, NvrDeviceReader.InterfaceName(Json(json)));
    }

    [Fact]
    public void The_network_parameters_are_read_and_missing_fields_stay_empty()
    {
        var net = NvrDeviceReader.ReadNetwork(Json("""
            {"DVRIP": "192.0.2.10", "DVRIPMask": "255.255.255.0", "UseDhcp": 1, "HttpPortNo": 80, "RtspPort": 554, "wOnvifPort": 8082}
            """), "eth0");

        Assert.Equal(("eth0", "192.0.2.10", "255.255.255.0"), (net.Interface, net.Ip, net.Netmask));
        Assert.True(net.Dhcp);
        Assert.Equal((80, 554, 8082), (net.HttpPort, net.RtspPort, net.OnvifPort));
        Assert.Equal(string.Empty, net.Gateway);
        Assert.False(net.UpnpEnabled);
    }

    [Fact]
    public void Email_sending_counts_as_enabled_if_there_is_a_server()
    {
        var with = new NvrNetworkInfo();
        var without = new NvrNetworkInfo();

        NvrDeviceReader.ApplyEmail(with, Json("""{"SmtpServer": "smtp.example.com", "SmtpPort": 587, "EnableSSL": 1, "RecvArray": [{"RecvAddress": "a@example.com"}, {"RecvAddress": ""}, 5]}"""));
        NvrDeviceReader.ApplyEmail(without, Json("""{"SmtpServer": ""}"""));

        Assert.True(with.EmailRead && with.EmailEnabled && with.EmailSsl);
        Assert.Equal(587, with.SmtpPort);
        Assert.Equal(["a@example.com"], with.EmailRecipients);
        Assert.True(without.EmailRead);
        Assert.False(without.EmailEnabled);
    }

    [Fact]
    public void The_DDNS_service()
    {
        var net = new NvrNetworkInfo();

        NvrDeviceReader.ApplyDdns(net, Json("""{"EnableDDNS": 1, "ServerName": "ddns.example.com", "DomainName": "casa", "UserName": "u", "Password": "non letta"}"""));

        Assert.True(net.DdnsRead && net.DdnsEnabled);
        Assert.Equal(("ddns.example.com", "casa", "u"), (net.DdnsServer, net.DdnsDomain, net.DdnsUser));
    }
}
