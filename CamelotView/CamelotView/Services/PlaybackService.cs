using System.Diagnostics;
using System.Globalization;
using CamelotView.Localization;
using LibVLCSharp.Shared;

namespace CamelotView.Services;

/// <summary>
/// Riproduzione delle registrazioni dell'NVR via RTSP con LibVLC.
///
/// Usa una propria istanza LibVLC e un solo <see cref="MediaPlayer"/>: una sessione
/// RTSP alla volta (i dispositivi contano le sessioni). Lo Stop invia il TEARDOWN.
///
/// Due modi, sempre uno solo attivo:
///  - <b>normale</b> (x1): LibVLC apre da sé l'URL <c>recording</c>, che il registratore
///    invia a velocità reale. Il server non aggiorna il tempo di riproduzione
///    (player.Time resta fermo), quindi la posizione è stimata: punto di partenza +
///    cronometro.
///  - <b>veloce</b> (x2/x4/x8): una <see cref="FastPlaybackSession"/> scarica lo stesso
///    intervallo dal path <c>recording_comb</c>, che arriva senza limite di velocità,
///    e LibVLC riproduce l'H.264 estratto alla velocità chiesta. Qui la posizione è
///    esatta: ogni fotogramma arriva al player con il suo tempo di registrazione.
///
/// Passare da un modo all'altro, o saltare a un punto in modo veloce, chiude la
/// sessione in corso e ne apre una nuova da quel punto.
/// </summary>
public sealed class PlaybackService : IDisposable
{
    /// <summary>Pausa oltre la quale, in modo veloce, si libera la sessione sul registratore.</summary>
    private const int FastPauseReleaseMs = 30000;

    private LibVLC? _libVLC;
    private readonly bool _ownsLibVlc;
    private MediaPlayer? _player;
    private Media? _media;
    private bool _disposed;

    /// <param name="sharedLibVlc">Istanza LibVLC condivisa (riproduzione di più canali insieme):
    /// in quel caso non viene creata né rilasciata qui. Null = istanza propria.</param>
    public PlaybackService(LibVLC? sharedLibVlc = null)
    {
        _libVLC = sharedLibVlc;
        _ownsLibVlc = sharedLibVlc == null;
    }

    /// <summary>Crea un'istanza LibVLC con le opzioni usate per riprodurre le registrazioni.</summary>
    public static LibVLC CreateLibVlc()
    {
        return VlcEngine.CreatePlaybackInstance();
    }

    // Intervallo in riproduzione e modo di costruire gli URL da un punto qualsiasi
    private DateTime _start;
    private DateTime _stop;
    private Func<DateTime, DateTime, string>? _urlFactory;
    private Func<DateTime, DateTime, string?>? _fastUrlFactory;

    // Modo normale: posizione = _baseSeconds + cronometro
    private readonly Stopwatch _clock = new();
    private double _baseSeconds;
    private double _sessionOffset;          // inizio della sessione corrente, in secondi dall'inizio dell'intervallo

    // Modo veloce
    private FastPlaybackSession? _fast;
    private double _fastPosition;
    private bool _preferFast;               // resta sul path veloce anche a x1 (posizione esatta, serve alla sincronia)
    private Timer? _pauseTimer;
    private bool _fastReleasedByPause;

    /// <summary>
    /// I comandi (avvio, velocità, salto, pausa, stop) possono arrivare da thread diversi:
    /// l'interfaccia li esegue in background perché aprire o chiudere una sessione sul
    /// registratore può richiedere secondi. Qui vengono messi in fila, uno alla volta.
    /// Gli eventi di LibVLC non prendono mai questo blocco (lo Stop del player li aspetta).
    /// </summary>
    private readonly object _commandLock = new();

    /// <summary>True mentre il servizio ferma e riavvia il player per conto suo: gli eventi vanno ignorati.</summary>
    private volatile bool _transition;

    /// <summary>Durata dell'intervallo richiesto, in secondi.</summary>
    public double DurationSeconds { get; private set; }

    /// <summary>Velocità in corso: 1 in modo normale, 2/4/8 in modo veloce.</summary>
    public int Rate { get; private set; } = 1;

    /// <summary>Player da agganciare al VideoView (null finché non si avvia una riproduzione).</summary>
    public MediaPlayer? Player => _player;

    public bool IsPlaying => _player?.IsPlaying == true;
    public bool IsPaused => _player?.State == VLCState.Paused;
    public bool IsActive => _player != null && _player.State is VLCState.Playing or VLCState.Paused or VLCState.Opening or VLCState.Buffering;

    /// <summary>True se la riproduzione è arrivata in fondo o si è interrotta per un errore.</summary>
    public bool HasEnded => _player != null && _player.State is VLCState.Ended or VLCState.Error;

