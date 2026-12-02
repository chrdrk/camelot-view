using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CamelotView.UiTests.Fakes;

/// <summary>
/// L'interfaccia web del finto registratore, in ascolto solo su 127.0.0.1: un server HTTP/1.1
/// minimo (niente HttpListener, che per un indirizzo numerico vorrebbe permessi di sistema).
/// Accesso con la sfida Digest (MD5, qop=auth) verificata davvero, poi le letture
/// <c>/digest/frm…</c> che il programma fa, con risposte nella forma osservata sui dispositivi.
/// Tiene il conto degli accessi e segnala ogni chiamata che non è una lettura nota: il programma
/// dal registratore deve soltanto leggere.
/// </summary>
public sealed partial class FakeWebInterface : IDisposable
{
    private const string Realm = "FakeNvr";

    /// <summary>Le chiamate che il programma può fare: le letture dell'elenco chiuso più accesso e allarmi.</summary>
    private static readonly HashSet<string> KnownReads =
    [
        "frmUserLogin", "GetFactoryInfo", "formGetAlarmInfo",
        "frmDDSTPara", "frmDevicePara", "frmDeviceTimeCtrl", "frmEmailSetting", "frmFlashVideoQuery",
        "frmGetHDInfo", "frmGetPreviewInfo", "frmGetTimeZoneCap", "frmMotionDetPara", "frmNetDDNSPara",
        "frmNetDevCFG", "frmNetNtpPara", "frmNetSetting_multi", "frmNetWorkCap", "frmUserManage",
        "frmUserOnline", "frmVideoPlanPara",
    ];

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;
    private readonly ConcurrentDictionary<int, Task> _connections = new();
    private readonly FakeRecorderModel _model;
    private readonly Func<int> _rtspPort;
    private readonly Action<string> _log;
    private readonly string _nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
    private int _nextConn;
    private int _logins;

    public FakeWebInterface(FakeRecorderModel model, Func<int> rtspPort, Action<string> log)
    {
        _model = model;
        _rtspPort = rtspPort;
        _log = log;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(AcceptAsync);
    }

    public int Port { get; }

    public FakeWebMode Mode { get; set; } = FakeWebMode.Normal;

    /// <summary>Attesa prima di ogni risposta: serve a vedere lo stato «in corso» dell'interfaccia.</summary>
    public TimeSpan ResponseDelay { get; set; }

    /// <summary>Accessi riusciti (ognuno, sul registratore vero, resta fra gli utenti collegati).</summary>
    public int Logins => Volatile.Read(ref _logins);

    /// <summary>Le chiamate ricevute, in ordine (il nome dopo /digest/).</summary>
    public ConcurrentQueue<string> Calls { get; } = new();

    /// <summary>Chiamate che non sono letture note, o con un tipo diverso da 0 (scrittura).</summary>
    public ConcurrentQueue<string> Violations { get; } = new();

