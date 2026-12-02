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
    public static readonly IReadOnlyList<RtspTemplatePreset> All = new List<RtspTemplatePreset>
    {
        new("Comelit / antsvision (NVR)",
            "rtsp://{username}:{password}@{ip}:{port}/ch{channel:D2}.264",
            "rtsp://{username}:{password}@{ip}:{port}/ch{channel:D2}_sub.264",
            554,
            "Default Camelot View 101 (testato su IPNVR116D)"),

        new("Hikvision / HiLook / Annke (NVR)",
            "rtsp://{username}:{password}@{ip}:{port}/Streaming/Channels/{channel}01",
            "rtsp://{username}:{password}@{ip}:{port}/Streaming/Channels/{channel}02",
            554,
            "Abilitare RTSP su Configurazione > Rete"),

        new("Hikvision (telecamera singola)",
            "rtsp://{username}:{password}@{ip}:{port}/Streaming/Channels/101",
            "rtsp://{username}:{password}@{ip}:{port}/Streaming/Channels/102",
            554,
            "Canale fisso 1"),

        new("Dahua / Amcrest / Lorex (NVR)",
            "rtsp://{username}:{password}@{ip}:{port}/cam/realmonitor?channel={channel}&subtype=0",
            "rtsp://{username}:{password}@{ip}:{port}/cam/realmonitor?channel={channel}&subtype=1",
            554,
            "Alcuni Lorex montano firmware Hikvision: in caso provare quel preset"),

        new("Dahua / Imou (telecamera singola)",
            "rtsp://{username}:{password}@{ip}:{port}/cam/realmonitor?channel=1&subtype=0",
            "rtsp://{username}:{password}@{ip}:{port}/cam/realmonitor?channel=1&subtype=1",
            554,
            "Imou: abilitare RTSP dall'app Imou Life"),

        new("Reolink (NVR)",
            "rtsp://{username}:{password}@{ip}:{port}/Preview_{channel:D2}_main",
            "rtsp://{username}:{password}@{ip}:{port}/Preview_{channel:D2}_sub",
            554,
            "Evitare caratteri speciali nella password"),

        new("Reolink (telecamera singola)",
            "rtsp://{username}:{password}@{ip}:{port}/Preview_01_main",
            "rtsp://{username}:{password}@{ip}:{port}/Preview_01_sub",
            554,
            ""),

        new("Uniview / UNV (NVR)",
            "rtsp://{username}:{password}@{ip}:{port}/unicast/c{channel}/s0/live",
            "rtsp://{username}:{password}@{ip}:{port}/unicast/c{channel}/s1/live",
            554,
            ""),

        new("Uniview / UNV (telecamera singola)",
            "rtsp://{username}:{password}@{ip}:{port}/media/video1",
            "rtsp://{username}:{password}@{ip}:{port}/media/video2",
            554,
            ""),

        new("TP-Link Tapo / VIGI (telecamera)",
            "rtsp://{username}:{password}@{ip}:{port}/stream1",
            "rtsp://{username}:{password}@{ip}:{port}/stream2",
            554,
            "Tapo: creare un \"Camera Account\" dedicato nell'app"),

        new("TP-Link VIGI (NVR)",
            "rtsp://{username}:{password}@{ip}:{port}/live/{channel}/1/avm",
            "rtsp://{username}:{password}@{ip}:{port}/live/{channel}/2/avm",
            554,
            ""),

        new("Foscam (telecamera)",
            "rtsp://{username}:{password}@{ip}:{port}/videoMain",
            "rtsp://{username}:{password}@{ip}:{port}/videoSub",
            88,
            "Attenzione: porta RTSP di default 88 (non 554)"),

        new("Axis (telecamera)",
            "rtsp://{username}:{password}@{ip}:{port}/axis-media/media.amp",
            "rtsp://{username}:{password}@{ip}:{port}/axis-media/media.amp?resolution=640x480",
            554,
            "Il substream è parametrico (resolution/streamprofile)"),

        new("Vivotek (telecamera)",
            "rtsp://{username}:{password}@{ip}:{port}/live.sdp",
            "rtsp://{username}:{password}@{ip}:{port}/live2.sdp",
            554,
            "Firmware recenti dopo factory reset: live1s1.sdp"),
    };
}
