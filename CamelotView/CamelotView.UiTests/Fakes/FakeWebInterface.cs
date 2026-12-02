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
/// The web interface of the fake recorder, listening on 127.0.0.1 only: a minimal HTTP/1.1
/// server (no HttpListener, which for a numeric address would want system permissions).
/// Login with the Digest challenge (MD5, qop=auth) really verified, then the
/// <c>/digest/frm…</c> reads the program makes, with answers in the shape observed on the devices.
/// It counts the logins and reports every call that is not a known read: the program
/// must only read from the recorder.
/// </summary>
public sealed partial class FakeWebInterface : IDisposable
{
    private const string Realm = "FakeNvr";

    /// <summary>The calls the program may make: the reads of the closed list plus login and alarms.</summary>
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

    /// <summary>Delay before every answer: it serves to see the "in progress" state of the interface.</summary>
    public TimeSpan ResponseDelay { get; set; }

    /// <summary>Successful logins (each one, on the real recorder, stays among the online users).</summary>
    public int Logins => Volatile.Read(ref _logins);

    /// <summary>The calls received, in order (the name after /digest/).</summary>
    public ConcurrentQueue<string> Calls { get; } = new();

    /// <summary>Calls that are not known reads, or with a type other than 0 (write).</summary>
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
            // Shutdown of the fake recorder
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
            // Connection closed by the client, or shutdown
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
            Violations.Enqueue($"unexpected call: {call}");
            return;
        }
        if (body.Length == 0 || call == "frmUserLogin") return;
        try
        {
            var node = JsonNode.Parse(body);
            var type = node?["Type"] ?? node?["type"];
            if (type != null && type.GetValueKind() == JsonValueKind.Number && type.GetValue<int>() != 0)
                Violations.Enqueue($"{call} with type {type.GetValue<int>()} (not a read)");
        }
        catch (JsonException)
        {
            Violations.Enqueue($"{call}: body is not JSON");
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

    /// <summary>Verifies the Digest response (RFC 2617) with the model's credentials.</summary>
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
        Justification = "MD5 is imposed by the HTTP Digest authentication that the fake recorder must imitate")]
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
            // Connections interrupted by the shutdown
        }
        _cts.Dispose();
    }
}
