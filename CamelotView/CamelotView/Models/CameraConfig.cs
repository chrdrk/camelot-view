using System.Globalization;
using System.Text.Json.Serialization;

namespace CamelotView.Models;

/// <summary>
/// Qualità dello stream video
/// </summary>
public enum StreamQuality
{
    Auto,        // Sceglie automaticamente in base alle dimensioni del pannello
    MainStream,  // Alta qualità (1080p)
    SubStream    // Bassa qualità (640x360)
}

/// <summary>
/// Configurazione di una singola telecamera
/// </summary>
public class CameraConfig
{
    [JsonPropertyName("channel")]
    public int Channel { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Il nome che il canale aveva sul registratore l'ultima volta che l'elenco è stato letto.
    /// Serve a capire se <see cref="Name"/> l'ha scelto l'utente (diverso da questo: resta) o
    /// viene dal registratore (uguale: segue i cambi di nome fatti là). Vuoto = mai letto.
    /// </summary>
    [JsonPropertyName("recorderName")]
    public string RecorderName { get; set; } = string.Empty;

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("position")]
    public int Position { get; set; }

    [JsonPropertyName("motionDetectionEnabled")]
    public bool MotionDetectionEnabled { get; set; } = true;

    [JsonPropertyName("quality")]
    public string Quality { get; set; } = "Auto";

    [JsonPropertyName("motionSensitivity")]
    public double MotionSensitivity { get; set; } = 0.02;

    /// <summary>
    /// Indirizzo della telecamera per il collegamento diretto. Vuoto = dal vivo e
    /// movimento passano dall'NVR (canale <see cref="Channel"/>). Compilato = si
    /// prendono dalla telecamera, e continuano a funzionare a NVR spento.
    /// <see cref="Channel"/> resta in ogni caso il canale dell'NVR, usato per le
    /// registrazioni. Le credenziali sono quelle dell'NVR.
    /// </summary>
    [JsonPropertyName("directIp")]
    public string DirectIp { get; set; } = string.Empty;

    /// <summary>Porta RTSP della telecamera nel collegamento diretto.</summary>
    [JsonPropertyName("directPort")]
    public int DirectPort { get; set; } = 554;

    /// <summary>
    /// Risoluzioni rilevate dei flussi disponibili (cache dell'enumerazione).
    /// Usata dalla qualità "Auto" per scegliere lo stream adatto alla dimensione
    /// del riquadro, senza assumere risoluzioni fisse (funziona con dispositivi diversi).
    /// </summary>
    [JsonPropertyName("detectedStreams")]
    public List<StreamInfo> DetectedStreams { get; set; } = new();

    /// <summary>
    /// Ottiene la qualità stream come enum
    /// </summary>
    [JsonIgnore]
    public StreamQuality StreamQuality => Quality?.ToLowerInvariant() switch
    {
        "main" or "mainstream" => StreamQuality.MainStream,
        "sub" or "substream" => StreamQuality.SubStream,
        _ => StreamQuality.Auto
    };

    /// <summary>
    /// Sceglie la qualità ottimale per un riquadro la cui larghezza video EFFETTIVA è
    /// <paramref name="targetWidthPx"/> pixel fisici (già al netto delle bande nere da
    /// aspect ratio): lo stream più piccolo che copre il riquadro entro il fattore di
    /// upscaling tollerato, altrimenti il più grande disponibile. Generico su qualsiasi
    /// set di risoluzioni. Senza flussi rilevati ripiega su MainStream (nessun degrado).
    /// </summary>
    public StreamQuality ChooseQuality(int targetWidthPx, double upscaleTolerance = 1.0)
    {
        var ordered = DetectedStreams
            .Where(s => s.Width > 0)
            .OrderBy(s => s.Width)
            .ToList();
        if (ordered.Count == 0)
            return StreamQuality.MainStream;

        // Uno stream "copre" se la sua larghezza, ingrandita al più del fattore tollerato,
        // raggiunge la larghezza richiesta
        var pick = ordered.FirstOrDefault(s => s.Width * upscaleTolerance >= targetWidthPx) ?? ordered[^1];
        return pick.Quality?.ToLowerInvariant() switch
        {
            "sub" or "substream" => StreamQuality.SubStream,
            _ => StreamQuality.MainStream
        };
    }

