using System.Buffers.Binary;
using System.IO;
using System.Media;
using CamelotView.Localization;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// Sound alert at the start of a motion.
///
/// The default sound is synthesized by the application (no audio file
/// distributed, hence no third-party license); alternatively the user
/// points to a WAV file of their own in the settings.
///
/// It is always played from a file and never from memory: <see cref="SoundPlayer"/> with
/// a stream uses PlaySound(SND_MEMORY | SND_ASYNC) on a managed array, which the
/// GC can move or free while the sound is still playing.
///
/// <see cref="SoundPlayer"/> has no volume: the volume is applied to the samples,
/// writing an attenuated copy of the sound into the data folder.
/// </summary>
public sealed class MotionSoundService
{
    /// <summary>Maximum volume (percent): the sound comes out as it is.</summary>
    public const int MaxVolume = 100;

    private const int MaxIntervalSeconds = 3600;

    /// <summary>Beyond this size a user's WAV is not copied to attenuate it.</summary>
    private const long MaxScalableBytes = 32 * 1024 * 1024;

    private const int WaveFormatPcm = 1;
    private const int WaveFormatIeeeFloat = 3;
    private const int WaveFormatExtensible = 0xFFFE;

    /// <summary>
    /// Notes of the default sound: attack time (s) and frequency (Hz).
    /// A rising A major arpeggio (A5 C#6 E6 A6) and, after a pause,
    /// the two high notes struck again (E6 A6).
    /// </summary>
    private static readonly (double Start, double Freq)[] DefaultNotes =
    {
        (0.00, 880.00), (0.15, 1108.73), (0.30, 1318.51), (0.45, 1760.00),
        (0.75, 1318.51), (0.90, 1760.00)
    };

    /// <summary>Duration of the default sound: the last note plus its tail.</summary>
    private const double DefaultDurationSeconds = 1.9;

    private readonly object _lock = new();
    private bool _enabled;
    private string _soundPath = string.Empty;
    private long _minIntervalMs;
    private long _lastPlayedTick = -1;

    private static string DataFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CamelotView");

    /// <summary>Alert sound at the configured volume (default, or attenuated copy of the user's file).</summary>
    private static string AlertSoundPath => Path.Combine(DataFolder, "motion-alert.wav");

    /// <summary>
    /// Separate file for the "Test" button: trying a volume not yet
    /// saved must not change the alert sound in use.
    /// </summary>
    private static string PreviewSoundPath => Path.Combine(DataFolder, "motion-preview.wav");

    /// <summary>Sound ready to play and, if needed, what went wrong in preparing it.</summary>
    /// <param name="Path">File to play.</param>
    /// <param name="Warning">Warning for the user, or null.</param>
    /// <param name="IsFallback">True if the user's file is not usable and <paramref name="Path"/> is the default.</param>
    private readonly record struct PreparedSound(string Path, string? Warning, bool IsFallback);

    /// <summary>Applies the configuration (at startup and at every save of the settings).</summary>
    public void Configure(MotionSoundConfig config)
    {
        var volume = Math.Clamp(config.Volume, 0, MaxVolume);
        var sound = PrepareSound(config.File, volume, AlertSoundPath);
        if (sound.Warning != null)
            Log.Warning("MotionSound", $"{sound.Warning}{(sound.IsFallback ? ": using the default sound" : string.Empty)}");

        lock (_lock)
        {
            _enabled = config.Enabled;
            _soundPath = sound.Path;
            _minIntervalMs = Math.Clamp(config.MinIntervalSeconds, 0, MaxIntervalSeconds) * 1000L;
        }
        Log.Info("MotionSound", $"Sound alert {(config.Enabled ? "on" : "off")}, volume {volume}%, minimum interval {config.MinIntervalSeconds} s");
    }

    /// <summary>
    /// To be called at every motion start, from any thread. Plays the
    /// sound if the alert is on and the minimum interval has passed since the last one
    /// (several cameras that trigger together produce a single alert).
    /// </summary>
    public void NotifyMotion()
    {
        string path;
        lock (_lock)
        {
            if (!_enabled) return;
            var now = Environment.TickCount64;
            if (_lastPlayedTick >= 0 && now - _lastPlayedTick < _minIntervalMs) return;
            _lastPlayedTick = now;
            path = _soundPath;
        }

        var error = Play(path);
        if (error == null) Log.Debug("MotionSound", "Alert played");
        else Log.Warning("MotionSound", $"Playback failed: {error}");
    }

