using System.Collections.ObjectModel;
using System.Globalization;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CamelotView.ViewModels;

/// <summary>La configurazione iniziale si chiude: salvata («Salva e inizia») o rimandata («Configura più tardi»).</summary>
public sealed class FirstRunClosingEventArgs(bool saved) : EventArgs
{
    public bool Saved { get; } = saved;
}

/// <summary>
/// La configurazione iniziale: indirizzo, porte e credenziali del registratore, marca e modello
/// (i modelli di indirizzo RTSP), ricerca dei dispositivi in rete, prova di connessione con il
/// rilevamento dei canali, numero di telecamere.
///
/// I campi restano testo, come nelle Impostazioni: una porta non valida non è un errore a video,
/// si usa quella di prima o quella di serie (<see cref="SettingsInput"/>). La configurazione
/// ricevuta si scrive solo con «Salva e inizia», poi si chiede la chiusura
/// (<see cref="CloseRequested"/>); il salvataggio su file lo fa chi ha aperto la finestra.
///
/// Si crea e si usa dal thread dell'interfaccia. Le notizie della ricerca in rete nascono sui
/// thread del pool e tornano su questo thread attraverso <see cref="Progress{T}"/>, creati
/// all'avvio della ricerca (vedi <see cref="DiscoveryProgress"/>).
/// </summary>
public sealed partial class FirstRunViewModel : ObservableObject, IDisposable
{
    /// <summary>Il massimo di telecamere che si possono indicare a mano.</summary>
    public const int MaxCameras = 64;

    private readonly AppConfig _config;
    private readonly FirstRunEffects _effects;
    private CancellationTokenSource? _scanCts;

    /// <summary>
    /// Il modello scelto per ultimo. Una selezione vuota non lo cancella: la casella non la
    /// produce a mano, e si salva sempre l'ultimo modello visto dall'utente.
    /// </summary>
    private RtspTemplatePreset? _preset;

    /// <summary>Canali letti dal registratore (con i nomi veri) nell'ultima prova riuscita; null se non riuscita.</summary>
    private List<ChannelInfo>? _detected;

    public FirstRunViewModel(AppConfig config, FirstRunEffects effects)
    {
        _config = config;
        _effects = effects;

        // Prima i campi, poi il modello: la scelta del modello confronta la porta scritta con
        // quella della configurazione
        Ip = config.Nvr.Ip;
        RtspPort = config.Nvr.Port.ToString(CultureInfo.InvariantCulture);
        HttpPort = config.Nvr.HttpPort.ToString(CultureInfo.InvariantCulture);
        User = config.Nvr.Username;
        Password = config.Nvr.Password;
        CameraCount = config.Cameras.Count.ToString(CultureInfo.InvariantCulture);
        PresetNotes = ScanStatus = string.Empty;

        // Il primo modello (Comelit), quello di serie
        SelectedPreset = Presets[0];
    }

    /// <summary>Si chiede di chiudere la finestra: con la configurazione scritta o senza.</summary>
    public event EventHandler<FirstRunClosingEventArgs>? CloseRequested;

    /// <summary>«Salva e inizia» senza indirizzo: la finestra avvisa e resta aperta.</summary>
    public event EventHandler? AddressMissing;

    // ------------------------------------------------------------------ Campi

    [ObservableProperty]
    public partial string Ip { get; set; }

    [ObservableProperty]
    public partial string RtspPort { get; set; }

    [ObservableProperty]
    public partial string HttpPort { get; set; }

    [ObservableProperty]
    public partial string User { get; set; }

    /// <summary>
    /// La password come è scritta nel campo. Non avvisa dei cambiamenti: la casella della password
    /// non si collega ai dati, la finestra la copia di qua e di là a mano.
    /// </summary>
    public string Password { get; set; }

    /// <summary>Quante telecamere: lo scrive l'utente o lo compila una prova riuscita.</summary>
    [ObservableProperty]
    public partial string CameraCount { get; set; }

    public IReadOnlyList<RtspTemplatePreset> Presets { get; } = RtspTemplatePresets.All;

    [ObservableProperty]
    public partial RtspTemplatePreset? SelectedPreset { get; set; }

    [ObservableProperty]
    public partial string PresetNotes { get; private set; }

    // ------------------------------------------------------------------ Ricerca in rete

    /// <summary>Gli indirizzi trovati dall'ultima ricerca.</summary>
    public ObservableCollection<string> Devices { get; } = [];

    /// <summary>L'indirizzo scelto nell'elenco: finisce nel campo «Indirizzo IP».</summary>
    [ObservableProperty]
    public partial string? SelectedDevice { get; set; }