    /// <summary>
    /// Nome visualizzato (CH + numero + nome)
    /// </summary>
    [JsonIgnore]
    public string DisplayName => $"CH{Channel}: {Name}";
}

/// <summary>
/// Dispositivo da cui si prende lo stream di un canale: l'NVR oppure, con il
/// collegamento diretto, la telecamera stessa.
/// </summary>
/// <param name="Host">Indirizzo del dispositivo.</param>
/// <param name="Port">Porta RTSP.</param>
/// <param name="Channel">Numero di canale da mettere nell'URL (sull'NVR il canale, sulla telecamera sempre 1).</param>
/// <param name="IsDirect">True se è la telecamera e non l'NVR.</param>
public readonly record struct StreamSource(string Host, int Port, int Channel, bool IsDirect);

/// <summary>
/// Risoluzione rilevata di un flusso (per la scelta qualità Auto).
/// </summary>
public class StreamInfo
{
    [JsonPropertyName("quality")]
    public string Quality { get; set; } = "main"; // "main" | "sub"

    [JsonPropertyName("width")]
    public int Width { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }
}

/// <summary>
/// Configurazione dell'NVR
/// </summary>
public class NvrConfig
{
    /// <summary>Indirizzo del registratore. Vuoto finché l'utente non lo indica.</summary>
    [JsonPropertyName("ip")]
    public string Ip { get; set; } = "";

    [JsonPropertyName("port")]
    public int Port { get; set; } = 554;

    [JsonPropertyName("username")]
    public string Username { get; set; } = "admin";

    [JsonPropertyName("password")]
    public string Password { get; set; } = "";

    /// <summary>
    /// Password cifrata con DPAPI (scope utente), base64. Quando presente ha
    /// precedenza su "password"; il campo in chiaro resta per retrocompatibilità
    /// con le configurazioni esistenti
    /// </summary>
    [JsonPropertyName("passwordProtected")]
    public string? PasswordProtected { get; set; }

    [JsonPropertyName("httpPort")]
    public int HttpPort { get; set; } = 80;
}

/// <summary>
/// Posizione della finestra principale in pixel reali (coordinate di Windows, che su più
/// schermi possono essere negative) e se era ingrandita.
/// </summary>
public class WindowPlacementConfig
{
    [JsonPropertyName("left")]
    public int Left { get; set; }

    [JsonPropertyName("top")]
    public int Top { get; set; }

    [JsonPropertyName("width")]
    public int Width { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }

    [JsonPropertyName("maximized")]
    public bool Maximized { get; set; }
}

/// <summary>
/// Configurazione del layout
/// </summary>
public class LayoutConfig
{
    /// <summary>
    /// La disposizione da riaprire all'avvio: il nome di un'automatica ("grid", "wide", "focus",
    /// "fullscreen"; "3x3" e "5x2" sono nomi storici) o «custom:» con l'identificativo di una personalizzata.
    /// </summary>
    [JsonPropertyName("current")]
    public string Current { get; set; } = "3x3";

    [JsonPropertyName("focusCamera")]
    public int FocusCamera { get; set; } = 1;

    [JsonPropertyName("locked")]
    public bool Locked { get; set; } = false;

