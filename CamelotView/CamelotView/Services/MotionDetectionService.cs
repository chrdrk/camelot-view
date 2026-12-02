using System.Collections.Concurrent;
using System.Timers;

namespace CamelotView.Services;

/// <summary>
/// Sorgente movimento ad analisi pixel locale (fallback).
/// Confronta frame consecutivi per rilevare movimento.
/// Usa FrameCaptureService per cattura in memoria (zero scritture disco).
/// </summary>
public sealed class MotionDetectionService : IMotionSource
{
    private readonly IFrameSource _frames;
    private readonly Dictionary<int, byte[]> _previousFrames = new();
    private readonly Dictionary<int, bool> _motionState = new();
    private readonly Dictionary<int, bool> _enabledChannels = new();
    private readonly object _lock = new();

    private System.Timers.Timer? _analysisTimer;
    private int[] _channelsToAnalyze = Array.Empty<int>();
    private bool _isRunning;

    // Configurazione
    public int AnalysisIntervalMs { get; set; } = 500;   // Timer ogni 500ms
    public int AnalysisWidth { get; set; } = 160;         // Larghezza analisi
    public int AnalysisHeight { get; set; } = 120;        // Altezza analisi
    public double MotionThreshold { get; set; } = 0.02;   // 2% pixel cambiati = motion (default)
    public int PixelDiffThreshold { get; set; } = 25;     // Differenza minima per pixel
    public int MotionCooldownMs { get; set; } = 3000;     // Cooldown prima di resettare motion

    private readonly Dictionary<int, DateTime> _lastMotionTime = new();
    private readonly Dictionary<int, double> _channelSensitivity = new();

    /// <summary>I passi del giro di analisi che stanno fallendo, con l'ultimo errore (vedi <see cref="Guarded"/>).</summary>
    private readonly ConcurrentDictionary<string, string> _failingSteps = new(StringComparer.Ordinal);

    /// <summary>
    /// Evento generato quando lo stato motion di un canale cambia
    /// </summary>
    public event EventHandler<MotionEventArgs>? MotionStateChanged;

    public MotionDetectionService(FrameCaptureService frameCaptureService)
        : this(new CapturedFrames(frameCaptureService))
    {
    }

    /// <summary>Con una sorgente di fotogrammi qualunque: nei test, fotogrammi scritti a mano.</summary>
    public MotionDetectionService(IFrameSource frames)
    {
        _frames = frames;
    }

    /// <summary>
    /// Avvia il monitoraggio motion per i canali specificati
    /// </summary>
    public void Start(IEnumerable<int> channels)
    {
        lock (_lock)
        {
            _channelsToAnalyze = channels.ToArray();
            foreach (var ch in _channelsToAnalyze)
            {
                _enabledChannels[ch] = true;
                // Abilita cattura frame in memoria per questo canale
                _frames.EnableCapture(ch, AnalysisWidth, AnalysisHeight);
            }

            if (_channelsToAnalyze.Length == 0)
            {
                Log.Info("MotionDetection", "Nessun canale da monitorare");
                return;
            }

            Log.Info("MotionDetection", $"Avvio monitoraggio per {_channelsToAnalyze.Length} canali");

            _isRunning = true;

            _analysisTimer = new System.Timers.Timer(AnalysisIntervalMs);
            _analysisTimer.Elapsed += OnAnalysisTimerElapsed;
            _analysisTimer.AutoReset = true;
            _analysisTimer.Start();
        }
    }

    /// <summary>
    /// Ferma il monitoraggio
    /// </summary>
    public void Stop()
    {
        lock (_lock)
        {
            _isRunning = false;
            _analysisTimer?.Stop();
            _analysisTimer?.Dispose();
            _analysisTimer = null;

            // Disabilita cattura frame per tutti i canali
            foreach (var ch in _channelsToAnalyze)
            {
                _frames.DisableCapture(ch);
            }

            _previousFrames.Clear();
            _motionState.Clear();
            _lastMotionTime.Clear();
            _enabledChannels.Clear();
            _failingSteps.Clear();
            _channelsToAnalyze = Array.Empty<int>();

            Log.Info("MotionDetection", "Monitoraggio fermato");
        }
    }

