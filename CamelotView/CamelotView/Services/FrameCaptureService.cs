using System.Runtime.InteropServices;
using CamelotView.Models;
using LibVLCSharp.Shared;

namespace CamelotView.Services;

/// <summary>
/// Servizio per cattura frame in memoria senza scritture su disco.
/// Usa video callbacks di LibVLC per intercettare i frame direttamente.
/// </summary>
public sealed class FrameCaptureService : IDisposable
{
    private readonly LibVLC _libVLC;
    private readonly AppConfig _config;
    private readonly Dictionary<int, FrameCapturePlayer> _capturePlayers = new();
    private readonly object _lock = new();
    private bool _disposed;

    public FrameCaptureService(AppConfig config)
    {
        _config = config;

        // Inizializza LibVLC per la cattura frame (istanza separata)
        Log.Debug("FrameCapture", "Inizializzazione LibVLC per cattura frame...");
        _libVLC = VlcEngine.CreateCaptureInstance();
    }

    /// <summary>
    /// Abilita la cattura frame per un canale
    /// </summary>
    public void EnableCapture(int channel, int width = 160, int height = 120)
    {
        lock (_lock)
        {
            if (_capturePlayers.ContainsKey(channel))
                return;

            // SubStream: per l'analisi a bassa risoluzione il MainStream 1080p
            // sprecherebbe banda/CPU e occuperebbe un secondo slot main
            // sul dispositivo (le telecamere reggono poche connessioni)
            var url = _config.GetRtspUrl(channel, StreamQuality.SubStream);
            var player = new FrameCapturePlayer(_libVLC, url, width, height);
            _capturePlayers[channel] = player;
            player.Start();

            Log.Info("FrameCapture", $"Avviato CH{channel} ({width}x{height})");
        }
    }

    /// <summary>
    /// Disabilita la cattura frame per un canale
    /// </summary>
    public void DisableCapture(int channel)
    {
        lock (_lock)
        {
            if (_capturePlayers.Remove(channel, out var player))
            {
                player.Dispose();
                Log.Info("FrameCapture", $"Fermato CH{channel}");
            }
        }
    }

    /// <summary>
    /// Ottiene l'ultimo frame catturato per un canale (grayscale)
    /// </summary>
    public byte[]? GetLastFrame(int channel)
    {
        lock (_lock)
        {
            if (_capturePlayers.TryGetValue(channel, out var player))
            {
                return player.GetLastGrayscaleFrame();
            }
        }
        return null;
    }

    /// <summary>
    /// Ottiene il timestamp dell'ultimo frame catturato
    /// </summary>
    public DateTime? GetLastFrameTime(int channel)
    {
        lock (_lock)
        {
            if (_capturePlayers.TryGetValue(channel, out var player))
            {
                return player.LastFrameTime;
            }
        }
        return null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        FrameCapturePlayer[] players;
        lock (_lock)
        {
            players = _capturePlayers.Values.ToArray();
            _capturePlayers.Clear();
        }

        // Stop in parallelo e fuori dal lock: ogni Stop invia il TEARDOWN RTSP
        // e libera lo slot di connessione su NVR/telecamera
        Parallel.ForEach(players, p =>
        {
            try
            {
                p.Dispose();
            }
            catch (Exception ex) when (ExpectedFailures.IsVlc(ex))
            {
                // Teardown best-effort: il processo deve comunque poter uscire
            }
        });

        _libVLC?.Dispose();
    }
}

/// <summary>
/// Player dedicato per cattura frame in memoria usando video callbacks
/// </summary>
internal sealed class FrameCapturePlayer : IDisposable
{
    private readonly MediaPlayer _player;
    private readonly Media _media;
    private readonly int _width;
    private readonly int _height;
    private readonly int _pitch;
    private readonly int _frameSize;

    private IntPtr _frameBuffer;
    private byte[]? _lastGrayscaleFrame;
    private readonly object _frameLock = new();
    private bool _disposed;

    public DateTime? LastFrameTime { get; private set; }

    public FrameCapturePlayer(LibVLC libVLC, string rtspUrl, int width, int height)
    {
        _width = width;
        _height = height;
        _pitch = width * 4; // BGRA32
        _frameSize = _pitch * height;

        // Alloca buffer per il frame
        _frameBuffer = Marshal.AllocHGlobal(_frameSize);

        // Crea player con video callbacks
        _player = new MediaPlayer(libVLC);

        // Imposta formato video e callbacks
        _player.SetVideoFormat("BGRA", (uint)width, (uint)height, (uint)_pitch);
        _player.SetVideoCallbacks(Lock, null, Display);

        // Media senza audio, decodificato dal processore
        _media = VlcEngine.CreateCaptureMedia(libVLC, rtspUrl);
    }

    private IntPtr Lock(IntPtr opaque, IntPtr planes)
    {
        Marshal.WriteIntPtr(planes, _frameBuffer);
        return IntPtr.Zero;
    }

    private void Display(IntPtr opaque, IntPtr picture)
    {
        if (_disposed) return;

        try
        {
            // Converti BGRA in grayscale
            var grayscale = new byte[_width * _height];

            unsafe
            {
                var src = (byte*)_frameBuffer;
                for (int i = 0; i < _width * _height; i++)
                {
                    var b = src[i * 4];
                    var g = src[i * 4 + 1];
                    var r = src[i * 4 + 2];
                    // Luminance formula
                    grayscale[i] = (byte)(0.299 * r + 0.587 * g + 0.114 * b);
                }
            }

            lock (_frameLock)
            {
                _lastGrayscaleFrame = grayscale;
                LastFrameTime = DateTime.Now;
            }
        }
        catch (Exception ex)
        {
            // Siamo dentro una chiamata di LibVLC, una per fotogramma: un errore qui non deve
            // risalire nel codice nativo. Il fotogramma si perde, il successivo riprova.
            Log.Debug("FrameCapture", $"Conversione del fotogramma non riuscita: {ex.GetType().Name}: {ex.Message}");
        }
    }

    public void Start()
    {
        _player.Media = _media;
        _player.Play();
    }

    public byte[]? GetLastGrayscaleFrame()
    {
        lock (_frameLock)
        {
            return _lastGrayscaleFrame;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        VlcEngine.StopAndWait(_player);
        _player.Dispose();
        _media.Dispose();

        if (_frameBuffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_frameBuffer);
            _frameBuffer = IntPtr.Zero;
        }
    }
}
