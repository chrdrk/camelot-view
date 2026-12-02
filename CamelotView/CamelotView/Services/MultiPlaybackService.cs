using CamelotView.Localization;
using LibVLCSharp.Shared;

namespace CamelotView.Services;

/// <summary>Un canale della riproduzione multipla.</summary>
public sealed class MultiPlaybackSlot
{
    public int Channel { get; init; }
    public string Name { get; init; } = string.Empty;

    /// <summary>True se il canale sta usando la registrazione del flusso principale.</summary>
    public bool IsMainStream { get; internal set; }

    /// <summary>False se il registratore non ha avviato questo canale (per esempio troppe sessioni).</summary>
    public bool Started { get; internal set; }

    /// <summary>Messaggio dell'ultimo errore del canale, se c'è stato.</summary>
    public string? Error { get; internal set; }

    /// <summary>Posizione del canale, in secondi dall'inizio dell'intervallo.</summary>
    public double PositionSeconds => Service.PositionSeconds;

    internal PlaybackService Service { get; init; } = null!;
    internal bool Held { get; set; }

    /// <summary>Player da agganciare al VideoView del riquadro, prima di avviare.</summary>
    public MediaPlayer Player => Service.EnsurePlayer();
}

/// <summary>
/// Riproduzione di più canali insieme, allineati sull'ora di registrazione.
///
/// Ogni canale ha il suo <see cref="PlaybackService"/> sul path veloce (anche a x1: è
/// l'unico che dà l'ora esatta di ogni fotogramma) e quindi la sua sessione RTSP sul
/// registratore. Regole, pensate per non caricarlo:
///  - al massimo <see cref="MaxChannels"/> canali;
///  - con uno o due canali si usa il flusso principale, da tre in su il secondario
///    (640×360), tranne un solo canale «promosso» al principale;
///  - se il registratore rifiuta un canale, gli altri proseguono.
///
/// Sincronia: chi è più avanti del canale più indietro viene trattenuto finché non
/// viene raggiunto. Le sessioni partono con ritardi diversi e ognuna ha il suo
/// orologio: senza questa correzione i riquadri si sfaserebbero.
/// </summary>
public sealed class MultiPlaybackService : IDisposable
{
    /// <summary>Tetto dei canali contemporanei (il registratore ne regge 8, ma è condiviso con altri client).</summary>
    public const int MaxChannels = 4;

    /// <summary>Fino a quanti canali si usa il flusso principale per tutti.</summary>
    public const int MainStreamUpTo = 2;

    // Soglie della sincronia, in secondi di orologio (lo scarto in secondi di registrazione
    // va diviso per la velocità): oltre la prima si trattiene, sotto la seconda si rilascia
    private const double HoldAboveSeconds = 0.30;
    private const double ReleaseBelowSeconds = 0.10;
    private const int SyncPeriodMs = 200;
    private const int SessionReleaseMs = 200;  // tempo lasciato al registratore per liberare le sessioni chiuse
    private const int RetryDelayMs = 700;

    private readonly object _lock = new();
    private readonly List<MultiPlaybackSlot> _slots = new();
    private LibVLC? _libVlc;
    private Timer? _syncTimer;
    private bool _disposed;

    private DateTime _start;
    private DateTime _stop;
    private Func<int, bool, DateTime, DateTime, string?>? _urlFactory;
    private int? _promoted;
    private bool _paused;

    /// <summary>Canali della riproduzione in corso (vuoto se non c'è).</summary>
    public IReadOnlyList<MultiPlaybackSlot> Slots
    {
        get { lock (_lock) return _slots.ToList(); }
    }

    public bool IsActive
    {
        get { lock (_lock) return _slots.Count > 0; }
    }

    public bool IsPaused => _paused;
    public int Rate { get; private set; } = 1;
    public double DurationSeconds { get; private set; }

    /// <summary>Canale promosso al flusso principale, se la griglia è sul secondario.</summary>
    public int? PromotedChannel => _promoted;

    /// <summary>Posizione comune: quella del canale più indietro fra quelli in riproduzione.</summary>
    public double PositionSeconds
    {
        get
        {
            lock (_lock)
            {
                var running = _slots.Where(s => s.Started && !s.Service.HasEnded).ToList();
                if (running.Count == 0)
                    return _slots.Any(s => s.Started) ? DurationSeconds : 0;
                return running.Min(s => s.Service.PositionSeconds);
            }
        }
    }