    /// <summary>
    /// Abilita o disabilita il monitoraggio per un canale specifico
    /// </summary>
    public void EnableChannel(int channel, bool enabled)
    {
        bool raiseMotionReset = false;
        lock (_lock)
        {
            _enabledChannels[channel] = enabled;
            if (enabled)
            {
                _frames.EnableCapture(channel, AnalysisWidth, AnalysisHeight);
            }
            else
            {
                _frames.DisableCapture(channel);
                _previousFrames.Remove(channel);
                if (_motionState.TryGetValue(channel, out var wasMotion) && wasMotion)
                {
                    _motionState[channel] = false;
                    raiseMotionReset = true;
                }
            }
        }

        // Notifica fuori dal lock
        if (raiseMotionReset)
        {
            MotionStateChanged?.Invoke(this, new MotionEventArgs(channel, false));
        }
    }

    /// <summary>
    /// Imposta la sensibilità del motion detection per un canale specifico
    /// </summary>
    /// <param name="channel">Numero canale</param>
    /// <param name="sensitivity">Soglia (es. 0.02 = 2%, valori più bassi = più sensibile)</param>
    public void SetChannelSensitivity(int channel, double sensitivity)
    {
        lock (_lock)
        {
            _channelSensitivity[channel] = sensitivity;
            Log.Info("MotionDetection", $"CH{channel} sensibilità impostata a {sensitivity:P1}");
        }
    }

    /// <summary>
    /// Ottiene la sensibilità per un canale (default se non impostata)
    /// </summary>
    private double GetChannelSensitivity(int channel)
    {
        lock (_lock)
        {
            return _channelSensitivity.GetValueOrDefault(channel, MotionThreshold);
        }
    }

    /// <summary>
    /// Scatto del timer, su un thread del pool. Non è <c>async</c>: un'eccezione di un
    /// <c>async void</c> su un thread del pool chiude il processo, mentre quella di un gestore
    /// sincrono il timer la inghiotte senza dirlo. Per questo il giro passa da
    /// <see cref="Guarded"/>, che la scrive nel registro.
    /// </summary>
    private void OnAnalysisTimerElapsed(object? sender, ElapsedEventArgs e) => AnalyzeOnce();

    /// <summary>
    /// Un giro di analisi: tutti i canali abilitati, poi la fine dei movimenti scaduti. A 160x120
    /// in scala di grigi il confronto costa pochissimo; il vecchio round-robin con N canali
    /// rendeva il giro (N x intervallo) più lungo del cooldown, perdendo eventi motion.
    /// Un errore su un canale non ferma gli altri canali né i giri successivi. Lo chiama il timer;
    /// è pubblico per i test, che lo chiamano senza aspettare il timer.
    /// </summary>
    internal void AnalyzeOnce() => Guarded("giro di analisi", () =>
    {
        int[] channels;
        lock (_lock)
        {
            if (!_isRunning) return;
            channels = _channelsToAnalyze
                .Where(ch => _enabledChannels.GetValueOrDefault(ch, false))
                .ToArray();
        }

        foreach (var channel in channels)
            Guarded($"CH{channel}", () => AnalyzeChannel(channel));
        Guarded("fine del movimento", CheckMotionCooldown);
    });

    /// <summary>
    /// Il confine del giro di analisi: esegue un passo e, se fallisce, scrive l'errore nel registro
    /// e lascia proseguire. Il giro si ripete due volte al secondo: lo stesso errore ripetuto
    /// sullo stesso passo si scrive per intero solo la prima volta, poi solo con <c>--verbose</c>,
    /// finché il passo non torna a riuscire.
    /// </summary>
    private void Guarded(string step, Action action)
    {
        try
        {
            action();
            _failingSteps.TryRemove(step, out _);
        }
        catch (Exception ex)
        {
            // Confine di un ciclo che deve restare vivo: niente di ciò che succede in un giro
            // (fotogramma inatteso, errore di chi ascolta l'evento) deve fermare il rilevamento
            var signature = $"{ex.GetType().FullName}: {ex.Message}";
            bool repeated = _failingSteps.TryGetValue(step, out var previous) && previous == signature;
            _failingSteps[step] = signature;
            if (repeated)
                Log.Debug("MotionDetection", $"{step}: stesso errore del giro precedente: {signature}");
            else
                Log.Warning("MotionDetection", $"{step}: errore nel rilevamento del movimento, si riprova al giro successivo", ex);
        }
    }

