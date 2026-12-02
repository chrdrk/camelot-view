using LibVLCSharp.Shared;

namespace CamelotView.Services;

/// <summary>
/// L'unico punto del programma che conosce i dettagli di LibVLC destinati a cambiare con la
/// versione 4: come si creano le istanze e i media, i nomi delle opzioni, come si ferma un
/// player e si aspetta che abbia finito, in che unità è il tempo, come si leggono contatori
/// e tracce. Il resto del codice chiede «un media dal vivo senza audio» o «ferma e aspetta»
/// e non nomina le opzioni.
///
/// Non cambia nessun comportamento rispetto a prima: raccoglie codice che era sparso in
/// cinque servizi. Cosa andrà riscritto qui il giorno della migrazione è elencato in
/// <c>docs/MIGRAZIONE-LIBVLC4.md</c>.
/// </summary>
public static class VlcEngine
{
    private static readonly object InitLock = new();
    private static bool _initialized;

    /// <summary>Carica le librerie native. Si può chiamare più volte.</summary>
    public static void Initialize()
    {
        lock (InitLock)
        {
            if (_initialized) return;
            Core.Initialize();
            _initialized = true;
        }
    }

    // ------------------------------------------------------------------ istanze
    //
    // Più istanze con opzioni globali diverse, non una sola: con LibVLC 3 «--vout=dummy»,
    // «--aout=dummy» e «--no-audio» valgono per l'intera istanza.

    /// <summary>
    /// Istanza per i flussi dal vivo. <paramref name="extraOptions"/> sono le opzioni di prova
    /// della variabile CAMELOTVIEW_VLC_ARGS.
    /// </summary>
    public static LibVLC CreateLiveInstance(IEnumerable<string>? extraOptions = null)
    {
        Initialize();
        var options = new List<string>
        {
            "--rtsp-tcp",                       // RTSP su TCP invece che UDP
            "--network-caching=1000",           // attesa di rete di 1 s, per stabilità
            "--rtsp-frame-buffer-size=1000000", // fotogrammi fino a 1 MB (di serie 250 kB)
            "--quiet",
            // Di serie il decodificatore apre un thread per core PER OGNI flusso, ognuno con
            // le sue copie dei fotogrammi: con la scheda video che decodifica non servono, e
            // senza bastano (un flusso Full HD costa il 5% di un core veloce). Misurato con 6
            // flussi principali: 1,88 GB -> 1,64 GB di RAM, sempre 25 fotogrammi/s senza persi
            "--avcodec-threads=2"
        };
        if (extraOptions != null) options.AddRange(extraOptions);
        return new LibVLC(options.ToArray());
    }

    /// <summary>Istanza per riprodurre le registrazioni (un canale o più canali insieme).</summary>
    public static LibVLC CreatePlaybackInstance()
    {
        Initialize();
        return new LibVLC(
            "--rtsp-tcp",
            "--network-caching=1000",
            "--rtsp-frame-buffer-size=1000000",
            "--quiet");
    }

    /// <summary>
    /// Istanza per esportare una clip: nessuna uscita video né audio (rete di sicurezza: la
    /// catena di esportazione non ne crea comunque).
    /// </summary>
    public static LibVLC CreateExportInstance()
    {
        Initialize();
        return new LibVLC(
            "--rtsp-tcp",
            "--network-caching=1000",
            "--rtsp-frame-buffer-size=1000000",
            "--quiet",
            "--vout=dummy",
            "--aout=dummy");
    }

    /// <summary>Istanza per la cattura dei fotogrammi in memoria (rilevamento del movimento sui pixel).</summary>
    public static LibVLC CreateCaptureInstance()
    {
        Initialize();
        return new LibVLC(
            "--rtsp-tcp",
            "--rtsp-frame-buffer-size=1000000",
            "--no-audio",
            "--quiet",
            "--no-video-title-show");
    }

    // ------------------------------------------------------------------ media

    /// <summary>
    /// Media di un flusso dal vivo. L'audio si decide all'apertura; anche spento, LibVLC elenca
    /// la traccia audio del flusso (è così che si sa se una telecamera ce l'ha).
    /// </summary>
    public static Media CreateLiveMedia(LibVLC libVlc, string url, bool audio, bool hardwareDecoding)
    {
        var media = new Media(libVlc, new Uri(url));
        media.AddOption(":rtsp-tcp");
        if (!audio) media.AddOption(":no-audio");
        if (!hardwareDecoding) media.AddOption(":avcodec-hw=none");
        return media;
    }

    /// <summary>Media per leggere brevemente un flusso senza mostrarlo (misura della risoluzione).</summary>
    public static Media CreateProbeMedia(LibVLC libVlc, string url)
    {
        var media = new Media(libVlc, new Uri(url));
        media.AddOption(":rtsp-tcp");
        media.AddOption(":no-audio");
        media.AddOption(":avcodec-hw=none"); // l'uscita è in memoria: niente superfici della scheda video
        return media;
    }

    /// <summary>Media per la cattura dei fotogrammi in memoria: senza audio, decodifica con il processore.</summary>
    public static Media CreateCaptureMedia(LibVLC libVlc, string url)
    {
        var media = new Media(libVlc, new Uri(url));
        media.AddOption(":rtsp-tcp");
        media.AddOption(":no-audio");
        media.AddOption(":avcodec-hw=none");
        return media;
    }

    /// <summary>Media di una registrazione riprodotta a tempo reale dal registratore.</summary>
    public static Media CreateRecordingMedia(LibVLC libVlc, string url)
    {
        var media = new Media(libVlc, new Uri(url));
        media.AddOption(":rtsp-tcp");
        return media;
    }

