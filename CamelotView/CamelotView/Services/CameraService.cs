using System.Threading;
using CamelotView.Models;
using LibVLCSharp.Shared;

namespace CamelotView.Services;

/// <summary>
/// Servizio per gestione degli stream video delle telecamere
/// </summary>
public sealed class CameraService : IDisposable
{
    private LibVLC? _libVLC;
    private readonly Dictionary<int, MediaPlayer> _players = new();
    private readonly Dictionary<int, Media> _medias = new();
    private readonly Dictionary<int, CancellationTokenSource> _pendingStarts = new();
    // Arresti in corso per canale (protetti da _stateLock): un nuovo avvio aspetta che
    // quello precedente abbia inviato il TEARDOWN, così non si aprono sessioni doppie
    private readonly Dictionary<int, Task> _stopTasks = new();
    // Qualità con cui ogni canale sta riproducendo davvero (decisa al Play)
    private readonly Dictionary<int, StreamQuality> _activeQuality = new();
    // Indirizzo RTSP (con credenziali) che ogni canale sta riproducendo: serve al controllo dei flussi in arrivo
    private readonly Dictionary<int, string> _activeUrl = new();
    private readonly Dictionary<int, int> _reconnectAttempts = new();
    // Qualità risolta per canale quando la config è "Auto" (decisa dalla UI in base
    // alla dimensione del riquadro). Memorizzata così che reconnect/restart la riusino.
    private readonly Dictionary<int, StreamQuality> _resolvedQuality = new();
    // Canali fermati intenzionalmente (StopStream/StopAll): l'auto-reconnect non
    // deve riavviarli — un Play postumo su un VideoView distrutto fa aprire a VLC
    // finestre video standalone orfane sul desktop
    private readonly HashSet<int> _stoppedChannels = new();
    private readonly object _stateLock = new(); // protegge _players, _medias, _pendingStarts, _reconnectAttempts, _stoppedChannels
    private readonly AppConfig _config;
    private bool _disposed;
    private int _streamStartCount;
    private const int STREAM_START_DELAY_MS = 500; // Ritardo tra avvio stream

    public event EventHandler<CameraStatusEventArgs>? StatusChanged;

    /// <summary>Il canale in ascolto è cambiato (anche: audio spento ovunque).</summary>
    public event EventHandler? AudioChannelChanged;

    public CameraService(AppConfig config)
    {
        _config = config;
        Initialize();
    }

    /// <summary>
    /// Resetta il contatore di avvio stream (per evitare ritardi accumulati)
    /// </summary>
    public void ResetStreamStartCounter()
    {
        Interlocked.Exchange(ref _streamStartCount, 0);
        Log.Debug("CameraService", "Stream start counter resettato");
    }

    /// <summary>
    /// Inizializza LibVLC
    /// </summary>
    private void Initialize()
    {
        Log.Debug("CameraService", "Inizializzazione LibVLC...");

        // Opzioni LibVLC in più per prove e diagnosi, separate da «;» (per esempio
        // CAMELOTVIEW_VLC_ARGS=--avcodec-threads=1). Non è un'impostazione per l'utente
        string[]? added = null;
        var extra = Environment.GetEnvironmentVariable("CAMELOTVIEW_VLC_ARGS");
        if (!string.IsNullOrWhiteSpace(extra))
        {
            added = extra.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Log.Info("CameraService", $"Opzioni LibVLC aggiunte da CAMELOTVIEW_VLC_ARGS: {string.Join(' ', added)}");
        }

        _libVLC = VlcEngine.CreateLiveInstance(added);
        Log.Debug("CameraService", "LibVLC inizializzato");
    }

