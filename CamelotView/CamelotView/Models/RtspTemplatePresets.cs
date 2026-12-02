using CamelotView.Localization;

namespace CamelotView.Models;

/// <summary>
/// Preset di template URL RTSP per un produttore/famiglia di dispositivi
/// </summary>
public class RtspTemplatePreset
{
    public string Name { get; }
    public string MainTemplate { get; }
    public string SubTemplate { get; }
    public int DefaultRtspPort { get; }
    public string Notes { get; }

    public RtspTemplatePreset(string name, string mainTemplate, string subTemplate,
        int defaultRtspPort, string notes)
    {
        Name = name;
        MainTemplate = mainTemplate;
        SubTemplate = subTemplate;
        DefaultRtspPort = defaultRtspPort;
        Notes = notes;
    }

    public override string ToString() => Name;
}

/// <summary>
/// Preset noti per i principali produttori di NVR e telecamere IP.
/// Placeholder: {username} {password} {ip} {port} {channel} {channel:D2}.
/// Nota Hikvision NVR: l'ID stream è canale*100+1/2, che per canali 1-99
/// equivale alla concatenazione {channel}01 / {channel}02.
/// Fonti: documentazione ufficiale dei produttori (vedi COMPATIBILITY.md)
/// </summary>
public static class RtspTemplatePresets
{
    /// <summary>
    /// I preset, con nomi e note nella lingua dell'interfaccia: un elenco nuovo a ogni lettura
    /// (chi lo mostra lo legge una volta e tiene quello).
    /// </summary>
    public static IReadOnlyList<RtspTemplatePreset> All => new List<RtspTemplatePreset>
    {
        new("Comelit / antsvision (NVR)",
            "rtsp://{username}:{password}@{ip}:{port}/ch{channel:D2}.264",
            "rtsp://{username}:{password}@{ip}:{port}/ch{channel:D2}_sub.264",
            554,
            SettingsText.PresetNoteComelit),

        new("Hikvision / HiLook / Annke (NVR)",
            "rtsp://{username}:{password}@{ip}:{port}/Streaming/Channels/{channel}01",
            "rtsp://{username}:{password}@{ip}:{port}/Streaming/Channels/{channel}02",
            554,
            SettingsText.PresetNoteHikvision),

        new(SingleCamera("Hikvision"),
            "rtsp://{username}:{password}@{ip}:{port}/Streaming/Channels/101",
            "rtsp://{username}:{password}@{ip}:{port}/Streaming/Channels/102",
            554,
            SettingsText.PresetNoteHikvisionCamera),

        new("Dahua / Amcrest / Lorex (NVR)",
            "rtsp://{username}:{password}@{ip}:{port}/cam/realmonitor?channel={channel}&subtype=0",
            "rtsp://{username}:{password}@{ip}:{port}/cam/realmonitor?channel={channel}&subtype=1",
            554,
            SettingsText.PresetNoteLorex),

        new(SingleCamera("Dahua / Imou"),
            "rtsp://{username}:{password}@{ip}:{port}/cam/realmonitor?channel=1&subtype=0",
            "rtsp://{username}:{password}@{ip}:{port}/cam/realmonitor?channel=1&subtype=1",
            554,
            SettingsText.PresetNoteImou),

        new("Reolink (NVR)",
            "rtsp://{username}:{password}@{ip}:{port}/Preview_{channel:D2}_main",
            "rtsp://{username}:{password}@{ip}:{port}/Preview_{channel:D2}_sub",
            554,
            SettingsText.PresetNoteReolink),

        new(SingleCamera("Reolink"),
            "rtsp://{username}:{password}@{ip}:{port}/Preview_01_main",
            "rtsp://{username}:{password}@{ip}:{port}/Preview_01_sub",
            554,
            ""),

        new("Uniview / UNV (NVR)",
            "rtsp://{username}:{password}@{ip}:{port}/unicast/c{channel}/s0/live",
            "rtsp://{username}:{password}@{ip}:{port}/unicast/c{channel}/s1/live",
            554,
            ""),

        new(SingleCamera("Uniview / UNV"),
            "rtsp://{username}:{password}@{ip}:{port}/media/video1",
            "rtsp://{username}:{password}@{ip}:{port}/media/video2",
            554,
            ""),

        new(Camera("TP-Link Tapo / VIGI"),
            "rtsp://{username}:{password}@{ip}:{port}/stream1",
            "rtsp://{username}:{password}@{ip}:{port}/stream2",
            554,
            SettingsText.PresetNoteTapo),

        new("TP-Link VIGI (NVR)",
            "rtsp://{username}:{password}@{ip}:{port}/live/{channel}/1/avm",
            "rtsp://{username}:{password}@{ip}:{port}/live/{channel}/2/avm",
            554,
            ""),

        new(Camera("Foscam"),
            "rtsp://{username}:{password}@{ip}:{port}/videoMain",
            "rtsp://{username}:{password}@{ip}:{port}/videoSub",
            88,
            SettingsText.PresetNoteFoscam),

        new(Camera("Axis"),
            "rtsp://{username}:{password}@{ip}:{port}/axis-media/media.amp",
            "rtsp://{username}:{password}@{ip}:{port}/axis-media/media.amp?resolution=640x480",
            554,
            SettingsText.PresetNoteAxis),

        new(Camera("Vivotek"),
            "rtsp://{username}:{password}@{ip}:{port}/live.sdp",
            "rtsp://{username}:{password}@{ip}:{port}/live2.sdp",
            554,
            SettingsText.PresetNoteVivotek),
    };

    /// <summary>Il nome di un preset per una telecamera collegata da sola, senza registratore.</summary>
    private static string SingleCamera(string manufacturer) => TextLookup.Format(SettingsText.PresetSingleCamera, manufacturer);

    private static string Camera(string manufacturer) => TextLookup.Format(SettingsText.PresetCamera, manufacturer);
}
