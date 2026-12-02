using System.IO;
using CamelotView.Models;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// The Settings dependencies without effects on the PC: the fake recorder in place of the network,
/// and in place of video check, report, file opening, Windows startup entry and sound,
/// functions that remember the calls. Each one can be made to fail.
/// </summary>
internal sealed class FakeSettingsEffects
{
    public FakeNvrWeb Recorder { get; } = new();

    /// <summary>The video checks requested: the recorder (from the fields) and the channel.</summary>
    public List<(AppConfig Target, int Channel)> VideoChecks { get; } = [];
    public string VideoAnswer { get; set; } = "Video del canale 1: finto.";
    public Exception? VideoFailure { get; set; }

    public List<string> SavedReports { get; } = [];
    public string ReportPath { get; } = Path.Combine("finto", "diagnostica-nvr-1.txt");
    public Exception? SaveFailure { get; set; }

    public List<string> Opened { get; } = [];
    public Exception? OpenFailure { get; set; }

    /// <summary>The Windows startup entry, fake.</summary>
    public bool Autostart { get; set; }
    public List<bool> AutostartChanges { get; } = [];
    public string? AutostartFailure { get; set; }

    public List<(string File, int Volume)> Sounds { get; } = [];
    public string? SoundFailure { get; set; }

    public SettingsEffects Effects() => new(
        Recorder.Open,
        (target, channel, _) => CheckVideo(target, channel),
        SaveReport,
        Open,
        () => Autostart,
        SetAutostart,
        PlaySound);

    public SettingsViewModel Model() => new(Effects());

    private Task<string> CheckVideo(AppConfig target, int channel)
    {
        VideoChecks.Add((target, channel));
        if (VideoFailure != null) throw VideoFailure;
        return Task.FromResult(VideoAnswer);
    }

    private Task<string> SaveReport(string report)
    {
        if (SaveFailure != null) throw SaveFailure;
        SavedReports.Add(report);
        return Task.FromResult(ReportPath);
    }

    private void Open(string path)
    {
        if (OpenFailure != null) throw OpenFailure;
        Opened.Add(path);
    }

    private string? SetAutostart(bool enable)
    {
        AutostartChanges.Add(enable);
        if (AutostartFailure == null) Autostart = enable;
        return AutostartFailure;
    }

    private string? PlaySound(string file, int volume)
    {
        Sounds.Add((file, volume));
        return SoundFailure;
    }

    /// <summary>
    /// An invented installation: the fake recorder (192.0.2.10) and two cameras, one with the default
    /// name and one with name, direct IP and options chosen by the user. Every field has a value
    /// different from the default, so a wrong write shows.
    /// </summary>
    public static AppConfig Config()
    {
        var config = FakeNvrWeb.Config();
        config.Nvr.Port = 554;
        config.RtspUrlTemplate = "rtsp://{username}:{password}@{ip}:{port}/ch{channel:D2}.264";
        config.RtspUrlTemplateSub = "rtsp://{username}:{password}@{ip}:{port}/ch{channel:D2}_sub.264";
        config.RtspPlaybackTemplate = "rtsp://{username}:{password}@{ip}:{port}/recording?ch={channel}&stream=0&start={start}&stop={stop}";
        config.MotionDetectionMode = "metadata";
        config.MotionSound = new MotionSoundConfig { Enabled = true, File = "avviso.wav", Volume = 60, MinIntervalSeconds = 20 };
        config.AutostartDelaySeconds = 45;
        config.StartFullscreen = true;
        config.HardwareDecoding = false;
        config.TitleBarAtBottom = true;
        config.ScheduledExit = new ScheduledExitConfig { Enabled = true, Time = "23:30", ShutdownPc = true };
        config.Cameras.Add(new CameraConfig { Channel = 1, Name = "Camera 1", Position = 0 });
        config.Cameras.Add(new CameraConfig
        {
            Channel = 3,
            Name = "Magazzino",
            RecorderName = "Magazzino",
            Position = 1,
            Enabled = false,
            MotionDetectionEnabled = false,
            Quality = "Sub",
            MotionSensitivity = 0.01,
            DirectIp = "192.0.2.13"
        });
        return config;
    }
}