    /// <summary>
    /// Crea un MediaPlayer per un canale specifico
    /// </summary>
    public MediaPlayer CreatePlayer(int channel)
    {
        if (_libVLC == null)
            throw new InvalidOperationException("LibVLC non inizializzato");

        lock (_stateLock)
        {
            // Se esiste già un player per questo canale, restituiscilo
            if (_players.TryGetValue(channel, out var existingPlayer))
                return existingPlayer;

            var player = new MediaPlayer(_libVLC);

            // Eventi per monitoraggio stato
            player.Playing += (s, e) =>
            {
                OnStatusChanged(channel, CameraStatus.Connected);
                // Azzera tentativi fuori dall'handler per evitare qualsiasi rischio
                // di inversione lock tra thread LibVLC e _stateLock
                Task.Run(() => ResetReconnectAttempts(channel));
            };
            player.EncounteredError += (s, e) =>
            {
                OnStatusChanged(channel, CameraStatus.Error);
                Task.Run(() => ScheduleReconnect(channel, player));
            };
            player.Stopped += (s, e) => OnStatusChanged(channel, CameraStatus.Disconnected);
            // EndReached su uno stream RTSP live indica che lo stream è caduto
            player.EndReached += (s, e) =>
            {
                OnStatusChanged(channel, CameraStatus.Disconnected);
                Task.Run(() => ScheduleReconnect(channel, player));
            };

            _players[channel] = player;
            return player;
        }
    }