    /// <summary>
    /// Plays the given sound right away at the given volume ("Test" button
    /// of the settings). Returns null if everything went well, otherwise the
    /// message for the user. Unlike <see cref="NotifyMotion"/> it does not
    /// fall back on the default: the user must know that the chosen file does not work.
    /// </summary>
    public static string? PlayPreview(string? customFile, int volume)
    {
        var sound = PrepareSound(customFile, volume, PreviewSoundPath);
        if (sound.IsFallback)
            return sound.Warning;
        return Play(sound.Path) ?? sound.Warning;
    }

    /// <summary>
    /// Prepares the file to play: the user's one if it exists and is a WAV
    /// (attenuated in <paramref name="targetPath"/> if the volume is not the maximum),
    /// otherwise the default synthesized at the requested volume.
    /// </summary>
    private static PreparedSound PrepareSound(string? customFile, int volume, string targetPath)
    {
        volume = Math.Clamp(volume, 0, MaxVolume);
        var gain = VolumeToGain(volume);
        var file = customFile?.Trim() ?? string.Empty;
        string? warning = null;

        if (file.Length > 0)
        {
            if (!File.Exists(file))
                warning = TextLookup.Format(SettingsText.SoundFileNotFound, file);
            else if (!IsWavFile(file))
                warning = TextLookup.Format(SettingsText.SoundNotWav, file);
            else if (volume == MaxVolume)
                return new PreparedSound(file, null, false);
            else
            {
                var scaled = TryScaleFile(file, gain, out var reason);
                if (scaled == null)
                    return new PreparedSound(file, TextLookup.Format(SettingsText.SoundVolumeNotAdjustable, reason), false);
                WriteIfDifferent(targetPath, scaled);
                return new PreparedSound(targetPath, null, false);
            }
        }

        WriteIfDifferent(targetPath, BuildDefaultWav(gain));
        return new PreparedSound(targetPath, warning, warning != null);
    }

    /// <summary>
    /// From percent to a factor on the samples. Quadratic because the ear is not
    /// linear: with a proportional factor 50% would sound almost like 100%.
    /// </summary>
    private static double VolumeToGain(int volume)
    {
        var v = (double)volume / MaxVolume;
        return v * v;
    }

    /// <summary>Checks the RIFF/WAVE header (the extension is not enough).</summary>
    private static bool IsWavFile(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            Span<byte> header = stackalloc byte[12];
            return fs.Read(header) == header.Length
                   && header[..4].SequenceEqual("RIFF"u8)
                   && header[8..].SequenceEqual("WAVE"u8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string? Play(string path)
    {
        try
        {
            // Play() is asynchronous (PlaySound with SND_ASYNC): it does not block the caller
            // and the sound goes on even after the SoundPlayer's Dispose.
            using var player = new SoundPlayer(path);
            player.Play();
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException or UriFormatException)
        {
            // A sound alert must never bring the application down
            return ex.Message;
        }
    }

    /// <summary>
    /// Writes the file into the data folder if it is missing or if the content is different.
    /// If the write fails, the error surfaces at playback.
    /// </summary>
    private static void WriteIfDifferent(string path, byte[] content)
    {
        try
        {
            if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(content))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, content);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning("MotionSound", $"Cannot write {path}: {ex.Message}");
        }
    }

    /// <summary>
    /// Reads the user's WAV and returns an attenuated copy of it, or null
    /// with the reason in <paramref name="reason"/>.
    /// </summary>
    private static byte[]? TryScaleFile(string file, double gain, out string reason)
    {
        reason = string.Empty;
        try
        {
            if (new FileInfo(file).Length > MaxScalableBytes)
            {
                reason = SettingsText.SoundFileTooLarge;
                return null;
            }
            var scaled = ScaleWav(File.ReadAllBytes(file), gain);
            if (scaled == null)
                reason = SettingsText.SoundNotPcm;
            return scaled;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            reason = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// Copy of a WAV with the samples multiplied by <paramref name="gain"/>
    /// (0-1). Returns null if the format is not linear PCM (8/16/24/32 bit) or
    /// 32-bit float, that is if the samples cannot be scaled one by one.
    /// </summary>
    internal static byte[]? ScaleWav(byte[] wav, double gain)
    {
        var result = (byte[])wav.Clone();
        var format = 0;
        var bits = 0;
        var scaled = false;

        long pos = 12; // after "RIFF" + size + "WAVE"
        while (pos + 8 <= result.Length)
        {
            var header = result.AsSpan((int)pos, 8);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
            var body = (int)pos + 8;
            // A chunk declared longer than the file is truncated at the end of the file
            var chunk = result.AsSpan(body, (int)Math.Min(size, result.Length - body));

            if (header[..4].SequenceEqual("fmt "u8) && chunk.Length >= 16)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(chunk);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);
                // WAVE_FORMAT_EXTENSIBLE: the real format is the first 2 bytes of the SubFormat
                if (format == WaveFormatExtensible && chunk.Length >= 26)
                    format = BinaryPrimitives.ReadUInt16LittleEndian(chunk[24..]);
            }
            else if (header[..4].SequenceEqual("data"u8))
            {
                if (!ScaleSamples(chunk, format, bits, gain))
                    return null;
                scaled = true;
            }

            pos = body + size + (size & 1); // chunks are aligned to 2 bytes
        }

        return scaled ? result : null;
    }

