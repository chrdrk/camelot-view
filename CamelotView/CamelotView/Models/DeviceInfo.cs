using System.Text.Json.Serialization;

namespace CamelotView.Models;

/// <summary>
/// Tipo di dispositivo
/// </summary>
public enum DeviceType
{
    Unknown,
    NVR,
    Camera
}

/// <summary>
/// Informazioni su un dispositivo scoperto o configurato
/// </summary>
public class DeviceInfo
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];

    [JsonPropertyName("type")]
    public DeviceType Type { get; set; } = DeviceType.Unknown;

    [JsonPropertyName("ip")]
    public string Ip { get; set; } = string.Empty;

    [JsonPropertyName("rtspPort")]
    public int RtspPort { get; set; } = 554;

    [JsonPropertyName("httpPort")]
    public int HttpPort { get; set; } = 80;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("username")]
    public string Username { get; set; } = "admin";

    [JsonPropertyName("password")]
    public string Password { get; set; } = string.Empty;

    [JsonPropertyName("rtspPath")]
    public string RtspPath { get; set; } = string.Empty;

    [JsonPropertyName("channels")]
    public List<ChannelInfo> Channels { get; set; } = new();

    [JsonIgnore]
    public bool IsOnline { get; set; }

    [JsonIgnore]
    public string DisplayName => string.IsNullOrEmpty(Name) ? $"{Type} - {Ip}" : Name;

    /// <summary>
    /// Genera l'URL RTSP per questo dispositivo
    /// </summary>
    public string GetRtspUrl(int channel = 1)
    {
        var credentials = string.IsNullOrEmpty(Password)
            ? $"{Username}:@"
            : $"{Username}:{Password}@";

        if (Type == DeviceType.NVR)
        {
            return $"rtsp://{credentials}{Ip}:{RtspPort}/ch{channel:D2}.264";
        }
        else if (!string.IsNullOrEmpty(RtspPath))
        {
            return $"rtsp://{credentials}{Ip}:{RtspPort}{RtspPath}";
        }
        else
        {
            // Default per telecamere dirette
            return $"rtsp://{credentials}{Ip}:{RtspPort}/live/ch00_0";
        }
    }
}

/// <summary>
/// Informazioni su un singolo canale (per NVR)
/// </summary>
public class ChannelInfo
{
    [JsonPropertyName("channel")]
    public int Channel { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("position")]
    public int Position { get; set; }

    [JsonIgnore]
    public bool IsOnline { get; set; } = true;

    /// <summary>Vero se l'NVR ha una telecamera associata a questo canale (frmNetDevCFG).</summary>
    [JsonIgnore]
    public bool HasIpc { get; set; } = true;

    /// <summary>IP della telecamera associata (null se il canale è libero).</summary>
    [JsonIgnore]
    public string? IpcIp { get; set; }

    [JsonIgnore]
    public int IpcPort { get; set; }

    /// <summary>Protocollo NVR→telecamera come lo codifica il firmware (0=Onvif, 1=I8, 21=I8H, 22=Rtsp, 25=SLINK).</summary>
    [JsonIgnore]
    public int IpcProtocol { get; set; }

    [JsonIgnore]
    public string IpcMac { get; set; } = string.Empty;
}

