using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CamelotView.Localization;
using CamelotView.Models;
using static CamelotView.Services.NvrJson;

namespace CamelotView.Services;

/// <summary>
/// Client for the HTTP/JSON API of the Comelit/antsvision NVR (the same one used by the
/// device's web UI, which does not require the video plugin).
///
/// Protocol (observed in the web UI's JS, see docs/PROTOCOL.md):
///  - POST <c>/digest/frmXxx</c> with JSON body <c>{Type, Ch, Data}</c>
///  - HTTP Digest authentication (MD5, qop=auth) on every request
///  - after the login the NVR returns the S-HASH / X-HASH / C-HASH headers, to be
///    sent back on all the following requests
///  - JSON response <c>{Result: 0|-1, ErrorString?, Data?}</c>
///
/// WARNING: every login creates an entry in the NVR's "online users" list and
/// there is no working logout endpoint (formLogoutCtrl → 404). So ONE single
/// login per instance is done and the session is reused; the instance must always
/// be disposed (Dispose) to close the HTTP keep-alive socket.
/// </summary>
public sealed class NvrApiService : IDisposable
{
    private const int MaxLoggedBodyChars = 300;

    private HttpClient? _httpClient;
    private HttpMessageHandler? _handler;
    private string _baseUrl = string.Empty;
    private string _username = string.Empty;
    private string _password = string.Empty;

    // Session state from login
    private string? _sHash;
    private string? _cHash;
    private string? _xHash;
    private bool _isLoggedIn;
    private int _channelCount = 8;
    private bool _motionDetectionSupported = true;
    private bool _motionApiErrorLogged;

    private readonly HttpDigest _digest = new();

    // Cache so as not to repeat calls in the same session
    private NvrDeviceInfo? _deviceInfo;
    private List<ChannelInfo>? _channels;

    /// <summary>Information about the device obtained at login (null if not logged in).</summary>
    public NvrDeviceInfo? DeviceInfo => _deviceInfo;

    /// <summary>The address of the web interface, in the form http://address:port.</summary>
    public string BaseUrl => _baseUrl;

    /// <summary>True if this instance has already logged in (and reuses the session).</summary>
    public bool IsLoggedIn => _isLoggedIn;

    /// <summary>
    /// Why the last login failed (None if it succeeded or was not attempted). It serves to
    /// tell the user the right thing: recorder turned off, wrong credentials or a recorder
    /// that does not have this interface are three different problems, with three different remedies.
    /// </summary>
    public NvrLoginFailure LastLoginFailure { get; private set; }

    /// <summary>The reason for the last failed login, in words for the user.</summary>
    public string DescribeLoginFailure() => LastLoginFailure switch
    {
        NvrLoginFailure.Unreachable => TextLookup.Format(RecorderText.LoginUnreachable, HostAndPort()),
        NvrLoginFailure.NotSupported => RecorderText.LoginNotSupported,
        NvrLoginFailure.WrongCredentials => RecorderText.LoginWrongCredentials,
        _ => RecorderText.LoginFailed
    };

    private string HostAndPort() =>
        Uri.TryCreate(_baseUrl, UriKind.Absolute, out var uri) ? uri.Authority : _baseUrl;

    /// <summary>
    /// Initializes the connection to the NVR. <paramref name="handler"/> serves the tests, which
    /// answer in place of the recorder; normally it is null.
    /// </summary>
    public void Initialize(string ip, int httpPort, string username, string password, HttpMessageHandler? handler = null)
    {
        _baseUrl = $"http://{ip}:{httpPort}";
        _username = username;
        _password = password;
        LastLoginFailure = NvrLoginFailure.None;

        _handler = handler ?? new HttpClientHandler
        {
            CookieContainer = new CookieContainer(),
            UseCookies = true
        };

        _httpClient = new HttpClient(_handler)
        {
            Timeout = TimeSpan.FromSeconds(10)
        };

        _isLoggedIn = false;
        _deviceInfo = null;
        _channels = null;
    }

    private static void Trace(string message) => Log.Info("NvrApi", message);

    private static string Truncate(string s, int max = MaxLoggedBodyChars) =>
        s.Length <= max ? s : string.Concat(s.AsSpan(0, max), $"… ({s.Length} char)");

    #region Login

