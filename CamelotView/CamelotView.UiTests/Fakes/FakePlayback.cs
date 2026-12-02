using System.Globalization;
using System.Text.RegularExpressions;

namespace CamelotView.UiTests.Fakes;

/// <summary>
/// L'intervallo chiesto in un indirizzo di riproduzione dei registratori antsvision:
/// <c>/recording?ch=…&amp;stream=…&amp;start=yyyyMMddHHmmss&amp;stop=…</c> (a tempo reale) o lo stesso
/// con <c>/recording_comb?</c> (formato veloce AntsComb).
/// </summary>
public sealed partial record PlaybackRequest(bool Fast, int Channel, bool SubStream, DateTime Start, DateTime Stop)
{
    public double DurationSeconds => Math.Max(1, (Stop - Start).TotalSeconds);

    [GeneratedRegex(@"^/(recording|recording_comb)\?", RegexOptions.CultureInvariant)]
    private static partial Regex PathStart();

    [GeneratedRegex(@"(?:\?|&)(ch|stream|start|stop)=([^&/]*)", RegexOptions.CultureInvariant)]
    private static partial Regex Field();

    /// <summary>L'intervallo chiesto, o null se il percorso non è una riproduzione (o è incompleto).</summary>
    public static PlaybackRequest? Parse(string path)
    {
        var kind = PathStart().Match(path);
        if (!kind.Success) return null;
        var fields = Field().Matches(path).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value, StringComparer.Ordinal);
        if (!fields.TryGetValue("ch", out var ch) || !int.TryParse(ch, CultureInfo.InvariantCulture, out var channel)) return null;
        if (!TryTime(fields, "start", out var start) || !TryTime(fields, "stop", out var stop)) return null;
        return new PlaybackRequest(kind.Groups[1].Value == "recording_comb", channel, fields.GetValueOrDefault("stream") == "1", start, stop);
    }

    private static bool TryTime(Dictionary<string, string> fields, string name, out DateTime time)
    {
        time = default;
        return fields.TryGetValue(name, out var text) &&
               DateTime.TryParseExact(text, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }
}

/// <summary>Come è finita una sessione di riproduzione, visto dal finto registratore.</summary>
public enum FakePlaybackEnd
{
    /// <summary>Ancora aperta.</summary>
    Open,

    /// <summary>TEARDOWN ricevuto (riproduzione a tempo reale: il client chiude subito, ed è corretto).</summary>
    Teardown,

    /// <summary>Riproduzione veloce: TEARDOWN, poi il client ha letto fino al silenzio e ha chiuso con garbo.</summary>
    TeardownAndDrained,

    /// <summary>
    /// Riproduzione veloce: dopo il TEARDOWN il client ha chiuso con dati ancora da leggere (RESET).
    /// Sul registratore vero così il TEARDOWN può andare perso e la sessione resta appesa.
    /// </summary>
    ResetAfterTeardown,

    /// <summary>Riproduzione veloce: dopo il TEARDOWN il client non ha chiuso il collegamento entro qualche secondo.</summary>
    LeftOpenAfterTeardown,

    /// <summary>Collegamento chiuso senza TEARDOWN.</summary>
    ClosedWithoutTeardown,
}

/// <summary>
/// Una sessione di riproduzione di una registrazione come la vede il finto registratore: cosa è
/// stato chiesto, i comandi ricevuti, i fotogrammi mandati e come si è chiusa. Le prove la leggono
/// da <see cref="FakeRtspServer.Playbacks"/>.
/// </summary>
public sealed class FakePlayback
{
    private readonly object _lock = new();
    private readonly List<double?> _playRanges = [];
    private long _framesSent;
    private DateTime? _firstFrame;
    private DateTime? _lastFrame;
    private int _pauses;

    internal FakePlayback(int connection, PlaybackRequest request, int fps)
    {
        Connection = connection;
        Request = request;
        Fps = fps;
        NextFrame = FrameOf(request.Start);
        Ssrc = (uint)Random.Shared.NextInt64(1, uint.MaxValue);
        Seq = (ushort)Random.Shared.Next(65536);
    }

    /// <summary>Il collegamento RTSP (numero progressivo nel registro del finto registratore).</summary>
    public int Connection { get; }

    public PlaybackRequest Request { get; }
    public int Channel => Request.Channel;
    public bool Fast => Request.Fast;
    public bool SubStream => Request.SubStream;
    public int Fps { get; }

    /// <summary>Istante del primo PLAY, dall'avvio del finto registratore.</summary>
    public TimeSpan? Opened { get; internal set; }

    /// <summary>Istante della chiusura (TEARDOWN o collegamento chiuso).</summary>
    public TimeSpan? Closed { get; internal set; }

    public FakePlaybackEnd End { get; private set; }

    /// <summary>Il punto di partenza di ogni PLAY in secondi dall'inizio dell'intervallo (Range npt), null se senza Range.</summary>
    public IReadOnlyList<double?> PlayRanges
    {
        get { lock (_lock) return [.. _playRanges]; }
    }

    public int Pauses => Volatile.Read(ref _pauses);
    public long FramesSent => Interlocked.Read(ref _framesSent);

    /// <summary>Ora di registrazione del primo e dell'ultimo fotogramma mandati.</summary>
    public DateTime? FirstFrameTime
    {
        get { lock (_lock) return _firstFrame; }
    }

    public DateTime? LastFrameTime
    {
        get { lock (_lock) return _lastFrame; }
    }

    // ---- stato del flusso, usato dal server
    internal long NextFrame;
    internal ushort Seq;
    internal uint Ssrc;
    internal CancellationTokenSource? Streaming;

    /// <summary>Numero del fotogramma dalla mezzanotte del giorno dell'intervallo: è anche il numero progressivo e la base dei tempi.</summary>
    internal long FrameOf(DateTime time) => (long)Math.Floor((time - Request.Start.Date).TotalSeconds * Fps);

    internal DateTime TimeOf(long frame) => Request.Start.Date.AddTicks(frame * TimeSpan.TicksPerSecond / Fps);

    /// <summary>Secondi dall'inizio dell'intervallo del prossimo fotogramma da mandare.</summary>
    internal double PositionSeconds => (NextFrame - FrameOf(Request.Start)) / (double)Fps;

    internal void Played(double? range)
    {
        lock (_lock) _playRanges.Add(range);
    }

    internal void Paused() => Interlocked.Increment(ref _pauses);

    internal void FrameSent(long frame)
    {
        var time = TimeOf(frame);
        lock (_lock)
        {
            _firstFrame ??= time;
            _lastFrame = time;
        }
        NextFrame = frame + 1;
        Interlocked.Increment(ref _framesSent);
    }

    internal void Ended(FakePlaybackEnd end)
    {
        if (End is FakePlaybackEnd.Open or FakePlaybackEnd.Teardown) End = end;
    }

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture,
            $"rtsp{Connection} CH{Channel}{(SubStream ? " sub" : "")} {(Fast ? "veloce" : "tempo reale")} {Request.Start:HH:mm:ss}-{Request.Stop:HH:mm:ss}: " +
            $"PLAY [{string.Join(", ", PlayRanges.Select(r => r?.ToString("F1", CultureInfo.InvariantCulture) ?? "-"))}], pause {Pauses}, " +
            $"{FramesSent} fotogrammi ({FirstFrameTime:HH:mm:ss.f} → {LastFrameTime:HH:mm:ss.f}), {End}");
}