    /// <summary>
    /// Disposizione a cui tornare uscendo dalla vista singola (stessa codifica di
    /// <see cref="Current"/>). Presente solo mentre si è nella vista singola.
    /// </summary>
    [JsonPropertyName("returnLayout")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReturnLayout { get; set; }

    /// <summary>Telecamera principale che la disposizione aveva prima della vista singola.</summary>
    [JsonPropertyName("returnFocusCamera")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ReturnFocusCamera { get; set; }
}

/// <summary>
/// Disposizione salvata con nome: fotografia dello stato del live (tipo di layout,
/// telecamera principale, ordine dei riquadri e canali nascosti). Lo stato corrente
/// resta in <see cref="LayoutConfig"/>; questi sono solo i preset richiamabili.
/// </summary>
public class LayoutPreset
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Tipo di layout, stessa codifica di <see cref="LayoutConfig.Current"/>.</summary>
    [JsonPropertyName("layoutType")]
    public string LayoutType { get; set; } = "grid";

    [JsonPropertyName("focusCamera")]
    public int FocusCamera { get; set; } = 1;

    /// <summary>Canale → posizione nella griglia. Contiene tutti i canali noti al momento del salvataggio.</summary>
    [JsonPropertyName("positions")]
    public Dictionary<int, int> Positions { get; set; } = new();

    /// <summary>Canali nascosti (Enabled = false) al momento del salvataggio.</summary>
    [JsonPropertyName("hiddenChannels")]
    public List<int> HiddenChannels { get; set; } = new();
}

/// <summary>
/// Chiusura programmata giornaliera dell'applicazione (e, se richiesto, del PC).
/// </summary>
public class ScheduledExitConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    /// <summary>Orario giornaliero in formato "HH:mm" (ora locale).</summary>
    [JsonPropertyName("time")]
    public string Time { get; set; } = "23:00";

    /// <summary>Se vero, dopo il teardown avvia lo spegnimento del PC.</summary>
    [JsonPropertyName("shutdownPc")]
    public bool ShutdownPc { get; set; }

    /// <summary>
    /// Interpreta un orario "HH:mm" (accetta anche "H:mm"). Cultura invariante:
    /// il separatore è sempre ":" indipendentemente dalle impostazioni locali.
    /// </summary>
    private static readonly string[] TimeFormats = { "HH:mm", "H:mm" };

    public static bool TryParseTime(string? text, out TimeSpan time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (!DateTime.TryParseExact(text.Trim(), TimeFormats,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return false;
        time = parsed.TimeOfDay;
        return true;
    }
}

/// <summary>
/// Avviso sonoro all'inizio di un movimento (vale per le telecamere con
/// «Rileva movimento» attivo).
/// </summary>
public class MotionSoundConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    /// <summary>Percorso di un file WAV scelto dall'utente; vuoto = suono predefinito dell'app.</summary>
    [JsonPropertyName("file")]
    public string File { get; set; } = string.Empty;

    /// <summary>
    /// Volume dell'avviso in percento (0-100). Attenua il suono rispetto al
    /// volume di Windows: 100 = il suono così com'è.
    /// </summary>
    [JsonPropertyName("volume")]
    public int Volume { get; set; } = 100;

    /// <summary>
    /// Secondi minimi tra due avvisi: più telecamere che scattano insieme, o un
    /// movimento che si interrompe e riprende, non producono una raffica di suoni.
    /// </summary>
    [JsonPropertyName("minIntervalSeconds")]
    public int MinIntervalSeconds { get; set; } = 10;
}

/// <summary>
/// Configurazione completa dell'applicazione
/// </summary>
public class AppConfig
{
    /// <summary>Formato del file di configurazione scritto da questa versione del programma.</summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// Formato del file da cui viene la configurazione. 0 = file di prima del campo; ogni
    /// salvataggio scrive <see cref="CurrentVersion"/>. Le conversioni stanno in ConfigService.
    /// </summary>
    [JsonPropertyName("version")]
    public int Version { get; set; }

    [JsonPropertyName("nvr")]
    public NvrConfig Nvr { get; set; } = new();

    [JsonPropertyName("cameras")]
    public List<CameraConfig> Cameras { get; set; } = new();