    /// <summary>Posizione in secondi dall'inizio dell'intervallo (stimata in modo normale, esatta in modo veloce).</summary>
    public double PositionSeconds
    {
        get
        {
            var fast = _fast;
            if (fast == null)
                return Math.Min(DurationSeconds, _baseSeconds + _clock.Elapsed.TotalSeconds);

            // I fotogrammi arrivano a LibVLC con il loro tempo vero (vedi H264TsMuxer), contato
            // dal primo fotogramma della sessione: la posizione è quell'istante più il tempo
            // riportato dal player. Finché il player non ha un tempo resta l'ultima nota.
            var first = fast.FirstFrameTime;
            long playerMs = _player != null ? VlcEngine.GetTimeMs(_player) : -1;
            if (first != null && playerMs > 0)
                _fastPosition = (first.Value - _start).TotalSeconds + playerMs / 1000.0;
            return Math.Clamp(_fastPosition, 0, DurationSeconds);
        }
    }

    public event EventHandler? Playing;
    public event EventHandler? Stopped;
    public event EventHandler? EndReached;
    public event EventHandler<string>? Error;

    private void EnsureInitialized()
    {
        if (_player != null) return;
        _libVLC ??= CreateLibVlc();
        _player = new MediaPlayer(_libVLC);
        _player.Playing += (s, e) =>
        {
            if (_fast == null) _clock.Start();
            else if (Rate > 1) _player.SetRate(Rate);     // ribadita: alla partenza può non essere ancora applicata
            Playing?.Invoke(this, EventArgs.Empty);
        };
        _player.Paused += (s, e) => _clock.Stop();
        _player.Stopped += (s, e) =>
        {
            if (_transition) return;
            _clock.Reset();
            Stopped?.Invoke(this, EventArgs.Empty);
        };
        _player.EndReached += (s, e) =>
        {
            if (_transition) return;
            _clock.Stop();
            // In modo veloce la fine del flusso può essere anche una sessione caduta a metà
            var fastError = _fast?.Error;
            if (fastError != null) Error?.Invoke(this, TextLookup.Format(RecordingsText.FastPlaybackInterrupted, fastError));
            else EndReached?.Invoke(this, EventArgs.Empty);
        };
        _player.EncounteredError += (s, e) =>
        {
            if (_transition) return;
            _clock.Stop();
            Error?.Invoke(this, RecordingsText.PlaybackStreamError);
        };
        Log.Debug("Playback", "LibVLC inizializzato");
    }

    /// <summary>
    /// Crea (se serve) e restituisce il player, da agganciare al VideoView PRIMA
    /// di avviare la riproduzione: altrimenti LibVLC apre una finestra propria.
    /// </summary>
    public MediaPlayer EnsurePlayer()
    {
        EnsureInitialized();
        return _player!;
    }

    /// <summary>
    /// Avvia la riproduzione di un intervallo a velocità normale. Ferma prima l'eventuale
    /// riproduzione in corso.
    /// </summary>
    /// <param name="start">Inizio dell'intervallo (ora locale del registratore).</param>
    /// <param name="stop">Fine dell'intervallo.</param>
    /// <param name="urlFactory">URL RTSP a velocità reale per un sotto-intervallo.</param>
    /// <param name="fastUrlFactory">URL <c>recording_comb</c> per lo stesso sotto-intervallo, o null se il
    /// dispositivo non lo prevede: in quel caso <see cref="SetRate"/> risponde false.</param>
    /// <param name="preferFast">Usa il path veloce anche a x1: la posizione è esatta, come serve per
    /// tenere allineati più canali. Se la sessione veloce non parte la riproduzione fallisce.</param>
    /// <param name="startOffset">Secondi dall'inizio dell'intervallo da cui partire.</param>
    /// <param name="rate">Velocità iniziale (1, 2, 4, 8).</param>
    /// <returns>False se la riproduzione non è partita.</returns>
    public bool Play(DateTime start, DateTime stop, Func<DateTime, DateTime, string> urlFactory,
        Func<DateTime, DateTime, string?>? fastUrlFactory = null, bool preferFast = false,
        double startOffset = 0, int rate = 1)
    {
        lock (_commandLock) return PlayCore(start, stop, urlFactory, fastUrlFactory, preferFast, startOffset, rate);
    }

    private bool PlayCore(DateTime start, DateTime stop, Func<DateTime, DateTime, string> urlFactory,
        Func<DateTime, DateTime, string?>? fastUrlFactory, bool preferFast, double startOffset, int rate)
    {
        if (_disposed) return false;
        EnsureInitialized();
        Stop();

        _start = start;
        _stop = stop;
        _urlFactory = urlFactory;
        _fastUrlFactory = fastUrlFactory;
        _preferFast = preferFast && fastUrlFactory != null;
        DurationSeconds = Math.Max(1, (stop - start).TotalSeconds);
        rate = Math.Clamp(rate, 1, 8);
        Rate = 1;

        if (_preferFast || rate > 1)
        {
            if (StartFast(startOffset, rate)) return true;
            if (_preferFast)
            {
                Error?.Invoke(this, RecordingsText.RecorderDidNotStartPlayback);
                return false;
            }
        }
        StartNormal(startOffset);
        return true;
    }

