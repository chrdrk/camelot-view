using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text;
using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// A fake recorder for the web interface, in place of the network: it answers every call with
/// hand-written JSON (an invented installation: 4 channels, cameras on the first two, one disk) and
/// remembers the calls received, session by session. A call can be held to test what happens
/// halfway through a load. <see cref="Open"/> stands in for the creation of the session in the
/// application: a real <see cref="NvrApiService"/> with this fake in place of the network.
/// </summary>
internal sealed class FakeNvrWeb
{
    /// <summary>A held call: <see cref="Reached"/> when it arrives, it answers after <see cref="Release"/>.</summary>
    public sealed class Hold(bool honorCancellation)
    {
        public bool HonorCancellation { get; } = honorCancellation;
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private static readonly string Week = string.Join(",", Enumerable.Repeat("[[0,0,23,59],[0,0,0,0]]", 7));

    private readonly ConcurrentDictionary<string, string?> _answers = new(StringComparer.Ordinal)
    {
        ["frmUserLogin"] = """{"Result":0,"Data":{"DVRType":5,"ChanNum":4,"SerialNumber":"FINTO-0001","HttpPort":80,"RTSPPort":554,"NVRIp":["192.0.2.10"]}}""",
        ["GetFactoryInfo"] = """{"Result":0,"Data":{"SoftwareVersion":"1.2.2 2017-09-27","VersionDescription":"Official Version","HardwareVersion":"HW-1"}}""",
        ["frmDevicePara"] = """{"Result":0,"Data":{"DVRName":"Prova","AlarmInPortNum":4,"AlarmOutPortNum":1}}""",
        ["frmNetWorkCap"] = """{"Result":0,"Data":{"NetInterfaceCap":[[0,"eth0"]]}}""",
        ["frmNetSetting_multi"] = """{"Result":0,"Data":{"DVRIP":"192.0.2.10","DVRIPMask":"255.255.255.0","GatewayIpAddr":"192.0.2.1","HttpPortNo":80}}""",
        ["frmNetDDNSPara"] = """{"Result":-1}""",
        ["frmEmailSetting"] = """{"Result":-1}""",
        ["frmDeviceTimeCtrl"] = """{"Result":0,"Data":{"Time":[2025,1,2,12,0,0]}}""",
        ["frmNetNtpPara"] = """{"Result":0,"Data":{"EnableNTP":0}}""",
        ["frmGetTimeZoneCap"] = """{"Result":-1}""",
        ["frmDDSTPara"] = """{"Result":-1}""",
        ["frmUserManage"] = """{"Result":0,"Data":{"UserInfoList":[{"UserName":"admin","Priority":0},{"UserName":"ospite","Priority":3}]}}""",
        ["frmGetHDInfo"] = """{"Result":0,"Data":{"HDInfoList":[{"HDNo":0,"SataHasDisk":1,"Capacity":2048,"FreeSpace":1024,"HdStatus":6,"HdRecordStatus":1},{"HDNo":0,"SataHasDisk":0}]}}""",
        ["frmGetPreviewInfo"] = """{"Result":0,"Data":{"Channels":[["Ingresso"],["Cortile"],[""],[""]]}}""",
        ["frmNetDevCFG"] = """{"Result":0,"Data":{"NetChannelList":[{"IP":"192.0.2.11","VideoPort":554,"ProtocolType":21},{"IP":"192.0.2.12","VideoPort":0,"ProtocolType":0},{"IP":""},{"IP":""}]}}""",
        ["frmUserOnline"] = """{"Result":0,"Data":{"LoginUserInfoList":[{"UserName":"admin","LoginTime":"2025-01-02 11:00:00","LoginIP":"192.0.2.50","IsLocal":0},{"UserName":"admin","LoginTime":"2025-01-02 11:30:00","LoginIP":"192.0.2.50","IsLocal":0},{"UserName":"admin","IsLocal":1}]}}""",
        ["frmVideoPlanPara"] = """{"Data":{"RecordMode":1,"PreRecordTime":5,"RecordTime":30,"RecordSched":[""" + Week + "]}}",
        ["frmMotionDetPara"] = """{"Result":0,"Data":{"MotionDetetion":{"EnableHandleMotion":1,"MotionSensitive":4},"MotionScope":[[1,1],[1,0]]}}""",
    };

    private readonly ConcurrentQueue<(int Session, string Call)> _calls = new();
    private readonly ConcurrentDictionary<string, Hold> _holds = new(StringComparer.Ordinal);
    private int _opened;
    private int _closed;

    /// <summary>The calls received, in order (the last part of the address, for example "frmGetHDInfo").</summary>
    public List<string> Calls => _calls.Select(c => c.Call).ToList();

    /// <summary>The calls received by one session (1 = the first opened).</summary>
    public List<string> CallsOf(int session) => _calls.Where(c => c.Session == session).Select(c => c.Call).ToList();

    public int SessionsOpened => _opened;
    public int SessionsClosed => _closed;

    /// <summary>Changes the answer to a call; null = the call does not exist (HTTP 404).</summary>
    public void Answer(string call, string? json) => _answers[call] = json;

    /// <summary>Holds the next call with that name until the test releases it.</summary>
    public Hold HoldNext(string call, bool honorCancellation = true)
    {
        var hold = new Hold(honorCancellation);
        _holds[call] = hold;
        return hold;
    }

    /// <summary>Like the creation of the session in the application, with this fake in place of the network.</summary>
    public NvrApiService Open(AppConfig config)
    {
        var api = new NvrApiService();
        api.Initialize(config.Nvr.Ip, config.Nvr.HttpPort, config.Nvr.Username, config.Nvr.Password,
            new Handler(this, Interlocked.Increment(ref _opened)));
        return api;
    }

    /// <summary>A configuration with the recorder at the given address (empty = not configured).</summary>
    public static AppConfig Config(string ip = "192.0.2.10") =>
        new() { Nvr = { Ip = ip, HttpPort = 80, Username = "admin", Password = "prova" } };

    private sealed class Handler(FakeNvrWeb owner, int session) : HttpMessageHandler
    {
        private bool _disposed;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var call = request.RequestUri!.Segments[^1];
            owner._calls.Enqueue((session, call));

            if (owner._holds.TryRemove(call, out var hold))
            {
                hold.Reached.TrySetResult();
                if (hold.HonorCancellation) await hold.Release.Task.WaitAsync(cancellationToken);
                else await hold.Release.Task;
            }

            var json = owner._answers.GetValueOrDefault(call);
            return json == null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                Interlocked.Increment(ref owner._closed);
            }
            base.Dispose(disposing);
        }
    }
}
