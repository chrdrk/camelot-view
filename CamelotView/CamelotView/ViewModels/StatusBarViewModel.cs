using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>Il pallino della barra di stato: come stanno i flussi delle telecamere a video.</summary>
public enum StreamHealth
{
    /// <summary>Nessuna telecamera a video.</summary>
    Idle,
    /// <summary>Almeno un flusso in errore.</summary>
    Error,
    /// <summary>Tutti i flussi a video sono collegati.</summary>
    AllConnected,
    /// <summary>Qualche flusso non è ancora collegato, nessuno in errore.</summary>
    Partial,
}

/// <summary>
/// La parte destra della barra di stato della finestra principale: a che cosa è collegato il
/// programma, quanti flussi a video sono collegati, l'ultimo movimento. Tiene l'ultimo stato noto
/// di ogni canale; quali canali sono a video lo dice la finestra, che ha i riquadri.
///
/// Si crea e si usa dal thread dell'interfaccia: gli stati dei flussi arrivano da LibVLC e la
/// finestra li passa di qui dopo averli portati sul suo thread.
/// </summary>
public sealed partial class StatusBarViewModel : ObservableObject
{
    private readonly AppConfig _config;
    private readonly Dictionary<int, CameraStatus> _streams = new();

    public StatusBarViewModel(AppConfig config)
    {
        _config = config;
        ConnectionText = ConnectionLabel;
        MotionText = string.Empty;
    }

    /// <summary>Scritta accanto al pallino: la sorgente e, con telecamere a video, «collegati/a video stream».</summary>
    [ObservableProperty]
    public partial string ConnectionText { get; private set; }

    /// <summary>Il colore del pallino, come dato: lo traduce la finestra con i pennelli del tema.</summary>
    [ObservableProperty]
    public partial StreamHealth Health { get; private set; }

    /// <summary>Ultimo movimento: durante il movimento in evidenza, dopo in grigio.</summary>
    [ObservableProperty]
    public partial string MotionText { get; private set; }

    /// <summary>Vero finché il movimento dell'ultimo evento è in corso.</summary>
    [ObservableProperty]
    public partial bool IsMotionActive { get; private set; }

    /// <summary>A che cosa è collegato il programma.</summary>
    public string ConnectionLabel =>
        !string.IsNullOrWhiteSpace(_config.Nvr.Ip) ? $"NVR {_config.Nvr.Ip}"
        : _config.IsConfigured ? LiveText.ConnectionDirectCameras
        : LiveText.ConnectionNotConfigured;

    /// <summary>Configurazione cambiata: la scritta torna alla sola sorgente, finché non arriva il conto dei flussi.</summary>
    public void ResetConnection() => ConnectionText = ConnectionLabel;

    /// <summary>Un flusso ha cambiato stato.</summary>
    public void SetStreamStatus(int channel, CameraStatus status) => _streams[channel] = status;

    /// <summary>Il riquadro del canale è uscito dalla disposizione: il suo stato non conta più.</summary>
    public void ForgetStream(int channel) => _streams.Remove(channel);

    /// <summary>Tutti i riquadri sono stati chiusi.</summary>
    public void ForgetAllStreams() => _streams.Clear();

    /// <summary>
    /// Ricalcola pallino e scritta dai canali a video. Ritorna l'avviso da mettere nella parte
    /// sinistra della barra quando ci sono flussi in errore e si è sul dal vivo, altrimenti null.
    /// </summary>
    /// <param name="shownChannels">I canali che hanno un riquadro a video.</param>
    /// <param name="liveVisible">Vero se la vista attiva è il dal vivo.</param>
    public string? Refresh(IReadOnlyCollection<int> shownChannels, bool liveVisible)
    {
        int connected = shownChannels.Count(c => _streams.TryGetValue(c, out var status) && status == CameraStatus.Connected);
        int errors = shownChannels.Count(c => _streams.TryGetValue(c, out var status) && status == CameraStatus.Error);

        Health = shownChannels.Count == 0 ? StreamHealth.Idle
               : errors > 0 ? StreamHealth.Error
               : connected == shownChannels.Count ? StreamHealth.AllConnected
               : StreamHealth.Partial;
        ConnectionText = shownChannels.Count == 0
            ? ConnectionLabel
            : TextLookup.Format(LiveText.ConnectionStreams, ConnectionLabel, connected, shownChannels.Count);

        return liveVisible && errors > 0 ? TextLookup.Format(LiveText.StreamErrors, errors) : null;
    }

    /// <summary>
    /// Un evento di movimento, di qualunque canale (anche fuori dalla disposizione a video).
    /// </summary>
    public void ShowMotion(int channel, bool active, DateTime at)
    {
        var name = _config.Cameras.FirstOrDefault(c => c.Channel == channel)?.Name ?? TextLookup.Format(LiveText.MotionCameraFallback, channel);
        MotionText = active
            ? TextLookup.Format(LiveText.MotionActive, name, at)
            : TextLookup.Format(LiveText.MotionLast, name, at);
        IsMotionActive = active;
    }
}