    /// <summary>True quando tutti i canali partiti sono arrivati in fondo.</summary>
    public bool HasEnded
    {
        get
        {
            lock (_lock)
            {
                var started = _slots.Where(s => s.Started).ToList();
                return started.Count > 0 && started.All(s => s.Service.HasEnded);
            }
        }
    }

    /// <summary>
    /// Prepara i canali (uno per riquadro) senza ancora avviarli: chi chiama aggancia
    /// ogni <see cref="MultiPlaybackSlot.Player"/> al suo VideoView e poi chiama <see cref="Start"/>.
    /// </summary>
    /// <param name="channels">Canali da riprodurre, al massimo <see cref="MaxChannels"/> (gli altri sono ignorati).</param>
    /// <param name="urlFactory">URL veloce per (canale, flusso secondario, inizio, fine); null se non disponibile.</param>
    public IReadOnlyList<MultiPlaybackSlot> Prepare(IEnumerable<(int Channel, string Name)> channels,
        DateTime start, DateTime stop, Func<int, bool, DateTime, DateTime, string?> urlFactory)
    {
        Stop();
        lock (_lock)
        {
            _libVlc ??= PlaybackService.CreateLibVlc();
            _start = start;
            _stop = stop;
            _urlFactory = urlFactory;
            _promoted = null;
            _paused = false;
            Rate = 1;
            DurationSeconds = Math.Max(1, (stop - start).TotalSeconds);

            foreach (var (channel, name) in channels.Take(MaxChannels))
            {
                var slot = new MultiPlaybackSlot { Channel = channel, Name = name, Service = new PlaybackService(_libVlc) };
                slot.Service.Error += (s, msg) => slot.Error = msg;
                _slots.Add(slot);
            }
            return _slots.ToList();
        }
    }

    /// <summary>Avvia tutti i canali preparati. Ritorna quanti sono partiti.</summary>
    public int Start()
    {
        lock (_lock)
        {
            foreach (var slot in _slots)
                slot.IsMainStream = _slots.Count <= MainStreamUpTo;
            StartSlots(_slots, 0);
            int started = _slots.Count(s => s.Started);
            Log.Info("MultiPlayback", $"Avviati {started} canali su {_slots.Count}");
            _syncTimer?.Dispose();
            _syncTimer = new Timer(_ => Sync(), null, SyncPeriodMs, SyncPeriodMs);
            return started;
        }
    }

    /// <summary>
    /// Porta un canale al flusso principale (e riporta al secondario quello promosso prima).
    /// Con uno o due canali non fa nulla: sono già tutti sul principale. Passare null toglie la promozione.
    /// </summary>
    public void Promote(int? channel)
    {
        lock (_lock)
        {
            if (_slots.Count <= MainStreamUpTo || channel == _promoted) return;
            var position = PositionSeconds;
            var changed = _slots.Where(s => s.Started && s.IsMainStream != (s.Channel == channel)).ToList();
            foreach (var slot in changed)
                slot.IsMainStream = slot.Channel == channel;
            StartSlots(changed, position);                    // nuova sessione dall'altro flusso, stesso punto
            _promoted = channel;
            Log.Info("MultiPlayback", $"Flusso principale su {(channel == null ? "nessun canale" : $"CH{channel}")}");
        }
    }

    public void Pause()
    {
        lock (_lock)
        {
            if (_paused) return;
            _paused = true;
            foreach (var slot in _slots.Where(s => s.Started)) slot.Service.Hold(true);
        }
    }

    public void Resume()
    {
        lock (_lock)
        {
            if (!_paused) return;
            _paused = false;
            foreach (var slot in _slots.Where(s => s.Started))
            {
                slot.Held = false;
                slot.Service.Hold(false);
            }
        }
    }

    public void SetRate(int rate)
    {
        lock (_lock)
        {
            Rate = Math.Clamp(rate, 1, 8);
            foreach (var slot in _slots.Where(s => s.Started)) slot.Service.SetRate(Rate);
        }
    }

    /// <summary>Sposta tutti i canali allo stesso punto (una nuova sessione per ciascuno).</summary>
    public void Seek(double seconds)
    {
        lock (_lock)
        {
            seconds = Math.Clamp(seconds, 0, DurationSeconds);
            StartSlots(_slots, seconds);
        }
    }

