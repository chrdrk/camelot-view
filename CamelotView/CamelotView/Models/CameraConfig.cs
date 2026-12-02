using System.Globalization;
using System.Text.Json.Serialization;

namespace CamelotView.Models;

/// <summary>
/// Quality of the video stream
/// </summary>
public enum StreamQuality
{
    Auto,        // Chooses automatically from the size of the panel
    MainStream,  // High quality (1080p)
    SubStream    // Low quality (640x360)
}

/// <summary>
/// Configuration of a single camera
/// </summary>
public class CameraConfig
{
    [JsonPropertyName("channel")]
    public int Channel { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// The name the channel had on the recorder the last time the list was read.
    /// It tells whether <see cref="Name"/> was chosen by the user (different from this: it stays) or
    /// comes from the recorder (equal: it follows the renames made there). Empty = never read.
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
    /// Address of the camera for the direct connection. Empty = live view and
    /// motion go through the NVR (channel <see cref="Channel"/>). Filled in = they
    /// are taken from the camera, and keep working with the NVR off.
    /// <see cref="Channel"/> stays the NVR channel in any case, used for the
    /// recordings. The credentials are the NVR's.
    /// </summary>
    [JsonPropertyName("directIp")]
    public string DirectIp { get; set; } = string.Empty;

    /// <summary>RTSP port of the camera in the direct connection.</summary>
    [JsonPropertyName("directPort")]
    public int DirectPort { get; set; } = 554;

    /// <summary>
    /// Detected resolutions of the available streams (cache of the enumeration).
    /// Used by the "Auto" quality to choose the stream that fits the size
    /// of the tile, without assuming fixed resolutions (works with different devices).
    /// </summary>
    [JsonPropertyName("detectedStreams")]
    public List<StreamInfo> DetectedStreams { get; set; } = new();

    /// <summary>
    /// Gets the stream quality as an enum
    /// </summary>
    [JsonIgnore]
    public StreamQuality StreamQuality => Quality?.ToLowerInvariant() switch
    {
        "main" or "mainstream" => StreamQuality.MainStream,
        "sub" or "substream" => StreamQuality.SubStream,
        _ => StreamQuality.Auto
    };

    /// <summary>
    /// Chooses the best quality for a tile whose ACTUAL video width is
    /// <paramref name="targetWidthPx"/> physical pixels (already net of the aspect-ratio
    /// black bars): the smallest stream that covers the tile within the tolerated
    /// upscaling factor, otherwise the largest available. Generic over any
    /// set of resolutions. Without detected streams it falls back to MainStream (no degradation).
    /// </summary>
    public StreamQuality ChooseQuality(int targetWidthPx, double upscaleTolerance = 1.0)
    {
        var ordered = DetectedStreams
            .Where(s => s.Width > 0)
            .OrderBy(s => s.Width)
            .ToList();
        if (ordered.Count == 0)
            return StreamQuality.MainStream;

        // A stream "covers" if its width, enlarged by at most the tolerated factor,
        // reaches the requested width
        var pick = ordered.FirstOrDefault(s => s.Width * upscaleTolerance >= targetWidthPx) ?? ordered[^1];
        return pick.Quality?.ToLowerInvariant() switch
        {
            "sub" or "substream" => StreamQuality.SubStream,
            _ => StreamQuality.MainStream
        };
    }

    /// <summary>
    /// Displayed name (CH + number + name)
    /// </summary>
    [JsonIgnore]
    public string DisplayName => $"CH{Channel}: {Name}";
}

/// <summary>
/// Device the stream of a channel is taken from: the NVR or, with the
/// direct connection, the camera itself.
/// </summary>
/// <param name="Host">Address of the device.</param>
/// <param name="Port">RTSP port.</param>
/// <param name="Channel">Channel number to put in the URL (on the NVR the channel, on the camera always 1).</param>
/// <param name="IsDirect">True if it is the camera and not the NVR.</param>
public readonly record struct StreamSource(string Host, int Port, int Channel, bool IsDirect);

/// <summary>
/// Detected resolution of a stream (for the Auto quality choice).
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
/// Configuration of the NVR
/// </summary>
public class NvrConfig
{
    /// <summary>Address of the recorder. Empty until the user enters it.</summary>
    [JsonPropertyName("ip")]
    public string Ip { get; set; } = "";

    [JsonPropertyName("port")]
    public int Port { get; set; } = 554;

    [JsonPropertyName("username")]
    public string Username { get; set; } = "admin";

    [JsonPropertyName("password")]
    public string Password { get; set; } = "";