    /// <summary>
    /// Trattiene o rilascia la riproduzione veloce senza toccare lo stato di pausa voluto
    /// dall'utente: serve a far aspettare un canale che è più avanti degli altri.
    /// </summary>
    public void Hold(bool hold)
    {
        lock (_commandLock) HoldCore(hold);
    }

    private void HoldCore(bool hold)
    {
        if (_player == null || _fast == null) return;
        if (hold) _fastPosition = PositionSeconds;
        _player.SetPause(hold);
    }

    /// <summary>
    /// Cambia velocità. Ritorna true se la velocità chiesta è in corso in modo fluido;
    /// false se il dispositivo non offre il formato veloce (la riproduzione resta a x1 e
    /// chi chiama può ripiegare su una scansione a salti).
    /// </summary>
    public bool SetRate(int rate)
    {
        lock (_commandLock) return SetRateCore(rate);
    }

    private bool SetRateCore(int rate)
    {
        if (_disposed || _player == null || _urlFactory == null) return rate <= 1;
        rate = Math.Clamp(rate, 1, 8);
        if (rate == Rate) return true;
        if (!IsActive && _fast == null)
            return rate == 1;                       // niente in riproduzione: non c'è nulla da accelerare

        var position = PositionSeconds;
        var wasPaused = IsPaused;

        if (rate == 1 && !_preferFast)
        {
            StopSessions();
            Rate = 1;
            StartNormal(position);
            return true;
        }

        if (_fast != null && !_fastReleasedByPause)
        {
            Rate = rate;
            _player.SetRate(rate);
            Log.Info("Playback", $"Velocità x{rate}");
            return true;
        }

        if (_fastUrlFactory == null) return false;
        StopSessions();
        if (StartFast(position, rate))
        {
            if (wasPaused) Pause();
            return true;
        }
        Rate = 1;
        StartNormal(position);                      // formato veloce non disponibile: si resta a x1
        return false;
    }

    public void Pause()
    {
        lock (_commandLock) PauseCore();
    }

    private void PauseCore()
    {
        if (_player == null || !_player.IsPlaying) return;
        if (_fast != null)
        {
            _fastPosition = PositionSeconds;
            _player.SetPause(true);
            // Chi è in pausa non legge: il registratore resterebbe con una sessione appesa.
            // Dopo un po' la si libera; alla ripresa se ne apre una nuova da qui.
            var session = _fast;
            _pauseTimer?.Dispose();
            _pauseTimer = new Timer(_ =>
            {
                _fastReleasedByPause = true;
                session.CloseNetwork();
                Log.Info("Playback", "Pausa lunga: sessione veloce rilasciata");
            }, null, FastPauseReleaseMs, Timeout.Infinite);
            Log.Info("Playback", "Pause (veloce)");
        }
        else if (_player.CanPause)
        {
            _player.Pause();
            Log.Info("Playback", "Pause");
        }
    }

    public void Resume()
    {
        lock (_commandLock) ResumeCore();
    }

    private void ResumeCore()
    {
        if (_player == null || _player.State != VLCState.Paused) return;
        if (_fast != null)
        {
            _pauseTimer?.Dispose();
            _pauseTimer = null;
            if (_fastReleasedByPause)
            {
                var position = _fastPosition;
                var rate = Rate;
                StopSessions();
                if (!StartFast(position, rate))
                {
                    Rate = 1;
                    StartNormal(position);
                }
                return;
            }
            _player.SetPause(false);
        }
        else
        {
            _player.Play();
        }
        Log.Info("Playback", "Resume");
    }

    /// <summary>Salta a una posizione in secondi dall'inizio dell'intervallo.</summary>
    public void Seek(double seconds)
    {
        lock (_commandLock) SeekCore(seconds);
    }

    private void SeekCore(double seconds)
    {
        if (_player == null || _urlFactory == null) return;
        if (!IsActive && _fast == null) return;
        seconds = Math.Clamp(seconds, 0, DurationSeconds);

        if (_fast != null)
        {
            // L'H.264 estratto non è riposizionabile: nuova sessione da quel punto
            var rate = Rate;
            var wasPaused = IsPaused;
            StopSessions();
            if (!StartFast(seconds, rate))
            {
                Rate = 1;
                StartNormal(seconds);
            }
            else if (wasPaused)
            {
                Pause();
            }
            return;
        }

        if (seconds < _sessionOffset)
        {
            // La sessione in corso parte da più avanti (si arriva da un tratto veloce)
            StopSessions();
            StartNormal(seconds);
            return;
        }

        VlcEngine.SeekMs(_player, (long)((seconds - _sessionOffset) * 1000));
        _baseSeconds = seconds;
        _clock.Restart();
        if (_player.State == VLCState.Paused) _clock.Stop();
        Log.Info("Playback", $"Seek {seconds:F0} s");
    }

