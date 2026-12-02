using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CamelotView.Tests;

/// <summary>A request that reached the fake recorder.</summary>
internal sealed record RtspRequest(string Method, string Url, IReadOnlyDictionary<string, string> Headers)
{
    public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;
}

/// <summary>
/// A fake RTSP recorder, listening only on this PC (127.0.0.1) and on any free port: it
/// answers the requests of a session (DESCRIBE, SETUP, PLAY, GET_PARAMETER, TEARDOWN), sends
/// the packets the test tells it and remembers what it received. It serves to test, without a
/// device, that the sessions are opened and above all closed properly.
/// </summary>
internal sealed class FakeRtspRecorder : IDisposable
{
    public const string SessionId = "12345678";

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<RtspRequest> _requests = [];
    private readonly Task _acceptLoop;

    public int Port { get; }
    public string Username { get; init; } = "utente";
    public string Password { get; init; } = "segreto";

    /// <summary>Answer to DESCRIBE: 200 by default; 404 for an address the device does not know.</summary>
    public int DescribeStatus { get; init; } = 200;

    /// <summary>The format declared for the video track: H.264 by default; "110 AntsComb/90000" for fast playback.</summary>
    public string VideoFormat { get; init; } = "96 H264/90000";

    /// <summary>What the stream declares besides the video.</summary>
    public bool WithMetadataTrack { get; init; } = true;

    /// <summary>After PLAY: the test sends the packets from here, until the token is canceled.</summary>
    public Func<Connection, CancellationToken, Task>? OnPlay { get; init; }

    /// <summary>Packets the device still sends after answering the TEARDOWN, before closing.</summary>
    public int PacketsAfterTeardown { get; init; }

    public FakeRtspRecorder()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    /// <summary>The address as the program would write it, credentials included.</summary>
    public string Url(string path = "/ch01.264", string? password = null) =>
        $"rtsp://{Username}:{password ?? Password}@127.0.0.1:{Port}{path}";

    public List<RtspRequest> Requests
    {
        get { lock (_requests) return [.. _requests]; }
    }

    public List<string> Methods => Requests.Select(r => r.Method).ToList();

