using LibVLCSharp.Shared;

namespace CamelotView.Services;

/// <summary>
/// The only place in the program that knows the details of LibVLC bound to change with
/// version 4: how instances and media are created, the names of the options, how a player
/// is stopped and waited for until it has finished, in which unit the time is, how counters
/// and tracks are read. The rest of the code asks for "a live media without audio" or "stop
/// and wait" and does not name the options.
///
/// It changes no behaviour compared to before: it gathers code that was scattered across
/// five services. What will have to be rewritten here on the day of the migration is listed
/// in <c>docs/LIBVLC4-MIGRATION.md</c>.
/// </summary>
public static class VlcEngine
{
    private static readonly object InitLock = new();
    private static bool _initialized;

    /// <summary>Loads the native libraries. It can be called more than once.</summary>
    public static void Initialize()
    {
        lock (InitLock)
        {
            if (_initialized) return;
            Core.Initialize();
            _initialized = true;
        }
    }

    // ------------------------------------------------------------------ instances
    //
    // Several instances with different global options, not a single one: with LibVLC 3
    // "--vout=dummy", "--aout=dummy" and "--no-audio" apply to the whole instance.

    /// <summary>
    /// Instance for the live streams. <paramref name="extraOptions"/> are the test options
    /// of the CAMELOTVIEW_VLC_ARGS variable.
    /// </summary>
    public static LibVLC CreateLiveInstance(IEnumerable<string>? extraOptions = null)
    {
        Initialize();
        var options = new List<string>
        {
            "--rtsp-tcp",                       // RTSP over TCP instead of UDP
            "--network-caching=1000",           // network wait of 1 s, for stability
            "--rtsp-frame-buffer-size=1000000", // frames up to 1 MB (default 250 kB)
            "--quiet",
            // By default the decoder opens one thread per core FOR EACH stream, each one with
            // its own copies of the frames: they are not needed when the graphics card decodes, and
            // when the processor decodes two per stream are enough (a Full HD stream costs 5% of a fast core). Measured with 6
            // main streams: 1.88 GB -> 1.64 GB of RAM, still 25 frames/s with none lost
            "--avcodec-threads=2"
        };
        if (extraOptions != null) options.AddRange(extraOptions);
        return new LibVLC(options.ToArray());
    }

    /// <summary>Instance to play the recordings (one channel or several channels together).</summary>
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
    /// Instance to export a clip: no video or audio output (safety net: the
    /// export chain does not create any anyway).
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

    /// <summary>Instance for the capture of frames in memory (motion detection on the pixels).</summary>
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
    /// Media of a live stream. The audio is decided at opening; even when off, LibVLC lists
    /// the audio track of the stream (that is how one knows whether a camera has it).
    /// </summary>
    public static Media CreateLiveMedia(LibVLC libVlc, string url, bool audio, bool hardwareDecoding)
    {
        var media = new Media(libVlc, new Uri(url));
        media.AddOption(":rtsp-tcp");
        if (!audio) media.AddOption(":no-audio");
        if (!hardwareDecoding) media.AddOption(":avcodec-hw=none");
        return media;
    }

    /// <summary>Media to read a stream briefly without showing it (resolution measurement).</summary>
    public static Media CreateProbeMedia(LibVLC libVlc, string url)
    {
        var media = new Media(libVlc, new Uri(url));
        media.AddOption(":rtsp-tcp");
        media.AddOption(":no-audio");
        media.AddOption(":avcodec-hw=none"); // the output is in memory: no graphics card surfaces
        return media;
    }

    /// <summary>Media for the capture of frames in memory: without audio, decoding on the processor.</summary>
    public static Media CreateCaptureMedia(LibVLC libVlc, string url)
    {
        var media = new Media(libVlc, new Uri(url));
        media.AddOption(":rtsp-tcp");
        media.AddOption(":no-audio");
        media.AddOption(":avcodec-hw=none");
        return media;
    }

