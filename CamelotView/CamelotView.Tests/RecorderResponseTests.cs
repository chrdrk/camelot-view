using System.Text.Json;
using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>L'autenticazione HTTP Digest, verificata sull'esempio della specifica (RFC 2617, §3.5).</summary>
public class HttpDigestTests
{
    private const string Challenge =
        "Digest realm=\"testrealm@host.com\", qop=\"auth,auth-int\", nonce=\"dcd98b7102dd2f0e8b11d0f600bfb0c093\", opaque=\"5ccc069c403ebaf9f0171e9517f40e41\"";

    [Fact]
    public void La_risposta_è_quella_dell_esempio_della_specifica()
    {
        var digest = new HttpDigest();
        digest.ReadChallenge(Challenge);

        var header = digest.BuildHeader("Mufasa", "Circle Of Life", "GET", "/dir/index.html", clientNonce: "0a4f113b");

        Assert.Contains("response=\"6629fae49393a05397450978507c4ef1\"", header, StringComparison.Ordinal);
        Assert.Contains("username=\"Mufasa\"", header, StringComparison.Ordinal);
        Assert.Contains("nc=00000001", header, StringComparison.Ordinal);
        Assert.Contains("qop=auth", header, StringComparison.Ordinal);                 // la prima forma offerta
        Assert.Contains("opaque=\"5ccc069c403ebaf9f0171e9517f40e41\"", header, StringComparison.Ordinal);
        Assert.DoesNotContain("Circle Of Life", header, StringComparison.Ordinal);    // la password non viaggia
    }

    [Fact]
    public void Il_contatore_delle_richieste_avanza_e_riparte_a_una_nuova_sfida()
    {
        var digest = new HttpDigest();
        digest.ReadChallenge(Challenge);

        Assert.Contains("nc=00000001", digest.BuildHeader("u", "p", "POST", "/a"), StringComparison.Ordinal);
        Assert.Contains("nc=00000002", digest.BuildHeader("u", "p", "POST", "/a"), StringComparison.Ordinal);

        digest.ReadChallenge(Challenge);
        Assert.Contains("nc=00000001", digest.BuildHeader("u", "p", "POST", "/a"), StringComparison.Ordinal);
    }

    [Fact]
    public void Senza_sfida_non_c_è_niente_da_rispondere()
    {
        var digest = new HttpDigest();

        Assert.False(digest.HasChallenge);
        Assert.Equal(string.Empty, digest.BuildHeader("u", "p", "POST", "/a"));
    }

    [Fact]
    public void Una_sfida_senza_qop_usa_la_forma_semplice()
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

/// <summary>I canali del registratore dalle due risposte che li descrivono. JSON scritto a mano.</summary>
public class NvrChannelsTests
{
    private static List<ChannelInfo> Channels(int count) =>
        Enumerable.Range(1, count).Select(i => new ChannelInfo { Channel = i, Name = $"Camera {i}" }).ToList();

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void I_nomi_vengono_presi_nell_ordine_dei_canali()
    {
        var channels = Channels(3);

        NvrChannels.ApplyNames(Json("""{"Channels": [["Ingresso", 1, 0], ["  Cortile  ", 0], [""]]}"""), channels);

        Assert.Equal(["Ingresso", "Cortile", "Camera 3"], channels.Select(c => c.Name));   // un nome vuoto lascia quello che c'è
    }

    [Fact]
    public void Una_lista_più_lunga_dei_canali_o_di_forma_strana_non_fa_danni()
    {
        var channels = Channels(2);

        NvrChannels.ApplyNames(Json("""{"Channels": [["A"], 7, ["C"], ["D"]]}"""), channels);
        NvrChannels.ApplyNames(Json("""{"Channels": "non è una lista"}"""), channels);
        NvrChannels.ApplyNames(Json("""{}"""), channels);

        Assert.Equal(["A", "Camera 2"], channels.Select(c => c.Name));
    }

    [Fact]
    public void Le_telecamere_associate_dicono_quali_canali_sono_usati()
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
        Assert.Equal([true, false, true, false], channels.Select(c => c.HasIpc));       // il quarto è oltre la lista
        Assert.Equal("192.0.2.11", channels[0].IpcIp);
        Assert.Equal((554, 21), (channels[0].IpcPort, channels[0].IpcProtocol));
        Assert.Null(channels[1].IpcIp);
        Assert.Equal(0, channels[2].IpcPort);                                            // campo assente: zero, non un errore
    }

    [Fact]
    public void Senza_l_elenco_non_si_sa_quali_canali_sono_usati_e_non_si_tocca_niente()
    {
        var channels = Channels(2);

        Assert.False(NvrChannels.ApplyBindings(Json("""{"Altro": 1}"""), channels));
        Assert.All(channels, c => Assert.True(c.HasIpc));        // com'erano
    }
}

/// <summary>Gli intervalli registrati dalla risposta alla ricerca. JSON scritto a mano, nella forma osservata.</summary>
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
    public void Gli_intervalli_vengono_letti_con_il_canale_che_parte_da_uno()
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
        Assert.Equal((5, "CH5"), (segments[2].Channel, segments[2].ChannelName));       // senza nome noto: CH e numero
        Assert.Equal(new TimeSpan(23, 59, 59), segments[2].End);                          // la fine non esce dal giorno
    }

    [Fact]
    public void Nessuna_registrazione_e_intervalli_impossibili_vengono_saltati()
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
    public void Una_risposta_di_forma_inattesa_non_dà_errori_né_intervalli(string json)
    {
        Assert.Empty(Parse(json));
    }
}

/// <summary>I parametri di rete del registratore dalle risposte della pagina Dispositivo.</summary>
public class NvrNetworkTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    [Theory]
    [InlineData("""{"NetInterfaceCap": [[0, "eth1", 1]]}""", "eth1")]
    [InlineData("""{"NetInterfaceCap": []}""", "eth0")]
    [InlineData("""{"NetInterfaceCap": [[0]]}""", "eth0")]
    [InlineData("""{"NetInterfaceCap": [[0, 7]]}""", "eth0")]
    [InlineData("""{}""", "eth0")]
    public void Il_nome_della_scheda_di_rete_ha_un_ripiego(string json, string expected)
    {
        Assert.Equal(expected, NvrDeviceReader.InterfaceName(Json(json)));
    }

    [Fact]
    public void I_parametri_di_rete_vengono_letti_e_i_campi_assenti_restano_vuoti()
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
    public void L_invio_delle_email_si_considera_attivo_se_c_è_un_server()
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
    public void Il_servizio_DDNS()
    {
        var net = new NvrNetworkInfo();

        NvrDeviceReader.ApplyDdns(net, Json("""{"EnableDDNS": 1, "ServerName": "ddns.example.com", "DomainName": "casa", "UserName": "u", "Password": "non letta"}"""));

        Assert.True(net.DdnsRead && net.DdnsEnabled);
        Assert.Equal(("ddns.example.com", "casa", "u"), (net.DdnsServer, net.DdnsDomain, net.DdnsUser));
    }
}