    private static bool ScaleSamples(Span<byte> data, int format, int bits, double gain)
    {
        switch (format, bits)
        {
            case (WaveFormatPcm, 8):
                // The only unsigned format: zero is at 128
                for (var i = 0; i < data.Length; i++)
                    data[i] = (byte)Math.Round(128 + (data[i] - 128) * gain);
                return true;

            case (WaveFormatPcm, 16):
                for (var i = 0; i + 2 <= data.Length; i += 2)
                {
                    var sample = data.Slice(i, 2);
                    BinaryPrimitives.WriteInt16LittleEndian(sample,
                        (short)Math.Round(BinaryPrimitives.ReadInt16LittleEndian(sample) * gain));
                }
                return true;

            case (WaveFormatPcm, 24):
                for (var i = 0; i + 3 <= data.Length; i += 3)
                {
                    var value = data[i] | (data[i + 1] << 8) | ((sbyte)data[i + 2] << 16);
                    value = (int)Math.Round(value * gain);
                    data[i] = (byte)value;
                    data[i + 1] = (byte)(value >> 8);
                    data[i + 2] = (byte)(value >> 16);
                }
                return true;

            case (WaveFormatPcm, 32):
                for (var i = 0; i + 4 <= data.Length; i += 4)
                {
                    var sample = data.Slice(i, 4);
                    BinaryPrimitives.WriteInt32LittleEndian(sample,
                        (int)Math.Round(BinaryPrimitives.ReadInt32LittleEndian(sample) * gain));
                }
                return true;

            case (WaveFormatIeeeFloat, 32):
                for (var i = 0; i + 4 <= data.Length; i += 4)
                {
                    var sample = data.Slice(i, 4);
                    BinaryPrimitives.WriteSingleLittleEndian(sample,
                        (float)(BinaryPrimitives.ReadSingleLittleEndian(sample) * gain));
                }
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// Synthesizes the default sound: six notes with exponential decay
    /// (doorbell timbre, not buzzer), 16-bit mono PCM WAV.
    /// </summary>
    /// <param name="gain">Factor on the samples, from 0 (mute) to 1 (full volume).</param>
    internal static byte[] BuildDefaultWav(double gain = 1.0)
    {
        const int rate = 44100;
        const double duration = DefaultDurationSeconds;
        var samples = (int)(rate * duration);
        var dataBytes = samples * 2;

        using var ms = new MemoryStream(44 + dataBytes);
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8);
        w.Write(36 + dataBytes);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);            // size of the fmt chunk
        w.Write((short)1);      // PCM
        w.Write((short)1);      // mono
        w.Write(rate);
        w.Write(rate * 2);      // bytes per second
        w.Write((short)2);      // bytes per sample
        w.Write((short)16);     // bits per sample
        w.Write("data"u8);
        w.Write(dataBytes);

        for (var i = 0; i < samples; i++)
        {
            var t = (double)i / rate;
            var value = 0.0;
            foreach (var (start, freq) in DefaultNotes)
            {
                var nt = t - start;
                if (nt < 0) continue;
                // 4 ms attack (no click) and exponential decay
                var envelope = Math.Min(1.0, nt / 0.004) * Math.Exp(-nt * 5.5);
                // 0.36 per note: with the tails of the previous ones overlapping the peak stays below 1
                value += 0.36 * envelope * Math.Sin(2 * Math.PI * freq * nt);
            }
            // Final 30 ms fade-out to close at zero
            var tail = Math.Min(1.0, (duration - t) / 0.03);
            w.Write((short)(value * gain * tail * short.MaxValue));
        }

        w.Flush();
        return ms.ToArray();
    }
}