    /// <summary>Media of a recording played in real time from the recorder.</summary>
    public static Media CreateRecordingMedia(LibVLC libVlc, string url)
    {
        var media = new Media(libVlc, new Uri(url));
        media.AddOption(":rtsp-tcp");
        return media;
    }

    /// <summary>
    /// Media of a recording downloaded by the app and passed to LibVLC as MPEG-TS with the true
    /// times of the frames. The read-ahead must be kept short: by default LibVLC would take
    /// 16 MB, that is minutes of sub stream downloaded from the recorder for no reason.
    /// </summary>
    public static Media CreateFastRecordingMedia(LibVLC libVlc, MediaInput input) =>
        new(libVlc, input,
            ":demux=ts",
            ":network-caching=300",
            ":file-caching=300",
            ":prefetch-buffer-size=256",
            ":prefetch-read-size=32768");

    /// <summary>
    /// Media to export a clip without re-encoding: "#std" only remuxes, and without "display"
    /// in the chain no video window is created. The source is the RTSP address
    /// or, for the fast path, the source fed by the app.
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

    // ------------------------------------------------------------------ stop

    /// <summary>
    /// Stops the player and returns with the session closed (TEARDOWN sent).
    ///
    /// The native Stop must never run on the UI thread: if the stream is creating its video
    /// output, Stop waits for the video output and the video output waits for the window,
    /// that is for the caller, and the app hangs forever. From that thread a pool thread
    /// therefore runs it and the wait happens here: the order of the commands stays the same
    /// and this wait lets cross-window messages through (tested: five view changes during
    /// the start of the streams without a hang, where calling Stop directly on the UI thread
    /// hung the program at the second view change). From a background thread it stops directly.
    /// </summary>
    public static void StopAndWait(MediaPlayer player)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            Task.Run(player.Stop).GetAwaiter().GetResult();
        else
            player.Stop();
    }

    // ------------------------------------------------------------------ time

    /// <summary>Position of the player in milliseconds, or -1 if not available.</summary>
    public static long GetTimeMs(MediaPlayer player) => player.Time;

    /// <summary>Seeks to the given position, in milliseconds.</summary>
    public static void SeekMs(MediaPlayer player, long milliseconds) => player.Time = milliseconds;

    // ------------------------------------------------------------------ counters and tracks

    /// <summary>
    /// Counters of the stream: frames shown and lost, errors, bytes arrived. The bytes are
    /// those of the demux: with RTSP the "ReadBytes" counter stays at zero.
    /// </summary>
    public static StreamCounters ReadCounters(Media media)
    {
        var stats = media.Statistics;
        return new StreamCounters(stats.DisplayedPictures, stats.LostPictures, stats.DemuxCorrupted, stats.DemuxDiscontinuity, stats.DemuxReadBytes);
    }

    /// <summary>
    /// True if the stream being played contains an audio track. What counts is what is really
    /// in the stream, even when the audio is turned off with ":no-audio".
    /// </summary>
    public static bool HasAudioTrack(MediaPlayer player) => player.AudioTrackDescription.Any(d => d.Id >= 0);

    /// <summary>Video size read from the media's tracks (populated after the start), or null.</summary>
    public static (int Width, int Height)? VideoSizeFromTracks(Media media)
    {
        var videoTrack = media.Tracks.FirstOrDefault(t => t.TrackType == TrackType.Video);
        if (videoTrack.TrackType != TrackType.Video) return null;
        var video = videoTrack.Data.Video;
        return video.Width > 0 && video.Height > 0 ? ((int)video.Width, (int)video.Height) : null;
    }
}

/// <summary>
/// In-memory video output for a player that must read a stream without showing it. A player
/// left without a window and without this output opens one of its own on the desktop
/// ("VLC (Direct3D11 output)"). It is used by the resolution detection, which runs at the first
/// start. The frames end up in a very small picture and are thrown away.
/// It must be created before Play and released after the player has stopped.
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
