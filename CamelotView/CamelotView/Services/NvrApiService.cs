using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CamelotView.Models;
using static CamelotView.Services.NvrJson;

namespace CamelotView.Services;

/// <summary>
/// Client per l'API HTTP/JSON dell'NVR Comelit/antsvision (la stessa usata dalla
/// web UI del dispositivo, che non richiede il plugin video).
///
/// Protocollo (osservato dai JS della web UI, vedi docs/PROTOCOLLO.md):
///  - POST <c>/digest/frmXxx</c> con body JSON <c>{Type, Ch, Data}</c>
///  - autenticazione HTTP Digest (MD5, qop=auth) su ogni richiesta
///  - dopo il login l'NVR restituisce gli header S-HASH / X-HASH / C-HASH, da
///    rimandare su tutte le richieste successive
///  - risposta JSON <c>{Result: 0|-1, ErrorString?, Data?}</c>
///
/// ATTENZIONE: ogni login crea una voce nella lista "utenti online" dell'NVR e
/// non esiste un endpoint di logout funzionante (formLogoutCtrl → 404). Si fa
/// quindi UN solo login per istanza e si riusa la sessione; l'istanza va sempre
/// dismessa (Dispose) per chiudere il socket HTTP keep-alive.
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

    // Cache per non ripetere chiamate nella stessa sessione
    private NvrDeviceInfo? _deviceInfo;
    private List<ChannelInfo>? _channels;

    /// <summary>Informazioni sul dispositivo ottenute al login (null se non loggati).</summary>
    public NvrDeviceInfo? DeviceInfo => _deviceInfo;

    /// <summary>L'indirizzo dell'interfaccia web, nella forma http://indirizzo:porta.</summary>
    public string BaseUrl => _baseUrl;

    /// <summary>Vero se questa istanza ha già fatto l'accesso (e riusa la sessione).</summary>
    public bool IsLoggedIn => _isLoggedIn;

    /// <summary>
    /// Perché l'ultimo accesso non è riuscito (None se è riuscito o non è stato tentato). Serve a
    /// dire all'utente la cosa giusta: registratore spento, credenziali sbagliate o registratore
    /// che non ha questa interfaccia sono tre problemi diversi, con tre rimedi diversi.
    /// </summary>
    public NvrLoginFailure LastLoginFailure { get; private set; }

    /// <summary>Il motivo dell'ultimo accesso fallito, in parole per l'utente.</summary>
    public string DescribeLoginFailure() => LastLoginFailure switch
    {
        NvrLoginFailure.Unreachable =>
            $"Il registratore non risponde all'indirizzo {HostAndPort()}: controlla indirizzo, porta HTTP e che sia acceso e in rete.",
        NvrLoginFailure.NotSupported =>
            "Questo registratore non ha l'interfaccia web che il programma conosce (quella dei Comelit serie 100 dal 2017 in poi). " +
            "Il video dal vivo funziona lo stesso; registrazioni e pagina Dispositivo non sono disponibili.",
        NvrLoginFailure.WrongCredentials =>
            "Il registratore non accetta nome utente o password: correggili nelle Impostazioni.",
        _ => "Accesso al registratore non riuscito: verifica indirizzo, porta HTTP e credenziali."
    };

    private string HostAndPort() =>
        Uri.TryCreate(_baseUrl, UriKind.Absolute, out var uri) ? uri.Authority : _baseUrl;

    /// <summary>
    /// Inizializza la connessione all'NVR. <paramref name="handler"/> serve ai test, che
    /// rispondono al posto del registratore; di norma è null.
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
    /// Esegue il login all'NVR ottenendo la sessione
    /// Implementa HTTP Digest auth manualmente per gestire POST con body
    /// </summary>
    public async Task<bool> LoginAsync()
    {
        if (_httpClient == null) return false;

        var sw = Stopwatch.StartNew();
        try
        {
            var loginUri = "/digest/frmUserLogin";
            var loginUrl = _baseUrl + loginUri;

            // JSON body con password base64 encoded
            var pwdBase64 = string.IsNullOrEmpty(_password) ? "" : Convert.ToBase64String(Encoding.UTF8.GetBytes(_password));
            var loginJson = $"{{\"ip\":\"{new Uri(_baseUrl).Host}\",\"username\":\"{_username}\",\"pwd\":\"{pwdBase64}\"}}";

            // Step 1: Richiesta iniziale per ottenere challenge Digest
            var request1 = new HttpRequestMessage(HttpMethod.Post, loginUrl)
            {
                Content = new StringContent(loginJson, Encoding.UTF8, "application/json")
            };

            var response1 = await _httpClient.SendAsync(request1);

            if (response1.StatusCode == HttpStatusCode.Unauthorized)
            {
                // Estrai WWW-Authenticate header
                if (response1.Headers.WwwAuthenticate.Count > 0)
                {
                    var authHeader = response1.Headers.WwwAuthenticate.First().ToString();
                    Trace($"Digest challenge: {Truncate(authHeader, 80)}");
                    _digest.ReadChallenge(authHeader);

                    // Step 2: Richiesta con Authorization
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
                        Trace($"Login HTTP {(int)response2.StatusCode} dopo auth ({sw.ElapsedMilliseconds} ms)");
                    }
                }
                else
                {
                    LastLoginFailure = NvrLoginFailure.NotSupported;
                    Trace("Login: 401 senza WWW-Authenticate (firmware non riconosciuto?)");
                }
            }
            else if (response1.IsSuccessStatusCode)
            {
                // Nessuna auth richiesta
                return await ProcessLoginResponse(response1, sw);
            }
            else
            {
                // Risponde, ma non a questo indirizzo: non è l'interfaccia che conosciamo
                LastLoginFailure = NvrLoginFailure.NotSupported;
                Trace($"Login HTTP {(int)response1.StatusCode} ({sw.ElapsedMilliseconds} ms)");
            }
        }
        catch (Exception ex) when (ExpectedFailures.IsNetwork(ex) || ex is UriFormatException)
        {
            LastLoginFailure = NvrLoginFailure.Unreachable;
            Trace($"Login exception dopo {sw.ElapsedMilliseconds} ms: {ex.GetType().Name}: {ex.Message}");
        }

        return false;
    }

    /// <summary>
    /// Processa la risposta di login
    /// </summary>
    private async Task<bool> ProcessLoginResponse(HttpResponseMessage response, Stopwatch sw)
    {
        var responseText = await response.Content.ReadAsStringAsync();
        Trace($"Login response ({sw.ElapsedMilliseconds} ms): {Truncate(responseText)}");

        // Estrai hash headers dalla risposta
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
            // Non ci si fida della forma: una risposta che non è un oggetto, o con «Result» di
            // un altro tipo, è un accesso non riuscito, non un errore del programma
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("Result", out var result)
                && result.ValueKind == JsonValueKind.Number && result.TryGetInt32(out var code) && code == 0)
            {
                _isLoggedIn = true;
                LastLoginFailure = NvrLoginFailure.None;
                _deviceInfo = NvrDeviceInfo.FromLoginResponse(root, responseText);
                if (_deviceInfo.ChannelCount > 0)
                    _channelCount = _deviceInfo.ChannelCount;

                Trace($"Login riuscito: {_deviceInfo.DeviceType} SN={_deviceInfo.SerialNumber} " +
                      $"canali={_channelCount} rtsp={_deviceInfo.RtspPort} hash={(_sHash != null ? "ok" : "assenti")}");
                return true;
            }

            var err = root.TryGetProperty("ErrorString", out var e) ? e.GetString() : null;
            LastLoginFailure = NvrLoginFailure.WrongCredentials;
            Trace($"Login fallito: Result={(root.TryGetProperty("Result", out var r) ? r.ToString() : "?")} {err}");
        }
        catch (JsonException ex)
        {
            LastLoginFailure = NvrLoginFailure.NotSupported;
            Trace($"Login: risposta non JSON ({ex.Message})");
        }

        return false;
    }

    #endregion

    #region Richieste generiche

    /// <summary>
    /// Esegue una richiesta autenticata con Digest auth e hash headers
    /// </summary>
    private async Task<HttpResponseMessage?> AuthenticatedRequestAsync(HttpMethod method, string endpoint, string? jsonBody = null, bool isRetry = false)
    {
        if (_httpClient == null) return null;

        // Se non loggati, prova login
        if (!_isLoggedIn)
        {
            if (!await LoginAsync())
                return null;
        }

        var url = _baseUrl + endpoint;
        var request = new HttpRequestMessage(method, url);

        if (jsonBody != null)
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

        // Aggiungi Authorization Digest se abbiamo i dati
        if (_digest.HasChallenge)
        {
            var authHeader = _digest.BuildHeader(_username, _password, method.Method, endpoint);
            request.Headers.TryAddWithoutValidation("Authorization", authHeader);
        }

        // Aggiungi hash headers se disponibili
        if (_sHash != null)
            request.Headers.TryAddWithoutValidation("S-HASH", _sHash);
        if (_cHash != null)
            request.Headers.TryAddWithoutValidation("C-HASH", _cHash);
        if (_xHash != null)
            request.Headers.TryAddWithoutValidation("X-HASH", _xHash);

        var response = await _httpClient.SendAsync(request);

        // Se 401, sessione scaduta - riprova login UNA sola volta per evitare loop infinito
        if (response.StatusCode == HttpStatusCode.Unauthorized && !isRetry)
        {
            _isLoggedIn = false;
            Trace($"{endpoint}: 401, sessione scaduta → nuovo login");
            if (await LoginAsync())
            {
                // Riprova la richiesta una sola volta (isRetry: true)
                return await AuthenticatedRequestAsync(method, endpoint, jsonBody, isRetry: true);
            }
        }

        return response;
    }

    /// <summary>
    /// Chiamata generica a un endpoint <c>/digest/frmXxx</c> con body <c>{Type, Ch, Data}</c>.
    /// Ogni chiamata viene tracciata nel log (endpoint, durata, Result, ErrorString).
    /// Ritorna il documento JSON della risposta, o null in caso di errore di rete/HTTP.
    /// Il chiamante deve fare Dispose del documento.
    /// </summary>
    public Task<JsonDocument?> PostJsonAsync(string endpoint, int type = 0, int ch = 0, object? data = null)
        => PostJsonAsync(endpoint, new { Type = type, Ch = ch, Data = data ?? new { } }, $"Type={type} Ch={ch}");

    /// <summary>
    /// Variante con body arbitrario, per gli endpoint che non usano lo schema
    /// <c>{Type, Ch, Data}</c> (es. <c>frmFlashVideoQuery</c>).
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
                Trace($"{endpoint} {label}: nessuna risposta (login fallito?)");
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
                Trace($"{endpoint} {label}: risposta non JSON ({ex.Message}): {Truncate(text)}");
                return null;
            }

            var root = doc.RootElement;
            // Il firmware usa "Result" quasi ovunque ma "result" nella ricerca registrazioni
            var result = root.TryGetProperty("Result", out var r) || root.TryGetProperty("result", out r) ? r.ToString() : "?";
            var err = root.TryGetProperty("ErrorString", out var e) ? $" ErrorString={e.GetString()}" : "";
            Trace($"{endpoint} {label}: Result={result}{err} ({sw.ElapsedMilliseconds} ms, {text.Length} char)");
            return doc;
        }
        catch (Exception ex) when (ExpectedFailures.IsNetwork(ex))
        {
            Trace($"{endpoint} {label}: eccezione dopo {sw.ElapsedMilliseconds} ms: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    #endregion

    #region API pubblica

    /// <summary>
    /// Testa la connessione all'NVR
    /// </summary>
    public async Task<(bool Success, string Message)> TestConnectionAsync()
    {
        if (_httpClient == null)
            return (false, "Client non inizializzato");

        if (_isLoggedIn || await LoginAsync())
        {
            var info = _deviceInfo;
            var desc = info != null ? $"{info.DeviceType}, SN {info.SerialNumber}" : "dispositivo";

            // Stessa sessione, nessun accesso in più: la versione del firmware decide
            // quale interfaccia c'è, e l'utente deve sapere se è fra quelle provate
            var verdict = await GetFirmwareVerdictAsync();
            return (true, $"Connesso ({desc}). {verdict.Message}");
        }

        return (false, DescribeLoginFailure());
    }

    /// <summary>
    /// Il giudizio sul firmware del registratore collegato (vedi <see cref="FirmwareCompatibility"/>).
    /// Lo scrive anche nel registro, con la stringa così come la dichiara il dispositivo.
    /// </summary>
    public async Task<FirmwareVerdict> GetFirmwareVerdictAsync()
    {
        var system = await new NvrDeviceReader(this).GetSystemInfoAsync();
        var verdict = FirmwareCompatibility.ForRecorder(system?.SoftwareVersion);
        Trace($"Firmware dichiarato «{system?.SoftwareVersion}» «{system?.VersionDescription}» → {verdict.Level}");
        return verdict;
    }

    /// <summary>
    /// Ottiene informazioni sul dispositivo NVR (dal login)
    /// </summary>
    public async Task<NvrDeviceInfo?> GetDeviceInfoAsync()
    {
        if (_httpClient == null) return null;
        if (!_isLoggedIn && !await LoginAsync()) return null;
        return _deviceInfo;
    }

    /// <summary>
    /// Ottiene la lista dei canali dall'NVR con nome reale (frmGetPreviewInfo) e
    /// telecamera associata (frmNetDevCFG). Se le API di dettaglio falliscono,
    /// ritorna comunque i canali numerati in base al ChanNum del login.
    /// </summary>
    /// <summary>
    /// Vero se l'ultima <see cref="GetChannelsAsync"/> ha saputo quali canali hanno una
    /// telecamera associata. Falso = il registratore non lo dice e i canali risultano tutti usati.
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
            // Senza questo elenco non si sa quali canali sono usati: si considerano tutti
            if (!ChannelBindingsKnown)
                foreach (var c in channels) c.HasIpc = true;
        }

        var bound = channels.Count(c => c.HasIpc);
        Trace($"Canali: {channels.Count} totali, {bound} con telecamera associata");
        _channels = channels;
        return channels;
    }

    /// <summary>
    /// Lista degli utenti/sessioni attualmente registrati sull'NVR (frmUserOnline).
    /// Utile per diagnosticare l'accumulo di sessioni: l'NVR non espone logout.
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
    /// Parametri motion detection di un canale (frmMotionDetPara, sola lettura).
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
    /// Cerca le registrazioni presenti sull'NVR per un giorno e un insieme di canali
    /// (frmFlashVideoQuery, sola lettura). I canali vengono interrogati a gruppi di 4
    /// come fa la web UI. <paramref name="types"/> è la maschera dei tipi da includere
    /// (condizione "qualsiasi tipo"). Ritorna i segmenti ordinati per canale e inizio.
    /// </summary>
    public async Task<List<RecordingSegment>> SearchRecordingsAsync(
        DateOnly date, IEnumerable<int> channels, RecordingType types = RecordingType.All,
        IReadOnlyDictionary<int, string>? channelNames = null, CancellationToken ct = default)
    {
        var result = new List<RecordingSegment>();
        var list = channels.Distinct().Where(c => c >= 1).OrderBy(c => c).ToList();
        if (list.Count == 0) return result;

        // Un solo tentativo di accesso, e se fallisce lo si dice: un elenco vuoto a video
        // sembrerebbe «nessuna registrazione», che è un'altra cosa
        if (!_isLoggedIn && !await LoginAsync())
            throw new NvrUnavailableException(DescribeLoginFailure(), LastLoginFailure);

        foreach (var batch in list.Chunk(4))
        {
            ct.ThrowIfCancellationRequested();

            // Formato osservato: content = canali 1-based; date = [anno, mese, giorno];
            // condition 0 = "qualsiasi tipo" (1 = tutti i tipi insieme, che non trova nulla)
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
        Trace($"Ricerca registrazioni {date:yyyy-MM-dd} canali [{string.Join(",", list)}] tipi=0x{(int)types:X}: {result.Count} segmenti");
        return result;
    }

    /// <summary>
    /// Elenco dei dischi dell'NVR (frmGetHDInfo, sola lettura).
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
    /// Verifica lo stato online di un canale specifico
    /// </summary>
    public Task<bool> IsChannelOnlineAsync(int channel)
    {
        return Task.FromResult(channel >= 1 && channel <= _channelCount);
    }

    /// <summary>
    /// Ottiene eventi motion detection (per futuro utilizzo)
    /// </summary>
    public static Task<List<MotionEvent>> GetRecentMotionEventsAsync(int minutes = 5)
    {
        return Task.FromResult(new List<MotionEvent>());
    }

    /// <summary>
    /// Ottiene lo stato motion detection corrente per tutti i canali
    /// NOTA: L'API formGetAlarmInfo potrebbe non funzionare su alcuni firmware NVR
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

                // Se otteniamo errore, logga solo una volta e disabilita
                if (responseText.Contains("\"Result\":-1") || responseText.Contains("fail"))
                {
                    if (!_motionApiErrorLogged)
                    {
                        Trace("API formGetAlarmInfo non supportata su questo NVR (errore firmware)");
                        _motionApiErrorLogged = true;
                    }
                    _motionDetectionSupported = false;
                    return motionStatus;
                }

                // Parse response - cerca allarmi attivi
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
                Trace($"GetMotionStatus fallito: {ex.Message}");
            }
        }

        return motionStatus;
    }

    /// <summary>
    /// Ottiene lo stato motion per un canale specifico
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