    /// <summary>
    /// Waits until at least <paramref name="count"/> requests with that method have arrived. Whoever
    /// closes a session writes the TEARDOWN and moves on: the fake recorder reads it a moment
    /// later, so a test must wait for it before counting.
    /// </summary>
    public async Task<int> WaitForAsync(string method, int count = 1, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline && Methods.Count(m => m == method) < count)
            await Task.Delay(20);
        return Methods.Count(m => m == method);
    }

    private string ExpectedAuthorization =>
        "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Username}:{Password}"));

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                _ = Task.Run(() => ServeAsync(client));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // shutdown of the fake recorder
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        using var playing = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        var connection = new Connection(client.GetStream());
        Task? play = null;
        try
        {
            while (true)
            {
                var request = await connection.ReadRequestAsync(_cts.Token);
                if (request == null) return;
                lock (_requests) _requests.Add(request);
                var cseq = request.Header("CSeq") ?? "0";

                if (request.Header("Authorization") != ExpectedAuthorization)
                {
                    await connection.RespondAsync(401, "Unauthorized", cseq, "WWW-Authenticate: Basic realm=\"@\"\r\n");
                    continue;
                }

                switch (request.Method)
                {
                    case "DESCRIBE" when DescribeStatus != 200:
                        await connection.RespondAsync(DescribeStatus, "Not Found", cseq);
                        break;
                    case "DESCRIBE":
                        await connection.RespondAsync(200, "OK", cseq,
                            $"Content-Base: rtsp://127.0.0.1:{Port}{new Uri(request.Url).AbsolutePath}/\r\nContent-Type: application/sdp\r\n", Sdp());
                        break;
                    case "SETUP":
                        await connection.RespondAsync(200, "OK", cseq,
                            $"Session: {SessionId};timeout=60\r\nTransport: RTP/AVP/TCP;unicast;interleaved=0-1\r\n");
                        break;
                    case "PLAY":
                        await connection.RespondAsync(200, "OK", cseq, $"Session: {SessionId}\r\n");
                        if (OnPlay != null) play = Task.Run(() => PlayAsync(connection, playing.Token));
                        break;
                    case "TEARDOWN":
                        await playing.CancelAsync();
                        if (play != null) await play;
                        await connection.RespondAsync(200, "OK", cseq, $"Session: {SessionId}\r\n");
                        // A real device does not stop at once: a few packets still arrive
                        for (int i = 0; i < PacketsAfterTeardown; i++)
                            await connection.SendPacketAsync(0, new byte[1200]);
                        return;
                    default:
                        await connection.RespondAsync(200, "OK", cseq, $"Session: {SessionId}\r\n");
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // the program closed the connection
        }
        finally
        {
            await playing.CancelAsync();
        }
    }

    private async Task PlayAsync(Connection connection, CancellationToken token)
    {
        try
        {
            await OnPlay!(connection, token);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // end of the stream
        }
    }

    private string Sdp() =>
        "v=0\r\no=- 0 0 IN IP4 127.0.0.1\r\ns=Finto\r\nt=0 0\r\n" +
        $"m=video 0 RTP/AVP {VideoFormat.Split(' ')[0]}\r\na=rtpmap:{VideoFormat}\r\na=control:trackID=0\r\n" +
        (WithMetadataTrack ? "m=application 0 RTP/AVP 106\r\na=rtpmap:106 vnd.onvif.metadata/90000\r\na=control:?ctype=app106\r\n" : string.Empty);

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
        try { _acceptLoop.Wait(2000); }
        catch (AggregateException) { }
        _cts.Dispose();
    }

    /// <summary>An RTP packet: 12-byte header and payload.</summary>
    public static byte[] Rtp(int payloadType, bool marker, int sequence, uint timestamp, byte[] payload)
    {
        var packet = new byte[12 + payload.Length];
        packet[0] = 0x80;
        packet[1] = (byte)(payloadType | (marker ? 0x80 : 0));
        packet[2] = (byte)(sequence >> 8);
        packet[3] = (byte)sequence;
        packet[4] = (byte)(timestamp >> 24);
        packet[5] = (byte)(timestamp >> 16);
        packet[6] = (byte)(timestamp >> 8);
        packet[7] = (byte)timestamp;
        payload.CopyTo(packet, 12);
        return packet;
    }

    /// <summary>The connection with a client: incoming requests, outgoing answers and packets.</summary>
    internal sealed class Connection(NetworkStream stream)
    {
        private readonly SemaphoreSlim _writeLock = new(1, 1);

        public async Task<RtspRequest?> ReadRequestAsync(CancellationToken token)
        {
            var bytes = new List<byte>();
            var one = new byte[1];
            while (true)
            {
                if (await stream.ReadAsync(one, token) == 0) return null;
                bytes.Add(one[0]);
                int n = bytes.Count;
                if (n >= 4 && bytes[n - 4] == 13 && bytes[n - 3] == 10 && bytes[n - 2] == 13 && bytes[n - 1] == 10) break;
            }

            var lines = Encoding.ASCII.GetString(bytes.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            var first = lines[0].Split(' ');
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines.Skip(1))
            {
                int colon = line.IndexOf(':', StringComparison.Ordinal);
                if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
            return new RtspRequest(first[0], first.Length > 1 ? first[1] : string.Empty, headers);
        }

        public Task RespondAsync(int status, string reason, string cseq, string headers = "", string body = "")
        {
            var text = $"RTSP/1.0 {status} {reason}\r\nCSeq: {cseq}\r\n{headers}" +
                       (body.Length > 0 ? $"Content-Length: {Encoding.ASCII.GetByteCount(body)}\r\n" : string.Empty) + "\r\n" + body;
            return WriteAsync(Encoding.ASCII.GetBytes(text));
        }

        /// <summary>Closes the connection abruptly, like a device that restarts or a cable pulled out.</summary>
        public void Drop() => stream.Close();

        /// <summary>Sends a packet as it travels on the RTSP connection: "$", channel, length, payload.</summary>
        public Task SendPacketAsync(int channel, byte[] packet) =>
            WriteAsync([(byte)'$', (byte)channel, (byte)(packet.Length >> 8), (byte)packet.Length, .. packet]);

        private async Task WriteAsync(byte[] bytes)
        {
            await _writeLock.WaitAsync();
            try { await stream.WriteAsync(bytes); }
            finally { _writeLock.Release(); }
        }
    }
}