    /// <summary>
    /// Password encrypted with DPAPI (user scope), base64. When present it takes
    /// precedence over "password"; the plain-text field stays for backward compatibility
    /// with existing configurations
    /// </summary>
    [JsonPropertyName("passwordProtected")]
    public string? PasswordProtected { get; set; }

    [JsonPropertyName("httpPort")]
    public int HttpPort { get; set; } = 80;
}

/// <summary>
/// Position of the main window in real pixels (Windows coordinates, which on multiple
/// screens can be negative) and whether it was maximized.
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
/// Configuration of the layout
/// </summary>
public class LayoutConfig
{
    /// <summary>
    /// The layout to reopen at start-up: the name of a built-in one ("grid", "wide", "focus",
    /// "fullscreen"; "3x3" and "5x2" are historical names) or "custom:" with the id of a custom one.
    /// </summary>
    [JsonPropertyName("current")]
    public string Current { get; set; } = "3x3";

    [JsonPropertyName("focusCamera")]
    public int FocusCamera { get; set; } = 1;

    [JsonPropertyName("locked")]
    public bool Locked { get; set; } = false;

    /// <summary>
    /// Layout to return to when leaving the single view (same encoding as
    /// <see cref="Current"/>). Present only while in the single view.
    /// </summary>
    [JsonPropertyName("returnLayout")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReturnLayout { get; set; }

    /// <summary>Main camera the layout had before the single view.</summary>
    [JsonPropertyName("returnFocusCamera")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ReturnFocusCamera { get; set; }
}

/// <summary>
/// Layout saved with a name: snapshot of the live view state (layout type,
/// main camera, order of the tiles and hidden channels). The current state
/// stays in <see cref="LayoutConfig"/>; these are only the presets that can be recalled.
/// </summary>
public class LayoutPreset
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Layout type, same encoding as <see cref="LayoutConfig.Current"/>.</summary>
    [JsonPropertyName("layoutType")]
    public string LayoutType { get; set; } = "grid";

    [JsonPropertyName("focusCamera")]
    public int FocusCamera { get; set; } = 1;

    /// <summary>Channel → position in the grid. Contains every channel known at the time of saving.</summary>
    [JsonPropertyName("positions")]
    public Dictionary<int, int> Positions { get; set; } = new();

    /// <summary>Hidden channels (Enabled = false) at the time of saving.</summary>
    [JsonPropertyName("hiddenChannels")]
    public List<int> HiddenChannels { get; set; } = new();
}

/// <summary>
/// Daily scheduled exit of the application (and, if requested, of the PC).
/// </summary>
public class ScheduledExitConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    /// <summary>Daily time in "HH:mm" format (local time).</summary>
    [JsonPropertyName("time")]
    public string Time { get; set; } = "23:00";

    /// <summary>If true, after the teardown it starts shutting down the PC.</summary>
    [JsonPropertyName("shutdownPc")]
    public bool ShutdownPc { get; set; }

    private static readonly string[] TimeFormats = { "HH:mm", "H:mm" };

    /// <summary>
    /// Parses a "HH:mm" time (also accepts "H:mm"). Invariant culture:
    /// the separator is always ":" regardless of the regional settings.
    /// </summary>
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
/// Sound alert at the start of a motion (applies to the cameras with
/// "Detect motion" on).
/// </summary>
public class MotionSoundConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    /// <summary>Path of a WAV file chosen by the user; empty = the app's default sound.</summary>
    [JsonPropertyName("file")]
    public string File { get; set; } = string.Empty;

    /// <summary>
    /// Volume of the alert in percent (0-100). It attenuates the sound relative to the
    /// Windows volume: 100 = the sound as it is.
    /// </summary>
    [JsonPropertyName("volume")]
    public int Volume { get; set; } = 100;

    /// <summary>
    /// Minimum seconds between two alerts: several cameras triggering together, or a
    /// motion that stops and resumes, do not produce a burst of sounds.
    /// </summary>
    [JsonPropertyName("minIntervalSeconds")]
    public int MinIntervalSeconds { get; set; } = 10;
}

/// <summary>
/// Complete configuration of the application
/// </summary>
public class AppConfig
{
    /// <summary>Format of the configuration file written by this version of the program.</summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// Format of the file the configuration comes from. 0 = file from before the field; every
    /// save writes <see cref="CurrentVersion"/>. The conversions live in ConfigService.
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
    /// Template of the RTSP URL for the playback of the recordings. Besides the
    /// placeholders of the live streams it accepts {start} and {stop} in the format
    /// yyyyMMddHHmmss (local time of the NVR). The default is the one of the antsvision
    /// firmware (path "recording": plain H.264, seek with Range npt).
    /// </summary>
    [JsonPropertyName("rtspPlaybackTemplate")]
    public string RtspPlaybackTemplate { get; set; } = DefaultPlaybackTemplate;