    /// <summary>Vero durante una ricerca: la barra di avanzamento si vede.</summary>
    [ObservableProperty]
    public partial bool IsScanning { get; private set; }

    /// <summary>Vero dalla prima ricerca in poi: l'elenco dei dispositivi si vede.</summary>
    [ObservableProperty]
    public partial bool HasScanned { get; private set; }

    [ObservableProperty]
    public partial int ScanPercent { get; private set; }

    [ObservableProperty]
    public partial string ScanStatus { get; private set; }

    // ------------------------------------------------------------------ Prova di connessione

    /// <summary>L'esito della prova di connessione.</summary>
    public OutcomeLine TestResult { get; } = new();

    /// <summary>Annulla una ricerca in corso (finestra chiusa).</summary>
    public void Dispose()
    {
        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = null;
    }

    partial void OnSelectedPresetChanged(RtspTemplatePreset? value)
    {
        if (value == null) return;

        var previous = _preset;
        _preset = value;
        PresetNotes = value.Notes;

        // All'apertura la porta è quella della configurazione e resta: una porta salvata diversa
        // da quella di serie è una scelta dell'utente. Dopo, la porta RTSP segue il modello solo
        // se era ancora quella del modello precedente
        if (previous != null && SettingsInput.TryParseInt(RtspPort, out var currentPort) && currentPort == previous.DefaultRtspPort)
            RtspPort = value.DefaultRtspPort.ToString(CultureInfo.InvariantCulture);
    }

    partial void OnSelectedDeviceChanged(string? value)
    {
        if (value != null) Ip = value;
    }