    [JsonPropertyName("rtspUrlTemplate")]
    public string RtspUrlTemplate { get; set; } = "rtsp://{username}:{password}@{ip}:{port}/ch{channel:D2}.264";

    [JsonPropertyName("rtspUrlTemplateSub")]
    public string RtspUrlTemplateSub { get; set; } = "rtsp://{username}:{password}@{ip}:{port}/ch{channel:D2}_sub.264";

    /// <summary>
    /// Template dell'URL RTSP per la riproduzione delle registrazioni. Oltre ai
    /// placeholder degli stream live accetta {start} e {stop} nel formato
    /// yyyyMMddHHmmss (ora locale dell'NVR). Il default è quello del firmware
    /// antsvision (path "recording": H.264 puro, seek con Range npt).
    /// </summary>
    [JsonPropertyName("rtspPlaybackTemplate")]
    public string RtspPlaybackTemplate { get; set; } = DefaultPlaybackTemplate;

    public const string DefaultPlaybackTemplate =
        "rtsp://{username}:{password}@{ip}:{port}/recording?ch={channel}&stream=0&start={start}&stop={stop}&rec_inquiry_type=32767";

    /// <summary>
    /// Sorgente del rilevamento movimento:
    ///   "metadata" → eventi nativi dell'NVR via traccia ONVIF (consigliato, default)
    ///   "pixel"    → analisi differenziale dei frame lato applicazione (fallback)
    /// </summary>
    [JsonPropertyName("motionDetectionMode")]
    public string MotionDetectionMode { get; set; } = "metadata";

    /// <summary>Avviso sonoro all'inizio di un movimento (spento di default).</summary>
    [JsonPropertyName("motionSound")]
    public MotionSoundConfig MotionSound { get; set; } = new();

    /// <summary>
    /// Tolleranza di upscaling per la qualità "Auto": un substream può essere
    /// ingrandito fino a questo fattore prima di passare al main. 1.0 = qualità
    /// massima (mai upscaling); 1.3 = accetta fino a +30% (impercettibile, più
    /// risparmio di banda, utile su monitor grandi). Valori più alti = più risparmio.
    /// </summary>
    [JsonPropertyName("autoQualityTolerance")]
    public double AutoQualityTolerance { get; set; } = 1.3;

    [JsonPropertyName("layout")]
    public LayoutConfig Layout { get; set; } = new();

    /// <summary>Disposizioni salvate con nome («fotografie»), richiamabili dal dal vivo.</summary>
    [JsonPropertyName("layoutPresets")]
    public List<LayoutPreset> LayoutPresets { get; set; } = new();

    /// <summary>Disposizioni personalizzate: una forma del catalogo e le telecamere posto per posto.</summary>
    [JsonPropertyName("customLayouts")]
    public List<CustomLayout> CustomLayouts { get; set; } = new();

