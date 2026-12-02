namespace CamelotView.Services;

/// <summary>
/// Sorgente di eventi di rilevamento movimento.
/// Due implementazioni intercambiabili:
///   - <see cref="MotionDetectionService"/> (analisi pixel locale, fallback)
///   - <see cref="MetadataMotionSource"/> (eventi nativi dell'NVR via metadata ONVIF RTSP)
/// La UI consuma solo <see cref="MotionStateChanged"/> e non sa quale sorgente sia attiva.
/// </summary>
public interface IMotionSource : IDisposable
{
    /// <summary>
    /// Generato quando lo stato di movimento di un canale cambia (true=inizio, false=fine).
    /// Può arrivare da un thread in background: gli handler devono usare il Dispatcher.
    /// </summary>
    event EventHandler<MotionEventArgs>? MotionStateChanged;

    /// <summary>
    /// Avvia il monitoraggio per i canali indicati.
    /// </summary>
    void Start(IEnumerable<int> channels);

    /// <summary>
    /// Ferma il monitoraggio e rilascia le risorse di rete/cattura associate
    /// (l'oggetto resta riutilizzabile con una nuova Start).
    /// </summary>
    void Stop();

    /// <summary>
    /// Imposta la sensibilità per-canale. Rilevante solo per l'analisi pixel;
    /// nella sorgente metadata la sensibilità vive sulla telecamera (no-op).
    /// </summary>
    void SetChannelSensitivity(int channel, double sensitivity);
}