    private async Task AcceptAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                int id = Interlocked.Increment(ref _nextConn);
                _connections[id] = Task.Run(() => ServeAsync(client, id));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // Arresto del finto registratore
        }
    }

    private sealed record HttpRequest(string Method, string Path, Dictionary<string, string> Headers, string Body);

    private sealed record HttpResponse(int Status, string Body, string ExtraHeaders = "", string ContentType = "application/json");

    private async Task ServeAsync(TcpClient client, int id)
    {
        using var owned = client;
        var stream = client.GetStream();
        var reader = new BufferedStream(stream, 16384);
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var request = await ReadRequestAsync(reader, _cts.Token);
                if (request == null) break;
                if (ResponseDelay > TimeSpan.Zero) await Task.Delay(ResponseDelay, _cts.Token);
                var response = Handle(request);
                _log($"http{id}: {request.Method} {request.Path} -> {response.Status}");
                await WriteResponseAsync(stream, response, _cts.Token);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // Collegamento chiuso dal client o arresto
        }
    }

    private HttpResponse Handle(HttpRequest request)
    {
        if (Mode == FakeWebMode.NotSupported || !request.Path.StartsWith("/digest/", StringComparison.Ordinal))
            return new HttpResponse(404, "<html><body>404 Not Found</body></html>", ContentType: "text/html");

        var call = request.Path["/digest/".Length..];
        Calls.Enqueue(call);
        CheckReadOnly(call, request.Body);

        if (!request.Headers.TryGetValue("authorization", out var authorization))
            return Challenge();
        if (!IsValidDigest(authorization, request.Method))
            return Challenge();

        if (call == "frmUserLogin")
        {
            Interlocked.Increment(ref _logins);
            return Json(Login(), "S-HASH: finto-s\r\nC-HASH: finto-c\r\nX-HASH: finto-x\r\n");
        }
        return Json(call == "frmFlashVideoQuery"
            ? FakeWebResponses.RecordingSearch(request.Body, _model)
            : FakeWebResponses.For(call, _model, Port, _rtspPort()));
    }

    private void CheckReadOnly(string call, string body)
    {
        if (!KnownReads.Contains(call))
        {
            Violations.Enqueue($"chiamata non prevista: {call}");
            return;
        }
        if (body.Length == 0 || call == "frmUserLogin") return;
        try
        {
            var node = JsonNode.Parse(body);
            var type = node?["Type"] ?? node?["type"];
            if (type != null && type.GetValueKind() == JsonValueKind.Number && type.GetValue<int>() != 0)
                Violations.Enqueue($"{call} con tipo {type.GetValue<int>()} (non è una lettura)");
        }
        catch (JsonException)
        {
            Violations.Enqueue($"{call}: corpo non JSON");
        }
    }

    private JsonObject Login()
    {
        var channels = _model.Channels;
        return new JsonObject
        {
            ["Result"] = 0,
            ["Data"] = new JsonObject
            {
                ["DVRType"] = 5,
                ["SerialNumber"] = "FINTO-0001",
                ["ChanNum"] = channels.Count == 0 ? 0 : channels.Max(c => c.Number),
                ["HttpPort"] = Port,
                ["RTSPPort"] = _rtspPort(),
                ["RTMPPort"] = 0,
                ["DVRPort"] = 0,
                ["AlarmInPortNum"] = 4,
                ["AlarmOutPortNum"] = 1,
                ["SupportSmart"] = 0,
                ["NVRIp"] = new JsonArray("127.0.0.1"),
            },
        };
    }

    private HttpResponse Challenge() =>
        new(401, "{\"Result\":-1,\"ErrorString\":\"Unauthorized\"}",
            $"WWW-Authenticate: Digest realm=\"{Realm}\", nonce=\"{_nonce}\", qop=\"auth\", opaque=\"finto\"\r\n");

    private static HttpResponse Json(JsonNode node, string extraHeaders = "") => new(200, node.ToJsonString(), extraHeaders);

    [GeneratedRegex(@"(\w+)=(?:""([^""]*)""|([^,\s]*))", RegexOptions.CultureInvariant)]
    private static partial Regex DigestField();

    /// <summary>Verifica la risposta Digest (RFC 2617) con le credenziali del modello.</summary>
    private bool IsValidDigest(string authorization, string method)
    {
        if (!authorization.StartsWith("Digest ", StringComparison.OrdinalIgnoreCase)) return false;
        var fields = DigestField().Matches(authorization)
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value, StringComparer.OrdinalIgnoreCase);
        string F(string name) => fields.GetValueOrDefault(name, "");

        if (F("username") != _model.UserName || F("nonce") != _nonce || F("realm") != Realm) return false;
        var ha1 = Md5($"{_model.UserName}:{Realm}:{_model.Password}");
        var ha2 = Md5($"{method}:{F("uri")}");
        var expected = F("qop").Length > 0
            ? Md5($"{ha1}:{_nonce}:{F("nc")}:{F("cnonce")}:{F("qop")}:{ha2}")
            : Md5($"{ha1}:{_nonce}:{ha2}");
        return string.Equals(expected, F("response"), StringComparison.OrdinalIgnoreCase);
    }

    [SuppressMessage("Security", "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "MD5 è imposto dall'autenticazione HTTP Digest che il finto registratore deve imitare")]
    private static string Md5(string input) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(input)));

    private static async Task<HttpRequest?> ReadRequestAsync(Stream stream, CancellationToken token)
    {
        var lines = await TextProtocol.ReadHeadAsync(stream, skipInterleaved: false, token);
        if (lines == null) return null;
        var first = lines[0].Split(' ');
        var headers = TextProtocol.Headers(lines);
        var body = await TextProtocol.ReadBodyAsync(stream, headers, token);
        var target = first.Length > 1 ? first[1] : "/";
        int q = target.IndexOf('?', StringComparison.Ordinal);
        return new HttpRequest(first[0], q >= 0 ? target[..q] : target, headers, body);
    }

    private static async Task WriteResponseAsync(NetworkStream stream, HttpResponse response, CancellationToken token)
    {
        var body = Encoding.UTF8.GetBytes(response.Body);
        var reason = response.Status switch { 200 => "OK", 401 => "Unauthorized", 404 => "Not Found", _ => "Error" };
        var head = $"HTTP/1.1 {response.Status} {reason}\r\nServer: FakeNvr\r\nContent-Type: {response.ContentType}\r\n" +
                   $"Content-Length: {body.Length}\r\n{response.ExtraHeaders}\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), token);
        await stream.WriteAsync(body, token);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
        try
        {
            Task.WhenAll(_connections.Values.Append(_acceptLoop)).Wait(TimeSpan.FromSeconds(3));
        }
        catch (AggregateException)
        {
            // Collegamenti interrotti dall'arresto
        }
        _cts.Dispose();
    }
}