    /// <summary>
    /// Logs in to the NVR obtaining the session
    /// Implements HTTP Digest auth by hand to handle POST with a body
    /// </summary>
    public async Task<bool> LoginAsync()
    {
        if (_httpClient == null) return false;

        var sw = Stopwatch.StartNew();
        try
        {
            var loginUri = "/digest/frmUserLogin";
            var loginUrl = _baseUrl + loginUri;

            // JSON body with base64-encoded password
            var pwdBase64 = string.IsNullOrEmpty(_password) ? "" : Convert.ToBase64String(Encoding.UTF8.GetBytes(_password));
            var loginJson = $"{{\"ip\":\"{new Uri(_baseUrl).Host}\",\"username\":\"{_username}\",\"pwd\":\"{pwdBase64}\"}}";

            // Step 1: Initial request to obtain the Digest challenge
            var request1 = new HttpRequestMessage(HttpMethod.Post, loginUrl)
            {
                Content = new StringContent(loginJson, Encoding.UTF8, "application/json")
            };

            var response1 = await _httpClient.SendAsync(request1);

            if (response1.StatusCode == HttpStatusCode.Unauthorized)
            {
                // Extract the WWW-Authenticate header
                if (response1.Headers.WwwAuthenticate.Count > 0)
                {
                    var authHeader = response1.Headers.WwwAuthenticate.First().ToString();
                    Trace($"Digest challenge: {Truncate(authHeader, 80)}");
                    _digest.ReadChallenge(authHeader);

                    // Step 2: Request with Authorization
                    var authHeaderValue = _digest.BuildHeader(_username, _password, "POST", loginUri);
                    var request2 = new HttpRequestMessage(HttpMethod.Post, loginUrl)
                    {
                        Content = new StringContent(loginJson, Encoding.UTF8, "application/json")
                    };
                    request2.Headers.TryAddWithoutValidation("Authorization", authHeaderValue);

                    var response2 = await _httpClient.SendAsync(request2);

                    if (response2.IsSuccessStatusCode)
                    {
                        return await ProcessLoginResponse(response2, sw);
                    }
                    else
                    {
                        LastLoginFailure = response2.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                            ? NvrLoginFailure.WrongCredentials
                            : NvrLoginFailure.NotSupported;
                        Trace($"Login HTTP {(int)response2.StatusCode} after auth ({sw.ElapsedMilliseconds} ms)");
                    }
                }
                else
                {
                    LastLoginFailure = NvrLoginFailure.NotSupported;
                    Trace("Login: 401 without WWW-Authenticate (firmware not recognized?)");
                }
            }
            else if (response1.IsSuccessStatusCode)
            {
                // No auth required
                return await ProcessLoginResponse(response1, sw);
            }
            else
            {
                // It answers, but not at this address: it is not the interface we know
                LastLoginFailure = NvrLoginFailure.NotSupported;
                Trace($"Login HTTP {(int)response1.StatusCode} ({sw.ElapsedMilliseconds} ms)");
            }
        }
        catch (Exception ex) when (ExpectedFailures.IsNetwork(ex) || ex is UriFormatException)
        {
            LastLoginFailure = NvrLoginFailure.Unreachable;
            Trace($"Login exception after {sw.ElapsedMilliseconds} ms: {ex.GetType().Name}: {ex.Message}");
        }

        return false;
    }

    /// <summary>
    /// Processes the login response
    /// </summary>
    private async Task<bool> ProcessLoginResponse(HttpResponseMessage response, Stopwatch sw)
    {
        var responseText = await response.Content.ReadAsStringAsync();
        Trace($"Login response ({sw.ElapsedMilliseconds} ms): {Truncate(responseText)}");

        // Extract the hash headers from the response
        if (response.Headers.TryGetValues("S-HASH", out var sHashValues))
            _sHash = sHashValues.FirstOrDefault();
        if (response.Headers.TryGetValues("C-HASH", out var cHashValues))
            _cHash = cHashValues.FirstOrDefault();
        if (response.Headers.TryGetValues("X-HASH", out var xHashValues))
            _xHash = xHashValues.FirstOrDefault();

        try
        {
            using var doc = JsonDocument.Parse(responseText);
            var root = doc.RootElement;
            // The shape is not trusted: a response that is not an object, or with a "Result" of
            // another type, is a failed login, not an error of the program
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("Result", out var result)
                && result.ValueKind == JsonValueKind.Number && result.TryGetInt32(out var code) && code == 0)
            {
                _isLoggedIn = true;
                LastLoginFailure = NvrLoginFailure.None;
                _deviceInfo = NvrDeviceInfo.FromLoginResponse(root, responseText);
                if (_deviceInfo.ChannelCount > 0)
                    _channelCount = _deviceInfo.ChannelCount;

                Trace($"Login succeeded: {_deviceInfo.DeviceType} SN={_deviceInfo.SerialNumber} " +
                      $"channels={_channelCount} rtsp={_deviceInfo.RtspPort} hash={(_sHash != null ? "ok" : "missing")}");
                return true;
            }

            var err = root.TryGetProperty("ErrorString", out var e) ? e.GetString() : null;
            LastLoginFailure = NvrLoginFailure.WrongCredentials;
            Trace($"Login failed: Result={(root.TryGetProperty("Result", out var r) ? r.ToString() : "?")} {err}");
        }
        catch (JsonException ex)
        {
            LastLoginFailure = NvrLoginFailure.NotSupported;
            Trace($"Login: non-JSON response ({ex.Message})");
        }

