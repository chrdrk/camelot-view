using System.Diagnostics;
using System.IO;
using CamelotView.Localization;
using LibVLCSharp.Shared;

namespace CamelotView.Services;

/// <summary>Esito di un'esportazione clip.</summary>
public enum ClipExportOutcome
{
    /// <summary>Il server ha chiuso lo stream: intervallo scaricato per intero.</summary>
    Completed,
    /// <summary>Durata raggiunta ma nessun EndReached: fermato dal cronometro locale.</summary>
    CompletedByTimeout,
    /// <summary>Fermato dall'utente (o dal cambio vista/chiusura app): file parziale.</summary>
    Cancelled,
    /// <summary>Errore di rete o del muxer.</summary>
    Failed
}

public class ClipExportResult
{
    public ClipExportOutcome Outcome { get; init; }
    public string FilePath { get; init; } = string.Empty;
    public long FileBytes { get; init; }
    public double SecondsRecorded { get; init; }
    public string? Error { get; init; }
    public bool HasData => FileBytes > 0;
}

/// <summary>
/// Esportazione su file di un intervallo registrato dell'NVR, **senza ricodifica**:
/// il flusso H.264 che arriva via RTSP viene rimuxato da LibVLC in MP4 (o MPEG-TS)
/// con un output <c>sout</c>.
///
/// Vincoli del dispositivo rispettati:
/// - una sola sessione RTSP per volta (istanza LibVLC dedicata, un solo MediaPlayer);
///   chi chiama deve fermare prima l'eventuale riproduzione in corso;
/// - <see cref="Stop"/> invia il TEARDOWN e chiude il muxer (per MP4 è lì che viene
///   scritta la <c>moov</c>: senza Stop il file resta illeggibile).
///
/// Tempi: sul path normale il server invia **a tempo reale** (un intervallo di 3 minuti
/// richiede 3 minuti) e <c>player.Time</c> non avanza: l'avanzamento è stimato con un
/// cronometro locale avviato al primo frame.
///
/// Se chi chiama passa anche l'URL del path veloce (<c>recording_comb</c>), l'export lo
/// usa: una <see cref="FastPlaybackSession"/> scarica l'intervallo alla velocità che il
/// registratore concede (20-45 volte il tempo reale) e LibVLC lo rimuxa allo stesso modo.
/// L'avanzamento è allora l'ora di registrazione dell'ultimo fotogramma scaricato. Se la
/// sessione veloce non parte si ripiega sul path normale.
/// </summary>
public sealed class ClipExportService : IDisposable
{
    /// <summary>Margine oltre la durata nominale prima di chiudere per cronometro.</summary>
    public const double GraceSeconds = 3.0;

    /// <summary>Tempo massimo di attesa del primo frame prima di dichiarare fallita la connessione.</summary>
    public const double ConnectTimeoutSeconds = 25.0;

    private LibVLC? _libVLC;
    private MediaPlayer? _player;
    private Media? _media;
    private bool _disposed;

    private readonly Stopwatch _wall = new();   // dall'avvio (include la connessione)
    private readonly Stopwatch _clock = new();  // dal primo frame: stima dei secondi registrati
    private string _path = string.Empty;
    private int _finished;                      // 0 = export in corso

    // Export dal path veloce (null = path normale a tempo reale)
    private FastPlaybackSession? _fast;
    private DateTime _fastStart;
    private double _fastSeconds;                // ultimo avanzamento noto, resta valido dopo la chiusura
    private double _fastStallAt;                // WallSeconds dell'ultimo avanzamento visto da Poll

    /// <summary>Senza dati per questo tempo, un export veloce viene chiuso come completato.</summary>
    private const double FastStallSeconds = 30.0;

    /// <summary>True se l'export in corso usa il path veloce.</summary>
    public bool IsFast => _fast != null;

    /// <summary>Esportazione in corso (dall'avvio fino a completamento/annullamento/errore).</summary>
    public bool IsActive { get; private set; }

    /// <summary>Il server ha iniziato a inviare dati.</summary>
    public bool HasStarted => _clock.IsRunning || _clock.Elapsed > TimeSpan.Zero;

    /// <summary>Durata nominale dell'intervallo, in secondi.</summary>
    public double DurationSeconds { get; private set; }

    /// <summary>Secondi di video ricevuti (stima locale).</summary>
    public double ElapsedSeconds
    {
        get
        {
            var fast = _fast;
            if (fast == null) return _fastSeconds > 0 ? _fastSeconds : _clock.Elapsed.TotalSeconds;
            if (fast.LastPulledTime is { } pulled)
                _fastSeconds = Math.Clamp((pulled - _fastStart).TotalSeconds, 0, DurationSeconds);
            return _fastSeconds;
        }
    }

