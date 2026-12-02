using System.IO;
using CamelotView.Models;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// Le dipendenze delle Impostazioni senza effetti sul PC: il finto registratore al posto della rete,
/// e al posto di verifica del video, rapporto, apertura di file, Esecuzione automatica e suono
/// funzioni che ricordano le chiamate. Ognuna si può far fallire.
/// </summary>
internal sealed class FakeSettingsEffects
{
    public FakeNvrWeb Recorder { get; } = new();

    /// <summary>Le verifiche del video chieste: il registratore (dai campi) e il canale.</summary>
    public List<(AppConfig Target, int Channel)> VideoChecks { get; } = [];
    public string VideoAnswer { get; set; } = "Video del canale 1: finto.";
    public Exception? VideoFailure { get; set; }

    public List<string> SavedReports { get; } = [];
    public string ReportPath { get; } = Path.Combine("finto", "diagnostica-nvr-1.txt");
    public Exception? SaveFailure { get; set; }

    public List<string> Opened { get; } = [];
    public Exception? OpenFailure { get; set; }

    /// <summary>Il collegamento in Esecuzione automatica, finto.</summary>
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
    /// Un impianto inventato: il finto registratore (192.0.2.10) e due telecamere, una con il nome
    /// di serie e una con nome, IP diretto e opzioni scelte dall'utente. Ogni campo ha un valore
    /// diverso da quello di serie, così una scrittura sbagliata si vede.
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