    /// <summary>Ferma la riproduzione (TEARDOWN della sessione RTSP) e rilascia il media.</summary>
    public void Stop()
    {
        lock (_commandLock) StopCore();
    }

    private void StopCore()
    {
        if (_player == null) return;
        if (IsActive || _fast != null) Log.Info("Playback", "Stop");
        StopSessions();
        _baseSeconds = 0;
        _sessionOffset = 0;
        _fastPosition = 0;
        Rate = 1;
        _preferFast = false;
        _urlFactory = null;
        _fastUrlFactory = null;
    }

    public bool TakeSnapshot(string filePath) =>
        _player != null && _player.TakeSnapshot(0, filePath, 0, 0);

    // ---- avvio e chiusura delle sessioni ------------------------------------------

    private void StartNormal(double offsetSeconds)
    {
        // L'URL ha la risoluzione del secondo: la sessione parte da un secondo intero
        var offset = Math.Floor(Math.Clamp(offsetSeconds, 0, Math.Max(0, DurationSeconds - 1)));
        var url = _urlFactory!(_start.AddSeconds(offset), _stop);

        _sessionOffset = offset;
        _baseSeconds = offset;
        _clock.Reset();
        _media = VlcEngine.CreateRecordingMedia(_libVLC!, url);
        _player!.SetRate(1);
        _player.Play(_media);
        Log.Info("Playback", $"Play {LogWriter.MaskCredentials(url)} (da {offset:F0} s di {DurationSeconds:F0} s)");
    }

    /// <summary>Apre una sessione veloce da un punto dell'intervallo. False se non parte.</summary>
    private bool StartFast(double offsetSeconds, int rate)
    {
        var offset = Math.Floor(Math.Clamp(offsetSeconds, 0, Math.Max(0, DurationSeconds - 1)));
        var url = _fastUrlFactory?.Invoke(_start.AddSeconds(offset), _stop);
        if (url == null) return false;

        var session = new FastPlaybackSession(url, _stop);
        session.Start();
        if (!session.WaitForFirstFrame(4000))
        {
            Log.Warning("Playback", $"Modo veloce non disponibile: {session.Error ?? "nessun dato dal registratore"}");
            session.Dispose();
            return false;
        }

        _fast = session;
        _fastReleasedByPause = false;
        _sessionOffset = offset;
        _fastPosition = offset;
        _clock.Reset();
        Rate = rate;

        // La sessione consegna un MPEG-TS con i tempi veri dei fotogrammi
        _media = VlcEngine.CreateFastRecordingMedia(_libVLC!, session.Input);
        // La velocità va data PRIMA del Play: così la riproduzione parte già a xN, senza il
        // secondo iniziale a x1 seguito da un riallineamento (che scarta una ventina di fotogrammi)
        _player!.SetRate(rate);
        _player.Play(_media);
        _player.SetRate(rate);
        Log.Info("Playback", $"Play veloce x{rate} {LogWriter.MaskCredentials(url)} (da {offset:F0} s)");
        return true;
    }

    /// <summary>Ferma il player e chiude la sessione in corso, qualunque sia il modo.</summary>
    private void StopSessions()
    {
        _transition = true;
        try
        {
            _pauseTimer?.Dispose();
            _pauseTimer = null;

            // PRIMA si sblocca la lettura: LibVLC non riesce a fermarsi se è bloccato a leggere
            _fast?.Abort();
            var player = _player;
            if (player != null && player.State != VLCState.NothingSpecial && player.State != VLCState.Stopped)
            {
                // Ferma e aspetta la chiusura della sessione: l'ordine dei comandi va mantenuto.
                // Dal thread dell'interfaccia lo Stop nativo lo esegue un altro thread (vedi VlcEngine)
                VlcEngine.StopAndWait(player);
            }

            _media?.Dispose();
            _media = null;
            _fast?.Dispose();              // TEARDOWN della sessione veloce
            _fast = null;
            _fastReleasedByPause = false;
            _clock.Reset();
        }
        finally
        {
            _transition = false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            lock (_commandLock)
            {
                StopCore();
                _player?.Dispose();
                if (_ownsLibVlc) _libVLC?.Dispose();
            }
        }
        catch (Exception ex) when (ExpectedFailures.IsVlc(ex) || ExpectedFailures.IsNetwork(ex))
        {
            Log.Warning("Playback", $"Dispose: {ex.Message}");
        }
        _player = null;
        _libVLC = null;
    }
}