    /// <summary>Secondi dall'avvio, connessione inclusa.</summary>
    public double WallSeconds => _wall.Elapsed.TotalSeconds;

    /// <summary>Avanzamento 0..1 sulla durata dell'intervallo.</summary>
    public double Progress => DurationSeconds <= 0 ? 0 : Math.Clamp(ElapsedSeconds / DurationSeconds, 0, 1);

    public string FilePath => _path;

    /// <summary>Byte già scritti sul file (cresce durante l'export).</summary>
    public long FileBytes
    {
        get
        {
            try { return _path.Length > 0 && File.Exists(_path) ? new FileInfo(_path).Length : 0; }
            catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex)) { return 0; }
        }
    }

    /// <summary>Primo frame ricevuto: da qui parte la stima dell'avanzamento.</summary>
    public event EventHandler? Started;

    /// <summary>Esportazione conclusa, in qualunque modo. Sollevato una sola volta per export.</summary>
    public event EventHandler<ClipExportResult>? Finished;

    /// <summary>
    /// Avvia l'export. <paramref name="outputPath"/> determina il muxer:
    /// <c>.ts</c> → MPEG-TS, qualsiasi altra estensione → MP4.
    /// </summary>
    /// <param name="fastUrl">URL del path veloce per lo stesso intervallo, o null per il path normale.</param>
    /// <param name="start">Inizio dell'intervallo (serve con <paramref name="fastUrl"/>).</param>
    /// <param name="stop">Fine dell'intervallo (serve con <paramref name="fastUrl"/>).</param>
    public void Start(string url, double durationSeconds, string outputPath,
        string? fastUrl = null, DateTime start = default, DateTime stop = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsActive) throw new InvalidOperationException(RecordingsText.ExportAlreadyRunning);

        EnsureInitialized();

        _path = outputPath;
        DurationSeconds = Math.Max(1, durationSeconds);
        _finished = 0;
        _clock.Reset();
        _wall.Restart();
        _fast = null;
        _fastSeconds = 0;
        _fastStallAt = 0;
        IsActive = true;

        // Il muxer mp4 scrive l'indice (moov) alla chiusura: serve un file scrivibile
        // e seekabile. Un residuo di un export precedente va rimosso, altrimenti il
        // muxer scriverebbe in coda a dati vecchi.
        try { if (File.Exists(_path)) File.Delete(_path); } catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex)) { /* il sout fallirà e lo segnalerà */ }

        var mux = Path.GetExtension(_path).Equals(".ts", StringComparison.OrdinalIgnoreCase) ? "ts" : "mp4";

        if (fastUrl != null)
        {
            var session = new FastPlaybackSession(fastUrl, stop);
            session.Start();
            if (session.WaitForFirstFrame(4000))
            {
                _fast = session;
                _fastStart = start;
            }
            else
            {
                Log.Warning("ClipExport", $"Path veloce non disponibile ({session.Error ?? "nessun dato"}): uso quello a tempo reale");
                session.Dispose();
            }
        }

        // Nessuna ricodifica, e nessuna finestra video (le uscite dummy dell'istanza sono
        // un'ulteriore rete di sicurezza, vedi EnsureInitialized)
        _media = VlcEngine.CreateExportMedia(_libVLC!, url, _fast?.Input, mux, _path);

        Log.Info("ClipExport", $"Avvio mux={mux} durata={DurationSeconds:F0}s {(_fast != null ? "path veloce" : "tempo reale")} dst={_path}");
        Log.Info("ClipExport", $"URL {LogWriter.MaskCredentials(url)}");
        _player!.Play(_media);
    }

    /// <summary>
    /// Da chiamare periodicamente (timer della UI): chiude l'export quando la durata
    /// è stata raggiunta o quando il server non risponde. Il server non sempre manda
    /// EndReached, quindi il cronometro locale è l'unica terminazione affidabile.
    /// </summary>
    public void Poll()
    {
        if (!IsActive) return;
        if (!HasStarted)
        {
            if (WallSeconds > ConnectTimeoutSeconds)
                Complete(ClipExportOutcome.Failed, RecordingsText.NoResponseFromDevice);
            return;
        }
        var fast = _fast;
        if (fast != null)
        {
            // La fine arriva da LibVLC (EndReached) quando la sessione ha consegnato tutto.
            // Qui si coprono i due casi in cui non arriverebbe: sessione caduta, o ferma.
            if (fast.Error != null)
            {
                Complete(ClipExportOutcome.Failed, fast.Error);
                return;
            }
            double seconds = ElapsedSeconds;
            if (seconds > _fastProgressSeen)
            {
                _fastProgressSeen = seconds;
                _fastStallAt = WallSeconds;
            }
            else if (WallSeconds - _fastStallAt > FastStallSeconds)
            {
                Complete(ClipExportOutcome.CompletedByTimeout, null);
            }
            return;
        }
        if (ElapsedSeconds >= DurationSeconds + GraceSeconds)
            Complete(ClipExportOutcome.CompletedByTimeout, null);
    }

    /// <summary>Annulla l'export in corso: chiude comunque il file (resta la parte scaricata).</summary>
    public void Cancel() => Complete(ClipExportOutcome.Cancelled, null);

    /// <summary>
    /// Ferma la sessione RTSP senza sollevare <see cref="Finished"/> (chiusura app).
    /// Sincrono: al termine il TEARDOWN è partito e il file è chiuso.
    /// NON va chiamato da un handler di evento LibVLC (vedi <see cref="Complete"/>).
    /// </summary>
    public void Stop()
    {
        Interlocked.Exchange(ref _finished, 1);
        StopPlayer();
        IsActive = false;
    }

    private void EnsureInitialized()
    {
        if (_libVLC != null) return;
        _libVLC = VlcEngine.CreateExportInstance();
        _player = new MediaPlayer(_libVLC);
        _player.Playing += (s, e) =>
        {
            if (!_clock.IsRunning) _clock.Start();
            Log.Info("ClipExport", "Primo frame: registrazione in corso");
            Started?.Invoke(this, EventArgs.Empty);
        };
        _player.EndReached += (s, e) => Complete(ClipExportOutcome.Completed, null);
        _player.EncounteredError += (s, e) => Complete(ClipExportOutcome.Failed, RecordingsText.RtspStreamError);
        Log.Debug("ClipExport", "LibVLC inizializzato");
    }

    /// <summary>
    /// Conclude l'export una sola volta, da qualunque thread (eventi LibVLC inclusi).
    ///
    /// ATTENZIONE (verificato): chiamare <c>MediaPlayer.Stop()</c> dal thread che
    /// esegue gli eventi LibVLC (EndReached/EncounteredError) manda in stallo la
    /// chiusura della catena sout — l'MP4 resta **senza atomo moov**, quindi
    /// illeggibile. Lo Stop viene perciò sempre eseguito su un thread separato.
    /// </summary>
    private void Complete(ClipExportOutcome outcome, string? error)
    {
        if (Interlocked.Exchange(ref _finished, 1) != 0) return;

        var seconds = ElapsedSeconds;
        _clock.Stop();
        _wall.Stop();

        Task.Run(() =>
        {
            // Lo Stop invia il TEARDOWN e chiude il muxer: la dimensione definitiva
            // del file (per MP4 completo di moov) si conosce solo dopo.
            StopPlayer();
            IsActive = false;

            var result = new ClipExportResult
            {
                Outcome = outcome,
                FilePath = _path,
                FileBytes = FileBytes,
                SecondsRecorded = seconds,
                Error = error
            };
            Log.Info("ClipExport", $"Fine: {outcome} {result.FileBytes} byte, {seconds:F1}s registrati{(error != null ? $" — {error}" : "")}");
            Finished?.Invoke(this, result);
        });
    }

    private readonly object _stopLock = new();
    private double _fastProgressSeen;

    private void StopPlayer()
    {
        lock (_stopLock)
        {
            try
            {
                // PRIMA si sblocca la lettura: LibVLC non si ferma se è bloccato a leggere dalla sessione
                _fast?.Abort();
                if (_player != null && _player.State != VLCState.NothingSpecial && _player.State != VLCState.Stopped)
                    VlcEngine.StopAndWait(_player);
            }
            catch (Exception ex) when (ExpectedFailures.IsVlc(ex) || ExpectedFailures.IsNetwork(ex))
            {
                Log.Warning("ClipExport", $"Stop: {ex.Message}");
            }
            _media?.Dispose();
            _media = null;
            var fast = _fast;
            if (fast != null)
            {
                _ = ElapsedSeconds;            // fissa l'ultimo avanzamento prima di chiudere
                _fast = null;
                fast.Dispose();                // TEARDOWN della sessione veloce
            }
            _fastProgressSeen = 0;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            Stop();
            _player?.Dispose();
            _libVLC?.Dispose();
        }
        catch (Exception ex) when (ExpectedFailures.IsVlc(ex) || ExpectedFailures.IsNetwork(ex))
        {
            Log.Warning("ClipExport", $"Dispose: {ex.Message}");
        }
        _player = null;
        _libVLC = null;
    }
}