    /// <summary>
    /// Analizza un singolo canale per motion
    /// </summary>
    private void AnalyzeChannel(int channel)
    {
        // 1. Ottieni frame già in grayscale dalla memoria (zero I/O disco)
        var currentFrame = _frames.GetLastFrame(channel);
        if (currentFrame == null || currentFrame.Length == 0)
            return;

        // 2. Confronta con frame precedente
        bool isMotion = false;
        bool raiseMotionStarted = false;
        lock (_lock)
        {
            // Un fotogramma di dimensioni diverse dal precedente non si confronta: diventa il nuovo riferimento
            if (_previousFrames.TryGetValue(channel, out var previousFrame) && currentFrame.Length == previousFrame.Length)
            {
                isMotion = DetectMotion(currentFrame, previousFrame, channel);
            }

            // Salva copia del frame corrente
            _previousFrames[channel] = (byte[])currentFrame.Clone();

            var previousState = _motionState.GetValueOrDefault(channel, false);
            if (isMotion && !previousState)
            {
                _motionState[channel] = true;
                _lastMotionTime[channel] = DateTime.Now;
                raiseMotionStarted = true;
            }
            else if (isMotion)
            {
                // Aggiorna tempo ultimo motion
                _lastMotionTime[channel] = DateTime.Now;
            }
        }

        // 3. Notifica fuori dal lock: l'handler tocca il Dispatcher e con il
        // lock tenuto si crea un ciclo di attesa con Stop() chiamato dal thread UI
        if (raiseMotionStarted)
        {
            Log.Info("MotionDetection", $"MOTION CH{channel}");
            MotionStateChanged?.Invoke(this, new MotionEventArgs(channel, true));
        }
    }

    /// <summary>
    /// Controlla il cooldown e resetta motion se necessario
    /// </summary>
    private void CheckMotionCooldown()
    {
        var now = DateTime.Now;
        List<int> channelsToReset = new();

        lock (_lock)
        {
            foreach (var kvp in _lastMotionTime)
            {
                if (_motionState.GetValueOrDefault(kvp.Key, false) &&
                    (now - kvp.Value).TotalMilliseconds > MotionCooldownMs)
                {
                    channelsToReset.Add(kvp.Key);
                }
            }

            foreach (var channel in channelsToReset)
            {
                _motionState[channel] = false;
            }
        }

        // Notifica fuori dal lock
        foreach (var channel in channelsToReset)
        {
            Log.Info("MotionDetection", $"Motion reset CH{channel}");
            MotionStateChanged?.Invoke(this, new MotionEventArgs(channel, false));
        }
    }

    /// <summary>
    /// Rileva motion confrontando due frame
    /// </summary>
    private bool DetectMotion(byte[] currentFrame, byte[] previousFrame, int channel)
    {
        if (currentFrame.Length != previousFrame.Length)
            return false;

        int changedPixels = 0;
        int totalPixels = currentFrame.Length;

        for (int i = 0; i < totalPixels; i++)
        {
            var diff = Math.Abs(currentFrame[i] - previousFrame[i]);
            if (diff > PixelDiffThreshold)
                changedPixels++;
        }

        double changeRatio = (double)changedPixels / totalPixels;

        // Usa la sensibilità specifica del canale (o default)
        var threshold = GetChannelSensitivity(channel);
        return changeRatio > threshold;
    }

    public void Dispose()
    {
        Stop();
    }

    /// <summary>I fotogrammi catturati da LibVLC: la sorgente usata dal programma.</summary>
    private sealed class CapturedFrames(FrameCaptureService capture) : IFrameSource
    {
        public void EnableCapture(int channel, int width, int height) => capture.EnableCapture(channel, width, height);
        public void DisableCapture(int channel) => capture.DisableCapture(channel);
        public byte[]? GetLastFrame(int channel) => capture.GetLastFrame(channel);
    }
}

/// <summary>
/// Da dove <see cref="MotionDetectionService"/> prende i fotogrammi da confrontare, in scala di
/// grigi: nel programma <see cref="FrameCaptureService"/>, nei test fotogrammi scritti a mano.
/// </summary>
public interface IFrameSource
{
    void EnableCapture(int channel, int width, int height);

    void DisableCapture(int channel);

    /// <summary>L'ultimo fotogramma del canale, un byte per pixel; null se non ce n'è ancora uno.</summary>
    byte[]? GetLastFrame(int channel);
}

/// <summary>
/// Argomenti evento motion detection
/// </summary>
public class MotionEventArgs : EventArgs
{
    public int Channel { get; }
    public bool IsMotionDetected { get; }
    public DateTime Timestamp { get; }

    public MotionEventArgs(int channel, bool isMotionDetected)
    {
        Channel = channel;
        IsMotionDetected = isMotionDetected;
        Timestamp = DateTime.Now;
    }
}