    /// <summary>
    /// «Cerca dispositivi in rete». Disattivato finché la ricerca è in corso; un errore che non sia
    /// l'annullamento arriva al gestore generale, come quando la ricerca era nel codice della finestra.
    /// </summary>
    [RelayCommand]
    private async Task ScanAsync()
    {
        IsScanning = true;
        HasScanned = true;
        ScanPercent = 0;
        Devices.Clear();

        _scanCts?.Cancel();
        _scanCts?.Dispose();
        var cts = _scanCts = new CancellationTokenSource();

        // Creati qui, sul thread dell'interfaccia: consegnano le notizie su questo thread
        var progress = new DiscoveryProgress(
            new Progress<string>(Devices.Add),
            new Progress<int>(percent => ScanPercent = percent),
            new Progress<string>(status => ScanStatus = status));
        try
        {
            await _effects.ScanNetwork(progress, cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Ricerca annullata (finestra chiusa)
        }
        finally
        {
            IsScanning = false;
        }
    }

    /// <summary>
    /// «Testa connessione e rileva canali»: un accesso al registratore (sessione chiusa sempre),
    /// i canali letti, poi la verifica del video sul primo canale, che risponde anche quando
    /// l'interfaccia web non c'è. Disattivato finché la prova è in corso.
    /// </summary>
    [RelayCommand]
    private async Task TestConnectionAsync()
    {
        var ip = Ip.Trim();
        if (ip.Length == 0)
        {
            TestResult.Failed(SetupText.TestNoAddress);
            return;
        }

        var target = Target(ip);
        TestResult.Progress(SetupText.TestInProgress);
        try
        {
            using var api = _effects.OpenRecorder(target);
            var (success, message) = await api.TestConnectionAsync();
            if (success)
            {
                await ReadChannelsAsync(api, message);
            }
            else
            {
                // Anche l'elenco: altrimenti «Salva e inizia» salverebbe i canali della prova
                // precedente, magari fatta su un altro indirizzo
                _detected = null;
                TestResult.Failed(message);
            }

            var video = await _effects.CheckVideo(target, FirstChannel, CancellationToken.None);
            TestResult.Append(Environment.NewLine + video);
        }
        catch (Exception ex) when (ExpectedFailures.IsDeviceRequest(ex))
        {
            Log.Warning("FirstRun", "Prova di connessione non riuscita", ex);
            _detected = null;
            TestResult.Failed(TextLookup.Format(SetupText.TestError, ex.Message));
        }
    }

    /// <summary>I canali del registratore: si configurano quelli con una telecamera associata, se il registratore lo dice.</summary>
    private async Task ReadChannelsAsync(NvrApiService api, string message)
    {
        var channels = await api.GetChannelsAsync();
        var bound = channels.Where(c => c.HasIpc).ToList();
        _detected = bound.Count > 0 ? bound : channels;

        var count = _detected.Count;
        if (count == 0)
        {
            TestResult.Succeeded(message);
            return;
        }

        CameraCount = count.ToString(CultureInfo.InvariantCulture);
        var outOf = bound.Count > 0 && bound.Count < channels.Count ? TextLookup.Format(SetupText.OutOfChannels, channels.Count) : string.Empty;
        TestResult.Succeeded(TextLookup.Format(SetupText.ChannelsToConfigure, message, count, outOf));
    }

    /// <summary>Il canale su cui si prova il video: il primo letto dal registratore, altrimenti il primo.</summary>
    private int FirstChannel => _detected is { Count: > 0 } list ? list[0].Channel : 1;

    /// <summary>
    /// Il registratore come risulta dai campi (non ancora salvati): porte 554 e 80 se non valide,
    /// i modelli di indirizzo del modello scelto.
    /// </summary>
    private AppConfig Target(string ip) => new()
    {
        Nvr = new NvrConfig
        {
            Ip = ip,
            Port = SettingsInput.TryParsePort(RtspPort, out var rtspPort) ? rtspPort : 554,
            HttpPort = SettingsInput.TryParsePort(HttpPort, out var httpPort) ? httpPort : 80,
            Username = User.Trim(),
            Password = Password
        },
        RtspUrlTemplate = _preset?.MainTemplate ?? _config.RtspUrlTemplate,
        RtspUrlTemplateSub = _preset?.SubTemplate ?? _config.RtspUrlTemplateSub
    };

    // ------------------------------------------------------------------ Chiusura

    /// <summary>
    /// «Salva e inizia»: senza indirizzo avvisa e non chiude; altrimenti scrive i campi nella
    /// configurazione ricevuta e chiede la chiusura con salvataggio.
    /// </summary>
    [RelayCommand]
    private void Start()
    {
        var ip = Ip.Trim();
        if (ip.Length == 0)
        {
            AddressMissing?.Invoke(this, EventArgs.Empty);
            return;
        }

        ApplyRecorder(ip);
        ApplyCameras();
        CloseRequested?.Invoke(this, new FirstRunClosingEventArgs(saved: true));
    }

    /// <summary>«Configura più tardi»: la configurazione non viene toccata.</summary>
    [RelayCommand]
    private void Skip() => CloseRequested?.Invoke(this, new FirstRunClosingEventArgs(saved: false));

    /// <summary>Indirizzo, porte (una non valida lascia quella di prima), credenziali e modelli di indirizzo.</summary>
    private void ApplyRecorder(string ip)
    {
        _config.Nvr.Ip = ip;
        if (SettingsInput.TryParsePort(RtspPort, out var rtspPort)) _config.Nvr.Port = rtspPort;
        if (SettingsInput.TryParsePort(HttpPort, out var httpPort)) _config.Nvr.HttpPort = httpPort;
        _config.Nvr.Username = User.Trim();
        _config.Nvr.Password = Password;

        if (_preset != null)
        {
            _config.RtspUrlTemplate = _preset.MainTemplate;
            _config.RtspUrlTemplateSub = _preset.SubTemplate;
        }
    }

    /// <summary>
    /// Le telecamere: l'elenco letto dal registratore, se la prova è riuscita (con i nomi veri);
    /// altrimenti il numero indicato a mano, perché i registratori di altre marche non rispondono
    /// alla prova. Un numero cambiato a mano dopo la prova vince sull'elenco. Un numero non valido
    /// (o oltre <see cref="MaxCameras"/>), o uguale alle telecamere che ci sono già, senza elenco
    /// letto, lascia l'elenco com'è.
    /// </summary>
    private void ApplyCameras()
    {
        int? typed = SettingsInput.TryParseChannelCount(CameraCount, out var count) ? count : null;
        if (_detected is { Count: > 0 } detected && (typed == null || typed == detected.Count))
            SetCameras(detected, fromRecorder: true);
        else if (typed is int manual && manual != _config.Cameras.Count)
            SetCameras(Enumerable.Range(1, manual).Select(i => new ChannelInfo { Channel = i, Name = $"Camera {i}" }).ToList(), fromRecorder: false);
    }

    private void SetCameras(List<ChannelInfo> channels, bool fromRecorder)
    {
        _config.Cameras = channels
            .Select((c, idx) => new CameraConfig
            {
                Channel = c.Channel,
                Name = string.IsNullOrWhiteSpace(c.Name) ? $"Camera {c.Channel}" : c.Name,
                // Il nome letto dal registratore si ricorda: finché l'utente non lo cambia, segue i cambi fatti là
                RecorderName = fromRecorder && !CameraListSync.IsDefaultName(c.Name, c.Channel) ? c.Name.Trim() : string.Empty,
                Enabled = true,
                Position = idx
            })
            .ToList();
        _config.Layout.FocusCamera = _config.Cameras[0].Channel;
    }
}
