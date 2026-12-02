using CamelotView.Localization;

namespace CamelotView.Models;

/// <summary>
/// RTSP URL template preset for a manufacturer/family of devices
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
/// Known presets for the main manufacturers of NVRs and IP cameras.
/// Placeholders: {username} {password} {ip} {port} {channel} {channel:D2}.
/// Hikvision NVR note: the stream ID is channel*100+1/2, which for channels 1-99
/// equals the concatenation {channel}01 / {channel}02.
/// Sources: official documentation of the manufacturers (see COMPATIBILITY.md)
/// </summary>
public static class RtspTemplatePresets
{
    /// <summary>
    /// The presets, with names and notes in the interface language: a new list on every read
    /// (whoever shows it reads it once and keeps that).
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

    /// <summary>The name of a preset for a camera connected on its own, without a recorder.</summary>
    private static string SingleCamera(string manufacturer) => TextLookup.Format(SettingsText.PresetSingleCamera, manufacturer);

    private static string Camera(string manufacturer) => TextLookup.Format(SettingsText.PresetCamera, manufacturer);
}