        return false;
    }

    #endregion

    #region Generic requests

    /// <summary>
    /// Performs a request authenticated with Digest auth and hash headers
    /// </summary>
    private async Task<HttpResponseMessage?> AuthenticatedRequestAsync(HttpMethod method, string endpoint, string? jsonBody = null, bool isRetry = false)
    {
        if (_httpClient == null) return null;

        // If not logged in, try the login
        if (!_isLoggedIn)
        {
            if (!await LoginAsync())
                return null;
        }

        var url = _baseUrl + endpoint;
        var request = new HttpRequestMessage(method, url);

        if (jsonBody != null)
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

        // Add Digest Authorization if we have the data
        if (_digest.HasChallenge)
        {
            var authHeader = _digest.BuildHeader(_username, _password, method.Method, endpoint);
            request.Headers.TryAddWithoutValidation("Authorization", authHeader);
        }

        // Add the hash headers if available
        if (_sHash != null)
            request.Headers.TryAddWithoutValidation("S-HASH", _sHash);
        if (_cHash != null)
            request.Headers.TryAddWithoutValidation("C-HASH", _cHash);
        if (_xHash != null)
            request.Headers.TryAddWithoutValidation("X-HASH", _xHash);

        var response = await _httpClient.SendAsync(request);

        // If 401, session expired - retry the login ONCE only to avoid an infinite loop
        if (response.StatusCode == HttpStatusCode.Unauthorized && !isRetry)
        {
            _isLoggedIn = false;
            Trace($"{endpoint}: 401, session expired → new login");
            if (await LoginAsync())
            {
                // Retry the request once only (isRetry: true)
                return await AuthenticatedRequestAsync(method, endpoint, jsonBody, isRetry: true);
            }
        }

        return response;
    }

    /// <summary>
    /// Generic call to a <c>/digest/frmXxx</c> endpoint with body <c>{Type, Ch, Data}</c>.
    /// Every call is traced in the log (endpoint, duration, Result, ErrorString).
    /// Returns the JSON document of the response, or null in case of a network/HTTP error.
    /// The caller must Dispose the document.
    /// </summary>
    public Task<JsonDocument?> PostJsonAsync(string endpoint, int type = 0, int ch = 0, object? data = null)
        => PostJsonAsync(endpoint, new { Type = type, Ch = ch, Data = data ?? new { } }, $"Type={type} Ch={ch}");

    /// <summary>
    /// Variant with an arbitrary body, for the endpoints that do not use the
    /// <c>{Type, Ch, Data}</c> schema (e.g. <c>frmFlashVideoQuery</c>).
    /// </summary>
    public async Task<JsonDocument?> PostJsonAsync(string endpoint, object body, string? logLabel = null)
    {
        var json = JsonSerializer.Serialize(body);
        var uri = "/digest/" + endpoint;
        var label = logLabel ?? Truncate(json, 120);
        var sw = Stopwatch.StartNew();

        try
        {
            var response = await AuthenticatedRequestAsync(HttpMethod.Post, uri, json);
            if (response == null)
            {
                Trace($"{endpoint} {label}: no response (login failed?)");
                return null;
            }

            var text = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                Trace($"{endpoint} {label}: HTTP {(int)response.StatusCode} ({sw.ElapsedMilliseconds} ms) {Truncate(text)}");
                return null;
            }

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(text);
            }
            catch (JsonException ex)
            {
                Trace($"{endpoint} {label}: non-JSON response ({ex.Message}): {Truncate(text)}");
                return null;
            }

            var root = doc.RootElement;
            // The firmware uses "Result" almost everywhere but "result" in the recordings search
            var result = root.TryGetProperty("Result", out var r) || root.TryGetProperty("result", out r) ? r.ToString() : "?";
            var err = root.TryGetProperty("ErrorString", out var e) ? $" ErrorString={e.GetString()}" : "";
            Trace($"{endpoint} {label}: Result={result}{err} ({sw.ElapsedMilliseconds} ms, {text.Length} char)");
            return doc;
        }
        catch (Exception ex) when (ExpectedFailures.IsNetwork(ex))
        {
            Trace($"{endpoint} {label}: exception after {sw.ElapsedMilliseconds} ms: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    #endregion

    #region Public API

    /// <summary>
    /// Tests the connection to the NVR
    /// </summary>
    public async Task<(bool Success, string Message)> TestConnectionAsync()
    {
        if (_httpClient == null)
            return (false, RecorderText.ClientNotInitialized);

        if (_isLoggedIn || await LoginAsync())
        {
            var info = _deviceInfo;
            var desc = info != null ? $"{info.DeviceType}, SN {info.SerialNumber}" : RecorderText.GenericDevice;

            // Same session, no extra login: the firmware version decides
            // which interface there is, and the user must know whether it is among the tested ones
            var verdict = await GetFirmwareVerdictAsync();
            return (true, TextLookup.Format(RecorderText.Connected, desc, verdict.Message));
        }

        return (false, DescribeLoginFailure());
    }

    /// <summary>
    /// The verdict on the firmware of the connected recorder (see <see cref="FirmwareCompatibility"/>).
    /// It also writes it to the log, with the string exactly as the device declares it.
    /// </summary>
    public async Task<FirmwareVerdict> GetFirmwareVerdictAsync()
    {
        var system = await new NvrDeviceReader(this).GetSystemInfoAsync();
        var verdict = FirmwareCompatibility.ForRecorder(system?.SoftwareVersion);
        Trace($"Declared firmware «{system?.SoftwareVersion}» «{system?.VersionDescription}» → {verdict.Level}");
        return verdict;
    }

    /// <summary>
    /// Gets information about the NVR device (from the login)
    /// </summary>
    public async Task<NvrDeviceInfo?> GetDeviceInfoAsync()
    {
        if (_httpClient == null) return null;
        if (!_isLoggedIn && !await LoginAsync()) return null;
        return _deviceInfo;
    }

    /// <summary>
    /// Gets the list of channels from the NVR with the real name (frmGetPreviewInfo) and
    /// the associated camera (frmNetDevCFG). If the detail APIs fail,
    /// it returns the channels numbered according to the login's ChanNum anyway.
    /// </summary>
    /// <summary>
    /// True if the last <see cref="GetChannelsAsync"/> knew which channels have an associated
    /// camera. False = the recorder does not say so and the channels all appear as used.
    /// </summary>
    public bool ChannelBindingsKnown { get; private set; }

    public async Task<List<ChannelInfo>> GetChannelsAsync()
    {
        if (_channels != null) return _channels;

        var channels = new List<ChannelInfo>();

        if (!_isLoggedIn && !await LoginAsync())
            return channels;

        for (int i = 1; i <= _channelCount; i++)
        {
            channels.Add(new ChannelInfo
            {
                Channel = i,
                Name = $"Camera {i}",
                Position = i - 1,
                IsOnline = true
            });
        }

        using (var doc = await PostJsonAsync("frmGetPreviewInfo"))
        {
            if (TryGetData(doc, out var data)) NvrChannels.ApplyNames(data, channels);
        }

        using (var doc = await PostJsonAsync("frmNetDevCFG"))
        {
            ChannelBindingsKnown = TryGetData(doc, out var data) && NvrChannels.ApplyBindings(data, channels);
            // Without this list it is not known which channels are used: they are all considered used
            if (!ChannelBindingsKnown)
                foreach (var c in channels) c.HasIpc = true;
        }

        var bound = channels.Count(c => c.HasIpc);
        Trace($"Channels: {channels.Count} in total, {bound} with an associated camera");
        _channels = channels;
        return channels;
    }

    /// <summary>
    /// List of the users/sessions currently registered on the NVR (frmUserOnline).
    /// Useful to diagnose the accumulation of sessions: the NVR does not expose a logout.
    /// </summary>
    public async Task<List<OnlineUserInfo>> GetOnlineUsersAsync()
    {
        var list = new List<OnlineUserInfo>();
        using var doc = await PostJsonAsync("frmUserOnline");
        if (TryGetData(doc, out var data) && data.TryGetProperty("LoginUserInfoList", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var u in arr.EnumerateArray())
            {
                list.Add(new OnlineUserInfo
                {
                    UserName = u.TryGetProperty("UserName", out var n) ? n.GetString() ?? "" : "",
                    LoginTime = u.TryGetProperty("LoginTime", out var t) ? t.GetString() ?? "" : "",
                    LoginIp = u.TryGetProperty("LoginIP", out var ip) ? ip.GetString() ?? "" : "",
                    IsLocal = u.TryGetProperty("IsLocal", out var l) && l.ValueKind == JsonValueKind.Number && l.GetInt32() == 1
                });
            }
        }
        return list;
    }

    /// <summary>
    /// Motion detection parameters of a channel (frmMotionDetPara, read only).
    /// </summary>
    public async Task<MotionDetectionParams?> GetMotionParamsAsync(int channel)
    {
        using var doc = await PostJsonAsync("frmMotionDetPara", 0, channel);
        if (!TryGetData(doc, out var data)) return null;

        var p = new MotionDetectionParams { Channel = channel };
        if (data.TryGetProperty("MotionDetetion", out var md) && md.ValueKind == JsonValueKind.Object)
        {
            p.Enabled = md.TryGetProperty("EnableHandleMotion", out var en) && en.ValueKind == JsonValueKind.Number && en.GetInt32() != 0;
            p.Sensitivity = md.TryGetProperty("MotionSensitive", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : 0;
        }
        if (data.TryGetProperty("MotionScope", out var scope) && scope.ValueKind == JsonValueKind.Array)
        {
            var rows = new List<bool[]>();
            foreach (var row in scope.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Array) continue;
                rows.Add(row.EnumerateArray().Select(c => c.ValueKind == JsonValueKind.Number && c.GetInt32() != 0).ToArray());
            }
            p.Grid = rows.ToArray();
        }
        return p;
    }

    /// <summary>
    /// Searches the recordings present on the NVR for a day and a set of channels
    /// (frmFlashVideoQuery, read only). The channels are queried in groups of 4
    /// as the web UI does. <paramref name="types"/> is the mask of the types to include
    /// ("any type" condition). Returns the segments sorted by channel and start.
    /// </summary>
    public async Task<List<RecordingSegment>> SearchRecordingsAsync(
        DateOnly date, IEnumerable<int> channels, RecordingType types = RecordingType.All,
        IReadOnlyDictionary<int, string>? channelNames = null, CancellationToken ct = default)
    {
        var result = new List<RecordingSegment>();
        var list = channels.Distinct().Where(c => c >= 1).OrderBy(c => c).ToList();
        if (list.Count == 0) return result;

        // A single login attempt, and if it fails it is said so: an empty list on screen
        // would look like "no recordings", which is another thing
        if (!_isLoggedIn && !await LoginAsync())
            throw new NvrUnavailableException(DescribeLoginFailure(), LastLoginFailure);

        foreach (var batch in list.Chunk(4))
        {
            ct.ThrowIfCancellationRequested();

            // Observed format: content = 1-based channels; date = [year, month, day];
            // condition 0 = "any type" (1 = all the types together, which finds nothing)
            var body = new
            {
                type = 0,
                content = batch,
                date = new[] { date.Year, date.Month, date.Day },
                condition = 0,
                trig_type = (int)types,
                data = new { }
            };

            using var doc = await PostJsonAsync("frmFlashVideoQuery", body, $"{date:yyyy-MM-dd} ch=[{string.Join(",", batch)}]");
            if (doc != null) NvrRecordings.AddSegments(doc.RootElement, date, channelNames, result);
        }

        result.Sort((a, b) => a.Channel != b.Channel ? a.Channel.CompareTo(b.Channel) : a.Start.CompareTo(b.Start));
        Trace($"Recordings search {date:yyyy-MM-dd} channels [{string.Join(",", list)}] types=0x{(int)types:X}: {result.Count} segments");
        return result;
    }

    /// <summary>
    /// List of the NVR's disks (frmGetHDInfo, read only).
    /// </summary>
    public async Task<List<DiskInfo>> GetDisksAsync()
    {
        var disks = new List<DiskInfo>();
        using var doc = await PostJsonAsync("frmGetHDInfo");
        if (!TryGetData(doc, out var data) || !data.TryGetProperty("HDInfoList", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return disks;

        static int Int(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;

        foreach (var d in arr.EnumerateArray())
        {
            disks.Add(new DiskInfo
            {
                Index = Int(d, "HDNo"),
                Present = Int(d, "SataHasDisk") != 0,
                CapacityMb = Int(d, "Capacity"),
                FreeMb = Int(d, "FreeSpace"),
                Status = Int(d, "HdStatus"),
                Recording = Int(d, "HdRecordStatus") != 0
            });
        }
        return disks;
    }

    /// <summary>
    /// Checks the online state of a specific channel
    /// </summary>
    public Task<bool> IsChannelOnlineAsync(int channel)
    {
        return Task.FromResult(channel >= 1 && channel <= _channelCount);
    }

    /// <summary>
    /// Gets motion detection events (for future use)
    /// </summary>
    public static Task<List<MotionEvent>> GetRecentMotionEventsAsync(int minutes = 5)
    {
        return Task.FromResult(new List<MotionEvent>());
    }

    /// <summary>
    /// Gets the current motion detection state for all the channels
    /// NOTE: The formGetAlarmInfo API may not work on some NVR firmware
    /// </summary>
    public async Task<Dictionary<int, bool>> GetMotionStatusAsync()
    {
        var motionStatus = new Dictionary<int, bool>();
        if (_httpClient == null || !_motionDetectionSupported) return motionStatus;

        try
        {
            var requestJson = "{\"Type\":0,\"Ch\":0,\"Data\":{\"IsAlarming\":0}}";
            var response = await AuthenticatedRequestAsync(HttpMethod.Post, "/digest/formGetAlarmInfo", requestJson);

            if (response != null && response.IsSuccessStatusCode)
            {
                var responseText = await response.Content.ReadAsStringAsync();

                // If we get an error, log it only once and disable
                if (responseText.Contains("\"Result\":-1") || responseText.Contains("fail"))
                {
                    if (!_motionApiErrorLogged)
                    {
                        Trace("API formGetAlarmInfo not supported on this NVR (firmware error)");
                        _motionApiErrorLogged = true;
                    }
                    _motionDetectionSupported = false;
                    return motionStatus;
                }

                // Parse response - look for active alarms
                var alarmMatch = Regex.Match(responseText, @"""IsAlarming""\s*:\s*(\d+)");
                var channelMatch = Regex.Match(responseText, @"""Ch""\s*:\s*(\d+)");

                if (alarmMatch.Success)
                {
                    var isAlarming = alarmMatch.Groups[1].Value != "0";
                    var channel = channelMatch.Success ? int.Parse(channelMatch.Groups[1].Value, CultureInfo.InvariantCulture) : 0;

                    if (channel == 0)
                        motionStatus[0] = isAlarming;
                    else
                        motionStatus[channel] = isAlarming;
                }
            }
            else if (response != null)
            {
                if (response.StatusCode == HttpStatusCode.Unauthorized ||
                    response.StatusCode == HttpStatusCode.Forbidden)
                {
                    _isLoggedIn = false;
                }
            }
        }
        catch (Exception ex) when (ExpectedFailures.IsDeviceRequest(ex))
        {
            if (!_motionApiErrorLogged)
            {
                Trace($"GetMotionStatus failed: {ex.Message}");
            }
        }

        return motionStatus;
    }

    /// <summary>
    /// Gets the motion state for a specific channel
    /// </summary>
    public async Task<bool> GetChannelMotionStatusAsync(int channel)
    {
        if (!_motionDetectionSupported) return false;

        var status = await GetMotionStatusAsync();
        return status.TryGetValue(channel, out var isMotion) && isMotion ||
               status.TryGetValue(0, out var globalMotion) && globalMotion;
    }

    #endregion

    public void Dispose()
    {
        _httpClient?.Dispose();
        _handler?.Dispose();
        _httpClient = null;
        _handler = null;
    }
}
