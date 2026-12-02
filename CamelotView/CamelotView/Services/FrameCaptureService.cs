using System.Runtime.InteropServices;
using CamelotView.Models;
using LibVLCSharp.Shared;

namespace CamelotView.Services;

/// <summary>
/// Service that captures frames in memory without writing to disk.
/// Uses LibVLC video callbacks to intercept the frames directly.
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

        // Initialize LibVLC for frame capture (separate instance)
        Log.Debug("FrameCapture", "Initializing LibVLC for frame capture...");
        _libVLC = VlcEngine.CreateCaptureInstance();
    }

    /// <summary>
    /// Enables frame capture for a channel
    /// </summary>
    public void EnableCapture(int channel, int width = 160, int height = 120)
    {
        lock (_lock)
        {
            if (_capturePlayers.ContainsKey(channel))
                return;

            // SubStream: for low-resolution analysis the 1080p MainStream
            // would waste bandwidth/CPU and would take a second main slot
            // on the device (the cameras handle few connections)
            var url = _config.GetRtspUrl(channel, StreamQuality.SubStream);
            var player = new FrameCapturePlayer(_libVLC, url, width, height);
            _capturePlayers[channel] = player;
            player.Start();

            Log.Info("FrameCapture", $"Started CH{channel} ({width}x{height})");
        }
    }

    /// <summary>
    /// Disables frame capture for a channel
    /// </summary>
    public void DisableCapture(int channel)
    {
        lock (_lock)
        {
            if (_capturePlayers.Remove(channel, out var player))
            {
                player.Dispose();
                Log.Info("FrameCapture", $"Stopped CH{channel}");
            }
        }
    }

    /// <summary>
    /// Gets the last frame captured for a channel (grayscale)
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
    /// Gets the timestamp of the last captured frame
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

        // Stop in parallel and outside the lock: each Stop sends the RTSP TEARDOWN
        // and frees the connection slot on the NVR/camera
        Parallel.ForEach(players, p =>
        {
            try
            {
                p.Dispose();
            }
            catch (Exception ex) when (ExpectedFailures.IsVlc(ex))
            {
                // Best-effort teardown: the process must be able to exit anyway
            }
        });

        _libVLC?.Dispose();
    }
}

/// <summary>
/// Dedicated player for in-memory frame capture using video callbacks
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

        // Allocate the buffer for the frame
        _frameBuffer = Marshal.AllocHGlobal(_frameSize);

        // Create the player with video callbacks
        _player = new MediaPlayer(libVLC);

        // Set video format and callbacks
        _player.SetVideoFormat("BGRA", (uint)width, (uint)height, (uint)_pitch);
        _player.SetVideoCallbacks(Lock, null, Display);

        // Media without audio, decoded by the CPU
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
            // Convert BGRA to grayscale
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
            // We are inside a LibVLC call, one per frame: an error here must not
            // propagate into the native code. The frame is lost, the next one tries again.
            Log.Debug("FrameCapture", $"Frame conversion failed: {ex.GetType().Name}: {ex.Message}");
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
