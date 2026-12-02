using System.Globalization;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CamelotView.ViewModels;

/// <summary>Le Impostazioni si chiudono: con o senza salvataggio.</summary>
public sealed class SettingsCloseEventArgs(bool save, bool nvrChanged, bool stayOpen = false) : EventArgs
{
    public bool Save { get; } = save;

    /// <summary>True per «Salva»: si salva e si resta nelle Impostazioni.</summary>
    public bool StayOpen { get; } = stayOpen;

    /// <summary>True se la configurazione NVR (ip/porte/credenziali/canali/template) è cambiata.</summary>
    public bool NvrChanged { get; } = nvrChanged;
}

/// <summary>Il campo che ha fermato un salvataggio: la vista ci porta l'utente (scheda e fuoco).</summary>
public enum SettingsField
{
    ScheduledExitTime,
    DirectIp,
}

public sealed class SettingsRejectedEventArgs(SettingsField field) : EventArgs
{
    public SettingsField Field { get; } = field;
}

/// <summary>Una voce della scelta della lingua: il codice da scrivere nella configurazione (null = come Windows) e il nome a video.</summary>
public sealed record LanguageOption(string? Code, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// La pagina «Impostazioni»: una copia di lavoro della configurazione, divisa nelle schede NVR,
/// Telecamere (<see cref="CameraList"/>), Rilevamento movimento, Avvio e chiusura, Avanzate.
///
/// La regola della pagina: <b>vale da «Salva», con «Annulla» non cambia niente</b>. Il modello
/// copia i valori con <see cref="Load"/> e li scrive nella configurazione solo con
/// <see cref="SaveTo"/>, che la vista chiama dopo la chiusura con salvataggio. I campi numerici
/// restano testo: un valore non valido non è un errore a video, al salvataggio resta quello di
/// prima (convalida tollerante, <see cref="SettingsInput"/>).
///
/// I comandi verso il registratore stanno in <see cref="Recorder"/>. Si usa dal thread
/// dell'interfaccia.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsEffects _effects;
    private AppConfig? _original;

    public SettingsViewModel(SettingsEffects effects)
    {
        _effects = effects;
        CameraList = new CameraListViewModel();
        Recorder = new RecorderCommandsViewModel(effects, CameraList, RecorderTarget);

        NvrIp = NvrRtspPort = NvrHttpPort = NvrUser = string.Empty;
        UrlTemplateMain = UrlTemplateSub = UrlTemplatePlayback = string.Empty;
        MotionMode = "metadata";
        SoundFile = SoundInterval = SoundMessage = string.Empty;
        AutostartDelay = AutostartError = string.Empty;
        ScheduledExitTime = string.Empty;
        PresetNotes = string.Empty;

        // «Come Windows», poi le lingue dell'interfaccia, ognuna con il nome nella sua lingua
        Languages = [new LanguageOption(null, SettingsText.LanguageSameAsWindows), .. AppLanguage.Supported.Select(code => new LanguageOption(code, NativeName(code)))];
        SelectedLanguage = Languages[0];
    }

    /// <summary>Si chiede di chiudere le Impostazioni («Salva» accettato o «Annulla»).</summary>
    public event EventHandler<SettingsCloseEventArgs>? CloseRequested;

    /// <summary>«Salva» rifiutato: il campo da correggere.</summary>
    public event EventHandler<SettingsRejectedEventArgs>? SaveRejected;

    public CameraListViewModel CameraList { get; }

    public RecorderCommandsViewModel Recorder { get; }

    // ------------------------------------------------------------------ NVR

    [ObservableProperty]
    public partial string NvrIp { get; set; }

    [ObservableProperty]
    public partial string NvrRtspPort { get; set; }

    [ObservableProperty]
    public partial string NvrHttpPort { get; set; }

    [ObservableProperty]
    public partial string NvrUser { get; set; }

    /// <summary>
    /// La password come è scritta nel campo. Non avvisa dei cambiamenti: la casella della password
    /// non si collega ai dati, la vista la copia di qua e di là a mano.
    /// </summary>
    public string NvrPassword { get; set; } = string.Empty;

    // ------------------------------------------------------------------ Rilevamento movimento

    /// <summary>«metadata» (eventi del registratore) o «pixel» (analisi dei fotogrammi): il Tag delle voci.</summary>
    [ObservableProperty]
    public partial string MotionMode { get; set; }

    [ObservableProperty]
    public partial bool SoundEnabled { get; set; }

    /// <summary>Percorso del file WAV; vuoto = suono predefinito.</summary>
    [ObservableProperty]
    public partial string SoundFile { get; set; }

    [ObservableProperty]
    public partial double SoundVolume { get; set; }

    /// <summary>Secondi minimi fra due avvisi, come testo.</summary>
    [ObservableProperty]
    public partial string SoundInterval { get; set; }

    /// <summary>Perché la prova del suono non è riuscita; vuoto = nessun errore.</summary>
    [ObservableProperty]
    public partial string SoundMessage { get; private set; }

    // ------------------------------------------------------------------ Avvio e chiusura

    /// <summary>Le voci della scelta della lingua: «Come Windows» e poi <see cref="AppLanguage.Supported"/>.</summary>
    public IReadOnlyList<LanguageOption> Languages { get; }

    /// <summary>La lingua scelta; vale dal prossimo avvio. Null conta come «Come Windows».</summary>
    [ObservableProperty]
    public partial LanguageOption? SelectedLanguage { get; set; }

    [ObservableProperty]
    public partial bool AutostartEnabled { get; set; }

    [ObservableProperty]
    public partial string AutostartDelay { get; set; }

    /// <summary>Il collegamento in Esecuzione automatica non è stato cambiato: il motivo. Vuoto = nessun errore.</summary>
    [ObservableProperty]
    public partial string AutostartError { get; private set; }

    [ObservableProperty]
    public partial bool StartFullscreen { get; set; }

    [ObservableProperty]
    public partial bool HardwareDecoding { get; set; }

    [ObservableProperty]
    public partial bool TitleBarAtBottom { get; set; }

    /// <summary>La chiusura programmata; spenta, orario e «Spegni anche il PC» restano disattivati.</summary>
    [ObservableProperty]
    public partial bool ScheduledExitEnabled { get; set; }

    [ObservableProperty]
    public partial string ScheduledExitTime { get; set; }

    [ObservableProperty]
    public partial bool ShutdownPc { get; set; }

    /// <summary>
    /// Mostra «Orario non valido»: si aggiorna mentre si scrive l'orario e quando «Salva» lo
    /// rifiuta; all'apertura è spento.
    /// </summary>
    [ObservableProperty]
    public partial bool ShowScheduledExitTimeError { get; private set; }

    // ------------------------------------------------------------------ Avanzate

    public IReadOnlyList<RtspTemplatePreset> Presets { get; } = RtspTemplatePresets.All;

    /// <summary>Il preset scelto: sceglierlo riempie i modelli di URL. All'apertura nessuno.</summary>
    [ObservableProperty]
    public partial RtspTemplatePreset? SelectedPreset { get; set; }

    [ObservableProperty]
    public partial string PresetNotes { get; private set; }

    [ObservableProperty]
    public partial string UrlTemplateMain { get; set; }

    [ObservableProperty]
    public partial string UrlTemplateSub { get; set; }

    [ObservableProperty]
    public partial string UrlTemplatePlayback { get; set; }

    // ------------------------------------------------------------------ Caricamento e salvataggio

    /// <summary>Copia la configurazione nei campi. La configurazione non viene toccata.</summary>
    public void Load(AppConfig config)
    {
        _original = config;
        CameraList.Load(config);
        Recorder.Reset();

        NvrIp = config.Nvr.Ip;
        NvrRtspPort = config.Nvr.Port.ToString(CultureInfo.InvariantCulture);
        NvrHttpPort = config.Nvr.HttpPort.ToString(CultureInfo.InvariantCulture);
        NvrUser = config.Nvr.Username;
        NvrPassword = config.Nvr.Password;
        UrlTemplateMain = config.RtspUrlTemplate;
        UrlTemplateSub = config.RtspUrlTemplateSub;
        UrlTemplatePlayback = config.RtspPlaybackTemplate;

        MotionMode = string.Equals(config.MotionDetectionMode, "pixel", StringComparison.OrdinalIgnoreCase) ? "pixel" : "metadata";
        SoundEnabled = config.MotionSound.Enabled;
        SoundFile = config.MotionSound.File;
        SoundVolume = Math.Clamp(config.MotionSound.Volume, 0, MotionSoundService.MaxVolume);
        SoundInterval = config.MotionSound.MinIntervalSeconds.ToString(CultureInfo.InvariantCulture);
        SoundMessage = string.Empty;

        // Un valore sconosciuto (o «auto») nel file vale «Come Windows»
        var language = AppLanguage.Normalize(config.Language);
        SelectedLanguage = Languages.FirstOrDefault(o => o.Code == language) ?? Languages[0];
        AutostartEnabled = _effects.IsAutostartEnabled();
        AutostartDelay = config.AutostartDelaySeconds.ToString(CultureInfo.InvariantCulture);
        AutostartError = string.Empty;
        StartFullscreen = config.StartFullscreen;
        TitleBarAtBottom = config.TitleBarAtBottom;
        HardwareDecoding = config.HardwareDecoding;
        ScheduledExitEnabled = config.ScheduledExit.Enabled;
        ScheduledExitTime = config.ScheduledExit.Time;
        ShutdownPc = config.ScheduledExit.ShutdownPc;
        ShowScheduledExitTimeError = false;

        // Non mostrare un preset stantio: l'utente sceglie esplicitamente
        SelectedPreset = null;
        PresetNotes = string.Empty;
    }

    /// <summary>
    /// Scrive i campi nella configurazione (chiamata dopo la chiusura con «Salva»). Ritorna true se
    /// la configurazione NVR (ip/porte/credenziali/canali/template) è cambiata.
    /// </summary>
    public bool SaveTo(AppConfig config)
    {
        // Il confronto va fatto PRIMA di scrivere i valori
        var nvrChanged = IsNvrChanged(config);

        config.Nvr.Ip = NvrIp.Trim();
        config.Nvr.Username = NvrUser.Trim();
        config.Nvr.Password = NvrPassword;
        if (SettingsInput.TryParsePort(NvrRtspPort, out var rtspPort)) config.Nvr.Port = rtspPort;
        if (SettingsInput.TryParsePort(NvrHttpPort, out var httpPort)) config.Nvr.HttpPort = httpPort;

        // Template: vuoti restano vuoti, il ripiego lo fa AppConfig.GetRtspUrl
        config.RtspUrlTemplate = UrlTemplateMain.Trim();
        config.RtspUrlTemplateSub = UrlTemplateSub.Trim();
        config.RtspPlaybackTemplate = UrlTemplatePlayback.Trim();

        config.MotionDetectionMode = MotionMode == "pixel" ? "pixel" : "metadata";

        // Avviso sonoro (intervallo non valido: resta quello di prima)
        config.MotionSound.Enabled = SoundEnabled;
        config.MotionSound.File = SoundFile.Trim();
        config.MotionSound.Volume = (int)Math.Round(SoundVolume);
        if (SettingsInput.TryParseInt(SoundInterval, out var soundInterval))
            config.MotionSound.MinIntervalSeconds = Math.Clamp(soundInterval, 0, 3600);

        SaveStartup(config);

        // Telecamere: elenco, opzioni e numero di canali (un riallineamento al registratore può
        // aver aggiunto o tolto canali anche in mezzo alla numerazione)
        CameraList.ApplyTo(config);
        return nvrChanged;
    }

    /// <summary>Avvio con Windows, tutto schermo, aspetto dei riquadri e chiusura programmata.</summary>
    private void SaveStartup(AppConfig config)
    {
        // Lingua: si scrive solo se la scelta è cambiata, così un valore che vale già
        // «Come Windows» («auto», sconosciuto) resta com'è nel file
        var language = SelectedLanguage?.Code;
        if (language != AppLanguage.Normalize(config.Language))
            config.Language = language;

        if (SettingsInput.TryParseInt(AutostartDelay, out var delay))
            config.AutostartDelaySeconds = Math.Clamp(delay, 0, 600);

        // Avvio automatico: collegamento in Esecuzione automatica (indipendente dal tutto schermo)
        if (AutostartEnabled != _effects.IsAutostartEnabled())
        {
            var error = _effects.SetAutostart(AutostartEnabled);
            if (error != null) AutostartError = TextLookup.Format(SettingsText.AutostartNotChanged, error);
        }

        config.StartFullscreen = StartFullscreen;
        config.TitleBarAtBottom = TitleBarAtBottom;
        config.HardwareDecoding = HardwareDecoding;
        config.ScheduledExit.ShutdownPc = ShutdownPc;
        if (ScheduledExitConfig.TryParseTime(ScheduledExitTime, out var exitTime))
        {
            config.ScheduledExit.Time = $"{exitTime.Hours:D2}:{exitTime.Minutes:D2}";
            config.ScheduledExit.Enabled = ScheduledExitEnabled;
        }
        else
        {
            // Orario non valido: non si attiva una chiusura a orario ignoto
            // («Salva» blocca già il salvataggio, questa è una rete di sicurezza)
            if (ScheduledExitEnabled)
                Log.Warning("Settings", $"Orario chiusura programmata non valido «{ScheduledExitTime}»: pianificazione disattivata");
            config.ScheduledExit.Enabled = false;
        }
    }

    /// <summary>
    /// Vero se i campi del registratore (indirizzo, porte, credenziali, modelli di URL del video,
    /// canali) sono diversi dalla configurazione data. Il modello di URL della riproduzione non conta.
    /// </summary>
    private bool IsNvrChanged(AppConfig config)
    {
        if (NvrIp.Trim() != config.Nvr.Ip) return true;
        if (NvrUser.Trim() != config.Nvr.Username) return true;
        if (NvrPassword != config.Nvr.Password) return true;

        if (SettingsInput.TryParsePort(NvrRtspPort, out var rtspPort) && rtspPort != config.Nvr.Port) return true;
        if (SettingsInput.TryParsePort(NvrHttpPort, out var httpPort) && httpPort != config.Nvr.HttpPort) return true;

        if (UrlTemplateMain.Trim() != config.RtspUrlTemplate) return true;
        if (UrlTemplateSub.Trim() != config.RtspUrlTemplateSub) return true;

        return CameraList.ChannelsDifferFrom(config);
    }

    /// <summary>Il nome di una lingua nella lingua stessa, con l'iniziale maiuscola («English», «Italiano»).</summary>
    private static string NativeName(string code)
    {
        var culture = CultureInfo.GetCultureInfo(code);
        var name = culture.NativeName;
        return name.Length == 0 ? code : culture.TextInfo.ToUpper(name[0]) + name[1..];
    }

    /// <summary>Il registratore come risulta dai campi, per i comandi che ci parlano.</summary>
    private AppConfig RecorderTarget() => new()
    {
        Nvr = new NvrConfig
        {
            Ip = NvrIp.Trim(),
            Port = SettingsInput.TryParsePort(NvrRtspPort, out var rtspPort) ? rtspPort : 554,
            HttpPort = SettingsInput.TryParsePort(NvrHttpPort, out var httpPort) ? httpPort : 80,
            Username = NvrUser.Trim(),
            Password = NvrPassword
        },
        RtspUrlTemplate = UrlTemplateMain.Trim(),
        RtspUrlTemplateSub = UrlTemplateSub.Trim()
    };

    /// <summary>Vero se l'orario è valido oppure se la chiusura programmata è spenta (il campo non si usa).</summary>
    private bool IsScheduledTimeValid() =>
        !ScheduledExitEnabled || ScheduledExitConfig.TryParseTime(ScheduledExitTime, out _);

    partial void OnScheduledExitTimeChanged(string value) => ShowScheduledExitTimeError = !IsScheduledTimeValid();

    partial void OnSelectedPresetChanged(RtspTemplatePreset? value)
    {
        if (value == null) return;

        UrlTemplateMain = value.MainTemplate;
        UrlTemplateSub = value.SubTemplate;
        PresetNotes = value.Notes;

        // La porta RTSP cambia solo se il preset ne vuole un'altra (caso Foscam: 88)
        if (SettingsInput.TryParsePort(NvrRtspPort, out var currentPort) && currentPort != value.DefaultRtspPort)
            NvrRtspPort = value.DefaultRtspPort.ToString(CultureInfo.InvariantCulture);
    }

    // ------------------------------------------------------------------ Comandi

    /// <summary>
    /// «Salva e torna al live»: rifiutato se l'orario della chiusura programmata o un IP diretto
    /// non sono validi (la vista porta al campo); altrimenti chiede la chiusura con salvataggio.
    /// </summary>
    [RelayCommand]
    private void Save() => RequestSave(stayOpen: false);

    /// <summary>«Salva»: come sopra, ma restando nelle Impostazioni.</summary>
    [RelayCommand]
    private void Apply() => RequestSave(stayOpen: true);

    private void RequestSave(bool stayOpen)
    {
        if (!IsScheduledTimeValid())
        {
            ShowScheduledExitTimeError = true;
            SaveRejected?.Invoke(this, new SettingsRejectedEventArgs(SettingsField.ScheduledExitTime));
            return;
        }

        if (!CameraList.ValidateDirectAddresses())
        {
            SaveRejected?.Invoke(this, new SettingsRejectedEventArgs(SettingsField.DirectIp));
            return;
        }

        // Qui non si salva (lo fa chi riceve l'evento, con SaveTo): si confrontano solo i campi
        // con la configurazione ricevuta da Load
        var nvrChanged = _original != null && IsNvrChanged(_original);
        CloseRequested?.Invoke(this, new SettingsCloseEventArgs(true, nvrChanged, stayOpen));
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(this, new SettingsCloseEventArgs(false, false));

    [RelayCommand]
    private void OpenLogs()
    {
        try
        {
            _effects.OpenWithShell(Log.LogDirectory);
        }
        catch (Exception ex) when (ExpectedFailures.IsProcessStart(ex))
        {
            Log.Warning("Settings", $"Impossibile aprire la cartella log: {ex.Message}");
        }
    }

    /// <summary>«Prova»: il suono indicato nel campo al volume del cursore, anche con l'avviso spento.</summary>
    [RelayCommand]
    private void TestSound() =>
        SoundMessage = _effects.PlaySoundPreview(SoundFile, (int)Math.Round(SoundVolume)) ?? string.Empty;

    /// <summary>«Predefinito»: torna al suono incorporato nell'applicazione.</summary>
    [RelayCommand]
    private void DefaultSound() => ChooseSoundFile(string.Empty);

    /// <summary>Il file scelto con «Sfoglia…» (la finestra di scelta la apre la vista).</summary>
    public void ChooseSoundFile(string path)
    {
        SoundFile = path;
        SoundMessage = string.Empty;
    }
}