    /// <summary>
    /// Media di una registrazione scaricata dall'app e passata a LibVLC come MPEG-TS con i tempi
    /// veri dei fotogrammi. La lettura anticipata va tenuta corta: di serie LibVLC si prenderebbe
    /// 16 MB, cioè minuti di flusso secondario scaricati dal registratore senza motivo.
    /// </summary>
    public static Media CreateFastRecordingMedia(LibVLC libVlc, MediaInput input) =>
        new(libVlc, input,
            ":demux=ts",
            ":network-caching=300",
            ":file-caching=300",
            ":prefetch-buffer-size=256",
            ":prefetch-read-size=32768");

    /// <summary>
    /// Media per esportare una clip senza ricodifica: «#std» rimuxa e basta, e senza «display»
    /// nella catena non viene creata nessuna finestra video. La sorgente è l'indirizzo RTSP
    /// oppure, per il path veloce, la sorgente alimentata dall'app.
    /// </summary>
    public static Media CreateExportMedia(LibVLC libVlc, string url, MediaInput? fastInput, string mux, string outputPath)
    {
        Media media;
        if (fastInput != null)
        {
            media = new Media(libVlc, fastInput, ":demux=ts");
        }
        else
        {
            media = new Media(libVlc, new Uri(url));
            media.AddOption(":rtsp-tcp");
        }
        media.AddOption($":sout=#std{{access=file,mux={mux},dst={outputPath}}}");
        return media;
    }

    // ------------------------------------------------------------------ arresto

    /// <summary>
    /// Ferma il player e ritorna a sessione chiusa (TEARDOWN inviato).
    ///
    /// Lo Stop nativo non va mai eseguito sul thread dell'interfaccia: se il flusso sta creando
    /// la sua uscita video, Stop aspetta l'uscita video e l'uscita video aspetta la finestra,
    /// cioè chi sta chiamando, e l'app si blocca per sempre. Da quel thread lo esegue quindi
    /// un thread del pool e qui si aspetta: l'ordine dei comandi resta lo stesso e questa
    /// attesa lascia passare i messaggi fra finestre (provato: cinque cambi di vista durante
    /// l'avvio dei flussi senza blocchi, contro il blocco al secondo con lo Stop diretto).
    /// Da un thread in background si ferma direttamente.
    /// </summary>
    public static void StopAndWait(MediaPlayer player)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            Task.Run(player.Stop).GetAwaiter().GetResult();
        else
            player.Stop();
    }

    // ------------------------------------------------------------------ tempo

    /// <summary>Posizione del player in millisecondi, o -1 se non disponibile.</summary>
    public static long GetTimeMs(MediaPlayer player) => player.Time;

    /// <summary>Salta alla posizione indicata, in millisecondi.</summary>
    public static void SeekMs(MediaPlayer player, long milliseconds) => player.Time = milliseconds;

    // ------------------------------------------------------------------ contatori e tracce

    /// <summary>
    /// Contatori del flusso: fotogrammi mostrati e persi, errori, byte arrivati. I byte sono
    /// quelli del demux: con RTSP il contatore «ReadBytes» resta a zero.
    /// </summary>
    public static StreamCounters ReadCounters(Media media)
    {
        var stats = media.Statistics;
        return new StreamCounters(stats.DisplayedPictures, stats.LostPictures, stats.DemuxCorrupted, stats.DemuxDiscontinuity, stats.DemuxReadBytes);
    }

    /// <summary>
    /// True se il flusso in riproduzione contiene una traccia audio. Conta ciò che c'è davvero
    /// nel flusso, anche quando l'audio è spento con «:no-audio».
    /// </summary>
    public static bool HasAudioTrack(MediaPlayer player) => player.AudioTrackDescription.Any(d => d.Id >= 0);

    /// <summary>Dimensioni del video lette dalle tracce del media (popolate dopo l'avvio), o null.</summary>
    public static (int Width, int Height)? VideoSizeFromTracks(Media media)
    {
        var videoTrack = media.Tracks.FirstOrDefault(t => t.TrackType == TrackType.Video);
        if (videoTrack.TrackType != TrackType.Video) return null;
        var video = videoTrack.Data.Video;
        return video.Width > 0 && video.Height > 0 ? ((int)video.Width, (int)video.Height) : null;
    }
}

/// <summary>
/// Uscita video in memoria per un player che deve leggere un flusso senza mostrarlo. Un player
/// lasciato senza una finestra e senza questa uscita ne apre una sua sul desktop
/// («VLC (Direct3D11 output)»). La usa la rilevazione delle risoluzioni, che gira al primo
/// avvio. I fotogrammi finiscono in un riquadro piccolissimo e vengono buttati.
/// Va creata prima del Play e rilasciata dopo che il player è fermo.
/// </summary>
public sealed class VlcDiscardOutput : IDisposable
{
    private const uint Width = 64;
    private const uint Height = 36;
    private IntPtr _buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal((int)(Width * Height * 4));

    public VlcDiscardOutput(MediaPlayer player)
    {
        player.SetVideoFormat("BGRA", Width, Height, Width * 4);
        player.SetVideoCallbacks(Lock, null, null);
    }

    private IntPtr Lock(IntPtr opaque, IntPtr planes)
    {
        System.Runtime.InteropServices.Marshal.WriteIntPtr(planes, _buffer);
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_buffer == IntPtr.Zero) return;
        System.Runtime.InteropServices.Marshal.FreeHGlobal(_buffer);
        _buffer = IntPtr.Zero;
    }
}