    public const string DefaultPlaybackTemplate =
        "rtsp://{username}:{password}@{ip}:{port}/recording?ch={channel}&stream=0&start={start}&stop={stop}&rec_inquiry_type=32767";

    /// <summary>
    /// Source of the motion detection:
    ///   "metadata" → native NVR events via the ONVIF track (recommended, default)
    ///   "pixel"    → differential analysis of the frames in the application (fallback)
    /// </summary>
    [JsonPropertyName("motionDetectionMode")]
    public string MotionDetectionMode { get; set; } = "metadata";

    /// <summary>Sound alert at the start of a motion (off by default).</summary>
    [JsonPropertyName("motionSound")]
    public MotionSoundConfig MotionSound { get; set; } = new();

    /// <summary>
    /// Upscaling tolerance for the "Auto" quality: a substream can be
    /// enlarged up to this factor before switching to the main. 1.0 = maximum
    /// quality (never upscaling); 1.3 = accepts up to +30% (imperceptible, more
    /// bandwidth saved, useful on large monitors). Higher values = more saving.
    /// </summary>
    [JsonPropertyName("autoQualityTolerance")]
    public double AutoQualityTolerance { get; set; } = 1.3;

    [JsonPropertyName("layout")]
    public LayoutConfig Layout { get; set; } = new();

    /// <summary>Layouts saved with a name (named layouts), which can be recalled from the live view.</summary>
    [JsonPropertyName("layoutPresets")]
    public List<LayoutPreset> LayoutPresets { get; set; } = new();

    /// <summary>Custom layouts: a shape of the catalog and the cameras slot by slot.</summary>
    [JsonPropertyName("customLayouts")]
    public List<CustomLayout> CustomLayouts { get; set; } = new();