    /// <summary>
    /// Avvia lo stream per un canale con ritardo progressivo per evitare sovraccarico GPU
    /// </summary>
    public void StartStream(int channel, MediaPlayer player, StreamQuality? resolvedAutoQuality = null)
    {
        if (_libVLC == null)
        {
            Log.Warning("CameraService", $"StartStream CH{channel}: LibVLC è null!");
            return;
        }

        // Calcola ritardo progressivo per non sovraccaricare i driver video
        int streamIndex = Interlocked.Increment(ref _streamStartCount);
        int delay = (streamIndex - 1) * STREAM_START_DELAY_MS;

        // Registra l'avvio come pendente: StopStream/Dispose lo annullano,
        // altrimenti un avvio ritardato può aprire una sessione RTSP fantasma
        // su un canale non più visualizzato
        CancellationToken token;
        Task? pendingStop;
        lock (_stateLock)
        {
            if (_disposed) return;

            // Qualità risolta per "Auto" (decisa dalla UI sulla dimensione del riquadro);
            // memorizzata così che reconnect/restart riusino la stessa scelta
            if (resolvedAutoQuality.HasValue)
                _resolvedQuality[channel] = resolvedAutoQuality.Value;

            // Avvio esplicito: azzera i tentativi. L'auto-reconnect si riarma solo al Play
            // (StartStreamInternal): finché l'arresto precedente è in corso, i suoi eventi
            // di errore non devono far partire una riconnessione al posto di questo avvio
            _reconnectAttempts[channel] = 0;

            if (_pendingStarts.Remove(channel, out var previous))
            {
                previous.Cancel();
                previous.Dispose();
            }
            var cts = new CancellationTokenSource();
            _pendingStarts[channel] = cts;
            // Il token si prende subito: dopo un StopStream il CancellationTokenSource è smaltito
            token = cts.Token;
            _stopTasks.TryGetValue(channel, out pendingStop);
        }

        bool stopInProgress = pendingStop != null && !pendingStop.IsCompleted;
        if (delay > 0 || stopInProgress)
        {
            if (delay > 0)
                Log.Debug("CameraService", $"StartStream CH{channel}: attendo {delay}ms...");
            Task.Run(async () =>
            {
                try
                {
                    if (pendingStop != null) await pendingStop.WaitAsync(token);
                    if (delay > 0) await Task.Delay(delay, token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                StartStreamInternal(channel, player, token);
            });
        }
        else
        {
            StartStreamInternal(channel, player, token);
        }
    }

    /// <summary>
    /// Avvia effettivamente lo stream
    /// </summary>
    private void StartStreamInternal(int channel, MediaPlayer player, CancellationToken ct)
    {
        if (_libVLC == null) return;

        // Determina la qualità stream dalla configurazione camera
        var cameraConfig = _config.Cameras.FirstOrDefault(c => c.Channel == channel);
        var quality = cameraConfig?.StreamQuality ?? StreamQuality.MainStream;

        // "Auto": usa la qualità risolta dalla UI in base alla dimensione del riquadro
        // (default MainStream finché non è stata calcolata, così non si degrada mai)
        if (quality == StreamQuality.Auto)
        {
            lock (_stateLock)
                quality = _resolvedQuality.GetValueOrDefault(channel, StreamQuality.MainStream);
        }

        var url = _config.GetRtspUrl(channel, quality);

        lock (_stateLock)
        {
            // Annullato da StopStream/Dispose mentre era in attesa
            if (_disposed || ct.IsCancellationRequested) return;

            // Da qui il canale è di nuovo «voluto»: riarma l'auto-reconnect
            _stoppedChannels.Remove(channel);
            _activeQuality[channel] = quality;
            _activeUrl[channel] = url;

            // Rilascia media precedente se esiste
            if (_medias.Remove(channel, out var oldMedia))
                oldMedia.Dispose();

            // L'audio resta spento su tutti i canali tranne quello scelto dall'utente: niente
            // decodifica né uscita audio inutili. Anche spento, LibVLC elenca la traccia
            // audio del flusso: è così che si sa se una telecamera ce l'ha (HasAudioTrack).
            var media = VlcEngine.CreateLiveMedia(_libVLC, url, audio: _audioChannel == channel, hardwareDecoding: UsesHardwareDecoding);

            _medias[channel] = media;

            // Play dentro il lock (non bloccante, a differenza di Stop): rende
            // l'avvio atomico rispetto a Dispose, che non può così trovarsi
            // un Play postumo su un player già smaltito
            player.Media = media;
            player.Play();
        }

        Log.Info("CameraService", $"StartStream CH{channel} ({quality}): {LogWriter.MaskCredentials(url)}");
        Log.Debug("CameraService", $"StartStream CH{channel}: Play() chiamato");

        OnStatusChanged(channel, CameraStatus.Connecting);
    }

    /// <summary>
    /// Ferma lo stream per un canale e rilascia le risorse, senza bloccare il chiamante.
    /// L'avvio pendente viene annullato subito; lo Stop (che invia il TEARDOWN RTSP e
    /// libera lo slot sul dispositivo) gira in background. <b>È la versione da usare dal
    /// thread dell'interfaccia</b>: uno Stop di LibVLC chiamato lì mentre il flusso sta
    /// creando la sua uscita video si blocca per sempre, perché l'uscita video aspetta
    /// che la finestra (cioè il thread dell'interfaccia) risponda.
    /// </summary>
    public Task StopStreamAsync(int channel)
    {
        lock (_stateLock)
        {
            // Stop intenzionale: disarma l'auto-reconnect per questo canale
            // (lo Stop può far emettere EncounteredError a uno stream in connessione)
            _stoppedChannels.Add(channel);

            if (_pendingStarts.Remove(channel, out var cts))
            {
                cts.Cancel();
                cts.Dispose();
            }

            if (!_players.TryGetValue(channel, out var player))
                return Task.CompletedTask;

            // Gli arresti dello stesso canale vanno in fila, e StartStream li aspetta
            var previous = _stopTasks.GetValueOrDefault(channel) ?? Task.CompletedTask;
            var task = Task.Run(async () =>
            {
                await previous;
                StopPlayer(channel, player);
            });
            _stopTasks[channel] = task;
            return task;
        }
    }

    private void StopPlayer(int channel, MediaPlayer player)
    {
        try
        {
            // Chiamate native bloccanti: fuori dal lock e fuori dal thread dell'interfaccia
            VlcEngine.StopAndWait(player);
            player.Media = null;
        }
        catch (ObjectDisposedException)
        {
            // L'applicazione sta chiudendo e il player è già stato smaltito
        }

        lock (_stateLock)
        {
            if (_medias.Remove(channel, out var media))
                media.Dispose();
        }

        OnStatusChanged(channel, CameraStatus.Disconnected);
    }

    /// <summary>
    /// Ferma tutti gli stream e rilascia le risorse.
    /// Gli Stop avvengono in parallelo: in sequenza, con stream in errore,
    /// il teardown può richiedere decine di secondi.
    /// </summary>
    public void StopAll()
    {
        MediaPlayer[] players;
        lock (_stateLock)
        {
            foreach (var cts in _pendingStarts.Values)
            {
                cts.Cancel();
                cts.Dispose();
            }
            _pendingStarts.Clear();

            // Stop intenzionale di tutti i canali: disarma l'auto-reconnect
            foreach (var channel in _players.Keys)
            {
                _stoppedChannels.Add(channel);
            }

            players = _players.Values.ToArray();
        }

        // Ogni Stop invia il TEARDOWN RTSP che libera lo slot su NVR/telecamera
        Parallel.ForEach(players, p =>
        {
            try
            {
                VlcEngine.StopAndWait(p);
                p.Media = null;
            }
            catch (Exception ex) when (ExpectedFailures.IsVlc(ex))
            {
                // Teardown best-effort: il processo deve comunque poter uscire
            }
        });

        lock (_stateLock)
        {
            foreach (var media in _medias.Values)
            {
                media.Dispose();
            }
            _medias.Clear();
        }
    }

    /// <summary>
    /// Restituisce la qualità attualmente risolta per un canale "Auto"
    /// (null se mai risolta). Serve a decidere se un cambio monitor richiede
    /// davvero un riavvio dello stream o se la scelta è rimasta la stessa.
    /// </summary>
    public StreamQuality? GetResolvedQuality(int channel)
    {
        lock (_stateLock)
            return _resolvedQuality.TryGetValue(channel, out var q) ? q : null;
    }

    /// <summary>
    /// Aggiorna la qualità risolta di un canale e ne riavvia lo stream in background.
    /// Lo Stop (bloccante: invia il TEARDOWN che libera lo slot RTSP) avviene fuori
    /// dal thread UI; il nuovo SETUP parte dopo, così non si creano sessioni doppie
    /// sullo stesso canale (vincolo ~5 connessioni per dispositivo).
    /// </summary>
    public void RestartStreamWithQuality(int channel, StreamQuality quality)
    {
        MediaPlayer? player;
        lock (_stateLock)
        {
            // Impostata prima del riavvio: StartStream (senza override) la rilegge
            _resolvedQuality[channel] = quality;
            _players.TryGetValue(channel, out player);
        }
        if (player == null) return;

        Task.Run(async () =>
        {
            await StopStreamAsync(channel);
            await Task.Delay(100); // respiro tra TEARDOWN e nuovo SETUP per l'NVR
            StartStream(channel, player);
        });
    }

    private int? _audioChannel;

    /// <summary>Canale di cui si sta ascoltando l'audio, o null se è spento ovunque.</summary>
    public int? AudioChannel => _audioChannel;

    /// <summary>
    /// True se il flusso in riproduzione su quel canale contiene una traccia audio.
    /// Conta ciò che c'è davvero nel flusso, non ciò che il dispositivo dichiara: le
    /// telecamere antsvision dichiarano una sorgente audio anche quando non la inviano.
    /// </summary>
    public bool HasAudioTrack(int channel)
    {
        MediaPlayer? player;
        lock (_stateLock)
        {
            _players.TryGetValue(channel, out player);
        }
        try
        {
            return player != null && VlcEngine.HasAudioTrack(player);
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Sceglie il canale da ascoltare (uno solo alla volta) o spegne l'audio con null.
    /// I canali coinvolti vengono riavviati: l'audio si decide all'apertura del flusso.
    /// </summary>
    public void SetAudioChannel(int? channel)
    {
        var previous = _audioChannel;
        if (previous == channel) return;
        _audioChannel = channel;
        Log.Info("CameraService", $"Audio: {(channel == null ? "spento" : $"CH{channel}")}");
        AudioChannelChanged?.Invoke(this, EventArgs.Empty);
        if (previous != null) RestartStream(previous.Value);
        if (channel != null) RestartStream(channel.Value);
    }

    /// <summary>
    /// Flusso (principale o secondario) con cui il canale sta riproducendo, o null se non
    /// è mai partito. Per i canali in «Auto» è la scelta fatta all'ultimo avvio.
    /// </summary>
    public StreamQuality? GetActiveQuality(int channel)
    {
        lock (_stateLock)
            return _activeQuality.TryGetValue(channel, out var quality) ? quality : null;
    }

    /// <summary>
    /// Indirizzo RTSP, credenziali comprese, che il canale sta riproducendo, o null se non è
    /// mai partito. Non va scritto nei log: usare <see cref="MaskCredentials"/>.
    /// </summary>
    public string? GetActiveUrl(int channel)
    {
        lock (_stateLock)
            return _activeUrl.TryGetValue(channel, out var url) ? url : null;
    }

    /// <summary>
    /// True se i flussi dal vivo vengono decodificati con la scheda video: dall'impostazione,
    /// salvo che l'app sia stata avviata con --no-hwdec.
    /// </summary>
    public bool UsesHardwareDecoding => _config.HardwareDecoding && !App.NoHardwareDecodingArg;

    /// <summary>
    /// Contatori di LibVLC per il flusso di un canale (fotogrammi mostrati e persi, byte
    /// ricevuti dalla rete, errori del flusso), o null se il canale non sta riproducendo. Valori assoluti
    /// dall'avvio del flusso: ripartono da zero a ogni riconnessione.
    /// </summary>
    public StreamCounters? GetStreamCounters(int channel)
    {
        // Dentro il lock: così il media non può essere smaltito durante la lettura
        lock (_stateLock)
        {
            if (_disposed || !_medias.TryGetValue(channel, out var media)) return null;
            return VlcEngine.ReadCounters(media);
        }
    }

    /// <summary>
    /// Riavvia lo stream per un canale
    /// </summary>
    public void RestartStream(int channel)
    {
        MediaPlayer? player;
        lock (_stateLock)
        {
            _players.TryGetValue(channel, out player);
        }
        if (player == null) return;

        // Stop bloccante fuori dal thread UI; la pausa dà respiro all'NVR
        // tra il TEARDOWN e il nuovo SETUP
        Task.Run(async () =>
        {
            await StopStreamAsync(channel);
            await Task.Delay(100);
            StartStream(channel, player);
        });
    }

    /// <summary>
    /// Rileva la risoluzione video di uno stream RTSP. Per l'RTSP il solo parsing non
    /// basta: serve avviare brevemente lo stream e leggere la dimensione del vout
    /// (come fa ffprobe). Usa un MediaPlayer dedicato e temporaneo. Restituisce null
    /// se non riesce entro il timeout. Usato per la mappa risoluzioni della qualità Auto.
    /// </summary>
    public async Task<(int Width, int Height)?> ProbeResolutionAsync(string url, int timeoutMs = 8000)
    {
        if (_libVLC == null || _disposed) return null;

        Media? media = null;
        MediaPlayer? probePlayer = null;
        VlcDiscardOutput? output = null;
        try
        {
            media = VlcEngine.CreateProbeMedia(_libVLC, url);

            probePlayer = new MediaPlayer(_libVLC) { Media = media };
            output = new VlcDiscardOutput(probePlayer); // senza, LibVLC apre una finestra sua sul desktop
            probePlayer.Play();

            int waited = 0;
            const int step = 200;
            while (waited < timeoutMs && !_disposed)
            {
                uint w = 0, h = 0;
                // Size(0, ...) ritorna le dimensioni del primo vout, disponibili appena
                // il primo frame è decodificato
                if (probePlayer.Size(0, ref w, ref h) && w > 0 && h > 0)
                    return ((int)w, (int)h);

                await Task.Delay(step);
                waited += step;
            }

            // Fallback: le tracce del media, popolate dopo l'avvio
            return VlcEngine.VideoSizeFromTracks(media);
        }
        catch (Exception ex) when (ExpectedFailures.IsVlc(ex) || ex is UriFormatException or OperationCanceledException)
        {
            Log.Warning("CameraService", $"Probe risoluzione fallito ({LogWriter.MaskCredentials(url)}): {ex.Message}");
            return null;
        }
        finally
        {
            // Il probe player è isolato (nessun handler con Dispatcher), Stop è sicuro;
            // invia il TEARDOWN e libera lo slot di connessione
            try { if (probePlayer != null) VlcEngine.StopAndWait(probePlayer); } catch (Exception ex) when (ExpectedFailures.IsVlc(ex)) { }
            probePlayer?.Dispose();
            output?.Dispose(); // dopo il player: finché vive, LibVLC può ancora scrivere nel suo riquadro
            media?.Dispose();
        }
    }

    /// <summary>
    /// Cattura uno snapshot dal player
    /// </summary>
    public bool TakeSnapshot(int channel, string filePath)
    {
        MediaPlayer? player;
        lock (_stateLock)
        {
            _players.TryGetValue(channel, out player);
        }
        return player != null && player.TakeSnapshot(0, filePath, 0, 0);
    }

    /// <summary>
    /// Azzera il contatore tentativi di riconnessione per un canale.
    /// Chiamato via Task.Run dall'handler Playing per evitare inversioni di lock.
    /// </summary>
    private void ResetReconnectAttempts(int channel)
    {
        lock (_stateLock)
        {
            _reconnectAttempts[channel] = 0;
        }
    }

    /// <summary>
    /// Pianifica una riconnessione automatica con backoff progressivo.
    /// Chiamato via Task.Run dagli handler EncounteredError/EndReached.
    /// </summary>
    private void ScheduleReconnect(int channel, MediaPlayer player)
    {
        if (_disposed) return;

        var cameraConfig = _config.Cameras.FirstOrDefault(c => c.Channel == channel);
        if (cameraConfig == null || !cameraConfig.Enabled) return;

        int attempt;
        int delaySeconds;
        CancellationTokenSource cts;

        lock (_stateLock)
        {
            if (_disposed) return;

            // Canale fermato intenzionalmente (cambio layout, impostazioni,
            // disconnessione manuale): nessuna riconnessione automatica
            if (_stoppedChannels.Contains(channel)) return;

            attempt = _reconnectAttempts.GetValueOrDefault(channel) + 1;
            _reconnectAttempts[channel] = attempt;

            delaySeconds = attempt switch
            {
                1 => 5,
                2 => 15,
                3 => 30,
                _ => 60
            };

            // Cancella eventuale retry pendente e registra il nuovo
            if (_pendingStarts.Remove(channel, out var previous))
            {
                previous.Cancel();
                previous.Dispose();
            }
            cts = new CancellationTokenSource();
            _pendingStarts[channel] = cts;
        }

        Log.Warning("CameraService", $"CH{channel}: stream caduto, riconnessione tra {delaySeconds}s (tentativo {attempt})");

        Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delaySeconds * 1000, cts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            // Stop prima del restart: pulisce lo stato interno del player
            // (sicuro: fuori dal lock, fuori dagli handler evento)
            try { VlcEngine.StopAndWait(player); } catch (Exception ex) when (ExpectedFailures.IsVlc(ex)) { }

            StartStreamInternal(channel, player, cts.Token);
        });
    }

    private void OnStatusChanged(int channel, CameraStatus status)
    {
        StatusChanged?.Invoke(this, new CameraStatusEventArgs(channel, status));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Prima ferma tutti gli stream: invia i TEARDOWN RTSP in parallelo
        StopAll();

        // Poi disponi i player
        MediaPlayer[] players;
        lock (_stateLock)
        {
            players = _players.Values.ToArray();
            _players.Clear();
        }
        foreach (var player in players)
        {
            player.Dispose();
        }

        _libVLC?.Dispose();
    }
}

/// <summary>
/// Stati possibili di una telecamera
/// </summary>
public enum CameraStatus
{
    Disconnected,
    Connecting,
    Connected,
    Error
}

/// <summary>
/// Argomenti evento cambio stato telecamera
/// </summary>
public class CameraStatusEventArgs : EventArgs
{
    public int Channel { get; }
    public CameraStatus Status { get; }

    public CameraStatusEventArgs(int channel, CameraStatus status)
    {
        Channel = channel;
        Status = status;
    }
}