    /// <summary>
    /// Le disposizioni nei pulsanti della barra del dal vivo, nell'ordine (al massimo sei; le chiavi
    /// le scrive e le legge <c>LayoutCatalog</c>). Null = mai scelte: le quattro automatiche.
    /// </summary>
    [JsonPropertyName("layoutBar")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? LayoutBar { get; set; }

    /// <summary>
    /// Avvia l'applicazione in modalità tutto schermo (kiosk). Equivale agli
    /// argomenti da riga di comando --fullscreen / --kiosk.
    /// </summary>
    [JsonPropertyName("startFullscreen")]
    public bool StartFullscreen { get; set; }

    /// <summary>
    /// Decodifica dei flussi dal vivo con la scheda video (predefinito). Spenta, decodifica
    /// il processore: più carico sul processore, ma su alcune schede o driver il video
    /// risulta più fluido. La «Prova prestazioni» dice quale dei due modi va meglio.
    /// </summary>
    [JsonPropertyName("hardwareDecoding")]
    public bool HardwareDecoding { get; set; } = true;

    /// <summary>
    /// Barra dei riquadri dal vivo (nome, stato, pulsanti) in basso invece che in alto: serve
    /// quando in alto c'è già la scritta che la telecamera sovrappone al video.
    /// </summary>
    [JsonPropertyName("titleBarAtBottom")]
    public bool TitleBarAtBottom { get; set; }

    /// <summary>
    /// Lingua dell'interfaccia: «en», «it», oppure null (o «auto», o un valore sconosciuto) per
    /// seguire la lingua di Windows. La legge e la applica <c>AppLanguage</c> all'avvio; vale dal
    /// riavvio successivo. Campo facoltativo: i file di prima non lo hanno e non cambia il formato.
    /// </summary>
    [JsonPropertyName("language")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Language { get; set; }

    /// <summary>
    /// Dove stava la finestra all'ultima chiusura: all'avvio torna lì, sullo stesso schermo.
    /// Null finché l'app non è stata chiusa almeno una volta.
    /// </summary>
    [JsonPropertyName("window")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WindowPlacementConfig? Window { get; set; }

    /// <summary>
    /// Secondi di attesa prima di connettersi all'NVR quando l'app è avviata
    /// dall'avvio automatico di Windows (argomento --autostart): il PC appena
    /// acceso può non avere ancora la rete. 0 = nessuna attesa.
    /// </summary>
    [JsonPropertyName("autostartDelaySeconds")]
    public int AutostartDelaySeconds { get; set; } = 30;

    /// <summary>Chiusura automatica giornaliera (e spegnimento PC opzionale).</summary>
    [JsonPropertyName("scheduledExit")]
    public ScheduledExitConfig ScheduledExit { get; set; } = new();

    /// <summary>
    /// True se c'è almeno un dispositivo a cui collegarsi: l'indirizzo del registratore, oppure
    /// una telecamera abilitata con l'indirizzo diretto. Finché è false il programma non apre
    /// connessioni e ripropone la configurazione iniziale.
    /// </summary>
    [JsonIgnore]
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Nvr.Ip) || Cameras.Any(c => c.Enabled && !string.IsNullOrWhiteSpace(c.DirectIp));

    /// <summary>True se il canale ha un indirizzo da cui prendere il video dal vivo.</summary>
    public bool HasSource(int channel) => !string.IsNullOrWhiteSpace(ResolveSource(channel).Host);

    /// <summary>Canale che una telecamera collegata direttamente espone nel proprio URL.</summary>
    private const int DirectCameraChannel = 1;

    /// <summary>
    /// Da dove si prende lo stream dal vivo di un canale: la telecamera, se ha
    /// l'indirizzo diretto (<see cref="CameraConfig.DirectIp"/>), altrimenti l'NVR.
    /// </summary>
    public StreamSource ResolveSource(int channel)
    {
        var camera = Cameras.FirstOrDefault(c => c.Channel == channel);
        var directIp = camera?.DirectIp?.Trim();
        if (string.IsNullOrEmpty(directIp))
            return NvrSource(channel);

        var port = camera!.DirectPort is > 0 and <= 65535 ? camera.DirectPort : 554;
        return new StreamSource(directIp, port, DirectCameraChannel, true);
    }

    private StreamSource NvrSource(int channel) => new(Nvr.Ip, Nvr.Port, channel, false);

    /// <summary>
    /// Genera l'URL RTSP per un canale specifico (MainStream).
    /// </summary>
    public string GetRtspUrl(int channel)
    {
        return GetRtspUrl(channel, StreamQuality.MainStream);
    }

    /// <summary>
    /// Genera l'URL RTSP per un canale specifico applicando il template configurato.
    /// Placeholder supportati:
    ///   {username}    → credenziale NVR (URI-escaped)
    ///   {password}    → credenziale NVR (URI-escaped; stringa vuota → produce user:@host)
    ///   {ip}          → indirizzo IP dell'NVR
    ///   {port}        → porta RTSP dell'NVR
    ///   {channel:D2}  → numero canale con zero padding (es. 01, 09, 12)
    ///   {channel}     → numero canale senza zero padding (es. 1, 9, 12)
    /// Con il collegamento diretto {ip} e {port} sono quelli della telecamera e
    /// il canale è 1 (vedi <see cref="ResolveSource"/>).
    /// </summary>
    public string GetRtspUrl(int channel, StreamQuality quality)
    {
        const string defaultMain = "rtsp://{username}:{password}@{ip}:{port}/ch{channel:D2}.264";
        const string defaultSub = "rtsp://{username}:{password}@{ip}:{port}/ch{channel:D2}_sub.264";

        // Seleziona il template in base alla qualità; fallback al default se vuoto
        var template = quality == StreamQuality.SubStream
            ? (string.IsNullOrWhiteSpace(RtspUrlTemplateSub) ? defaultSub : RtspUrlTemplateSub)
            : (string.IsNullOrWhiteSpace(RtspUrlTemplate) ? defaultMain : RtspUrlTemplate);

        return ExpandTemplate(template, ResolveSource(channel));
    }

    /// <summary>
    /// Genera l'URL RTSP di riproduzione di un intervallo registrato (vedi
    /// <see cref="RtspPlaybackTemplate"/>).
    /// </summary>
    public string GetPlaybackUrl(int channel, DateTime start, DateTime stop)
    {
        var template = string.IsNullOrWhiteSpace(RtspPlaybackTemplate) ? DefaultPlaybackTemplate : RtspPlaybackTemplate;
        // Le registrazioni stanno sull'NVR: mai la sorgente diretta
        return ExpandTemplate(template, NvrSource(channel))
            // Cultura invariante: con un calendario non gregoriano (es. th-TH) l'anno
            // nell'URL sarebbe sbagliato
            .Replace("{start}", start.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture))
            .Replace("{stop}", stop.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// URL della stessa registrazione sul path <c>recording_comb</c>, che i registratori
    /// antsvision inviano senza limite di velocità (contenitore AntsComb): è la base della
    /// riproduzione a x2/x4/x8. Null se il modello di URL in uso non è quello antsvision:
    /// in quel caso la riproduzione veloce fluida non è disponibile.
    /// </summary>
    /// <param name="subStream">True per la registrazione del flusso secondario (640×360), molto più
    /// leggera: il registratore conserva entrambi i flussi. Null se l'URL non lo permette.</param>
    public string? GetFastPlaybackUrl(int channel, DateTime start, DateTime stop, bool subStream = false)
    {
        const string normalPath = "/recording?";
        const string mainStream = "stream=0";
        var url = GetPlaybackUrl(channel, start, stop);
        int i = url.IndexOf(normalPath, StringComparison.Ordinal);
        if (i < 0) return null;
        url = string.Concat(url.AsSpan(0, i), "/recording_comb?", url.AsSpan(i + normalPath.Length));
        if (!subStream) return url;
        int s = url.IndexOf(mainStream, i, StringComparison.Ordinal);
        return s < 0 ? null : string.Concat(url.AsSpan(0, s), "stream=1", url.AsSpan(s + mainStream.Length));
    }

    private string ExpandTemplate(string template, StreamSource source)
    {
        var username = Uri.EscapeDataString(Nvr.Username);
        var password = Uri.EscapeDataString(Nvr.Password);

        // Sostituisci {channel:D2} prima di {channel} per evitare sostituzioni parziali
        return template
            .Replace("{channel:D2}", source.Channel.ToString("D2", CultureInfo.InvariantCulture))
            .Replace("{channel}", source.Channel.ToString(CultureInfo.InvariantCulture))
            .Replace("{username}", username)
            .Replace("{password}", password)
            .Replace("{ip}", source.Host)
            .Replace("{port}", source.Port.ToString(CultureInfo.InvariantCulture));
    }
}