    /// <summary>Ferma tutto e chiude le sessioni (TEARDOWN per ciascuna).</summary>
    public void Stop()
    {
        List<MultiPlaybackSlot> old;
        lock (_lock)
        {
            _syncTimer?.Dispose();
            _syncTimer = null;
            old = _slots.ToList();
            _slots.Clear();
            _promoted = null;
            _paused = false;
            Rate = 1;
        }
        if (old.Count == 0) return;
        Log.Info("MultiPlayback", $"Stop ({old.Count} canali)");
        // In parallelo: ogni chiusura aspetta che il registratore smetta di inviare
        Parallel.ForEach(old, slot => slot.Service.Dispose());
    }

    public bool TakeSnapshot(int channel, string filePath)
    {
        lock (_lock)
        {
            var slot = _slots.FirstOrDefault(s => s.Channel == channel && s.Started);
            return slot != null && slot.Service.TakeSnapshot(filePath);
        }
    }

    /// <summary>
    /// Avvia (o riavvia da un altro punto) più canali in parallelo: ognuno apre la sua sessione,
    /// e farlo in fila moltiplicherebbe l'attesa per il numero di canali.
    /// </summary>
    private void StartSlots(IReadOnlyCollection<MultiPlaybackSlot> slots, double offsetSeconds)
    {
        // Prima si chiudono TUTTE le sessioni in corso di questi canali, poi si aprono le nuove:
        // il registratore ha un tetto di sessioni e impiega un attimo a liberarle. Aprendo le
        // nuove mentre le vecchie sono ancora contate, alcune verrebbero rifiutate.
        if (slots.Any(s => s.Started))
        {
            Parallel.ForEach(slots, slot => slot.Service.Stop());
            Thread.Sleep(SessionReleaseMs);
        }

        Parallel.ForEach(slots, slot => slot.Started = StartSlot(slot, offsetSeconds));

        // Un rifiuto può essere solo questione di tempi: un secondo tentativo, uno alla volta
        foreach (var slot in slots.Where(s => !s.Started))
        {
            Thread.Sleep(RetryDelayMs);
            slot.Started = StartSlot(slot, offsetSeconds);
        }

        foreach (var slot in slots)
        {
            slot.Held = false;
            if (slot.Started && _paused) slot.Service.Hold(true);
        }
    }

    private bool StartSlot(MultiPlaybackSlot slot, double offsetSeconds)
    {
        var factory = _urlFactory!;
        bool sub = !slot.IsMainStream;
        slot.Error = null;
        // Il modo normale non serve mai qui: se il path veloce non parte il canale resta fermo
        bool ok = slot.Service.Play(_start, _stop,
            (a, b) => factory(slot.Channel, sub, a, b) ?? string.Empty,
            (a, b) => factory(slot.Channel, sub, a, b),
            preferFast: true, startOffset: offsetSeconds, rate: Rate);
        if (!ok)
        {
            slot.Error ??= RecordingsText.RecorderDidNotStartPlayback;
            Log.Warning("MultiPlayback", $"CH{slot.Channel} non partito: {slot.Error}");
        }
        return ok;
    }

    /// <summary>Trattiene chi è avanti rispetto al canale più indietro, rilascia chi è stato raggiunto.</summary>
    private void Sync()
    {
        if (!Monitor.TryEnter(_lock)) return;       // un comando è in corso: si riallinea al giro dopo
        try
        {
            if (_paused || _disposed) return;
            var running = _slots.Where(s => s.Started && !s.Service.HasEnded).ToList();
            if (running.Count < 2) return;

            var positions = running.ToDictionary(s => s, s => s.Service.PositionSeconds);
            double behind = positions.Values.Min();
            foreach (var slot in running)
            {
                double aheadSeconds = (positions[slot] - behind) / Rate;
                if (!slot.Held && aheadSeconds > HoldAboveSeconds)
                {
                    slot.Service.Hold(true);
                    slot.Held = true;
                }
                else if (slot.Held && aheadSeconds < ReleaseBelowSeconds)
                {
                    slot.Service.Hold(false);
                    slot.Held = false;
                }
            }
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _libVlc?.Dispose();
        _libVlc = null;
    }
}