    /// <summary>
    /// The layouts in the buttons of the live view bar, in order (at most six; the keys
    /// are written and read by <c>LayoutCatalog</c>). Null = never chosen: the built-in ones not deleted.
    /// </summary>
    [JsonPropertyName("layoutBar")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? LayoutBar { get; set; }

    /// <summary>
    /// The built-in layouts deleted by the user ("grid", "wide", "focus", "fullscreen"; read and
    /// written by <c>LayoutCatalog</c>, which ignores the list if it would leave no layout at all).
    /// Null = none deleted. Optional field: older files do not have it and it does not change the format.
    /// </summary>
    [JsonPropertyName("removedLayouts")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? RemovedLayouts { get; set; }

    /// <summary>
    /// Starts the application in full screen mode (kiosk). Equivalent to the
    /// command-line arguments --fullscreen / --kiosk.
    /// </summary>
    [JsonPropertyName("startFullscreen")]
    public bool StartFullscreen { get; set; }

    /// <summary>
    /// Decoding of the live streams on the graphics card (default). Off, the processor
    /// decodes: more load on the processor, but on some cards or drivers the video
    /// is smoother. The "Performance test" tells which of the two modes works better.
    /// </summary>
    [JsonPropertyName("hardwareDecoding")]
    public bool HardwareDecoding { get; set; } = true;

    /// <summary>
    /// Bar of the live tiles (name, state, buttons) at the bottom instead of the top: useful
    /// when the top already has the text the camera overlays on the video.
    /// </summary>
    [JsonPropertyName("titleBarAtBottom")]
    public bool TitleBarAtBottom { get; set; }

    /// <summary>
    /// Interface language: "en", "it", or null (or "auto", or an unknown value) to
    /// follow the Windows language. <c>AppLanguage</c> reads and applies it at start-up; it takes effect
    /// from the next restart. Optional field: older files do not have it and it does not change the format.
    /// </summary>
    [JsonPropertyName("language")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Language { get; set; }

    /// <summary>
    /// Where the window was at the last exit: at start-up it goes back there, on the same screen.
    /// Null until the app has been closed at least once.
    /// </summary>
    [JsonPropertyName("window")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WindowPlacementConfig? Window { get; set; }

    /// <summary>
    /// Seconds to wait before connecting to the NVR when the app is started
    /// by start with Windows (argument --autostart): a PC just
    /// switched on may not have the network yet. 0 = no wait.
    /// </summary>
    [JsonPropertyName("autostartDelaySeconds")]
    public int AutostartDelaySeconds { get; set; } = 30;

    /// <summary>Daily automatic exit (and optional PC shutdown).</summary>
    [JsonPropertyName("scheduledExit")]
    public ScheduledExitConfig ScheduledExit { get; set; } = new();

    /// <summary>
    /// True if there is at least one device to connect to: the address of the recorder, or
    /// an enabled camera with the direct address. While it is false the program opens no
    /// connections and shows the first-run wizard again.
    /// </summary>
    [JsonIgnore]
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Nvr.Ip) || Cameras.Any(c => c.Enabled && !string.IsNullOrWhiteSpace(c.DirectIp));

    /// <summary>True if the channel has an address to take the live video from.</summary>
    public bool HasSource(int channel) => !string.IsNullOrWhiteSpace(ResolveSource(channel).Host);

    /// <summary>Channel that a directly connected camera exposes in its own URL.</summary>
    private const int DirectCameraChannel = 1;

    /// <summary>
    /// Where the live stream of a channel is taken from: the camera, if it has
    /// the direct address (<see cref="CameraConfig.DirectIp"/>), otherwise the NVR.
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
    /// Builds the RTSP URL for a specific channel (MainStream).
    /// </summary>
    public string GetRtspUrl(int channel)
    {
        return GetRtspUrl(channel, StreamQuality.MainStream);
    }

    /// <summary>
    /// Builds the RTSP URL for a specific channel by applying the configured template.
    /// Supported placeholders:
    ///   {username}    → NVR credential (URI-escaped)
    ///   {password}    → NVR credential (URI-escaped; empty string → produces user:@host)
    ///   {ip}          → IP address of the NVR
    ///   {port}        → RTSP port of the NVR
    ///   {channel:D2}  → channel number with zero padding (e.g. 01, 09, 12)
    ///   {channel}     → channel number without zero padding (e.g. 1, 9, 12)
    /// With the direct connection {ip} and {port} are the camera's and
    /// the channel is 1 (see <see cref="ResolveSource"/>).
    /// </summary>
    public string GetRtspUrl(int channel, StreamQuality quality)
    {
        const string defaultMain = "rtsp://{username}:{password}@{ip}:{port}/ch{channel:D2}.264";
        const string defaultSub = "rtsp://{username}:{password}@{ip}:{port}/ch{channel:D2}_sub.264";

        // Selects the template by quality; falls back to the default if empty
        var template = quality == StreamQuality.SubStream
            ? (string.IsNullOrWhiteSpace(RtspUrlTemplateSub) ? defaultSub : RtspUrlTemplateSub)
            : (string.IsNullOrWhiteSpace(RtspUrlTemplate) ? defaultMain : RtspUrlTemplate);

        return ExpandTemplate(template, ResolveSource(channel));
    }

    /// <summary>
    /// Builds the RTSP playback URL of a recorded interval (see
    /// <see cref="RtspPlaybackTemplate"/>).
    /// </summary>
    public string GetPlaybackUrl(int channel, DateTime start, DateTime stop)
    {
        var template = string.IsNullOrWhiteSpace(RtspPlaybackTemplate) ? DefaultPlaybackTemplate : RtspPlaybackTemplate;
        // The recordings live on the NVR: never the direct source
        return ExpandTemplate(template, NvrSource(channel))
            // Invariant culture: with a non-Gregorian calendar (e.g. th-TH) the year
            // in the URL would be wrong
            .Replace("{start}", start.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture))
            .Replace("{stop}", stop.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// URL of the same recording on the <c>recording_comb</c> path, which antsvision recorders
    /// send with no speed limit (AntsComb container): it is the basis of
    /// playback at x2/x4/x8. Null if the URL template in use is not the antsvision one:
    /// in that case smooth fast playback is not available.
    /// </summary>
    /// <param name="subStream">True for the recording of the sub stream (640×360), much
    /// lighter: the recorder keeps both streams. Null if the URL does not allow it.</param>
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

        // Replace {channel:D2} before {channel} to avoid partial replacements
        return template
            .Replace("{channel:D2}", source.Channel.ToString("D2", CultureInfo.InvariantCulture))
            .Replace("{channel}", source.Channel.ToString(CultureInfo.InvariantCulture))
            .Replace("{username}", username)
            .Replace("{password}", password)
            .Replace("{ip}", source.Host)
            .Replace("{port}", source.Port.ToString(CultureInfo.InvariantCulture));
    }
}
