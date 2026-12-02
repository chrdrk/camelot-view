using System.Buffers.Binary;
using System.IO;
using System.Media;
using CamelotView.Localization;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>
/// Avviso sonoro all'inizio di un movimento.
///
/// Il suono predefinito è sintetizzato dall'applicazione (nessun file audio
/// distribuito, quindi nessuna licenza di terzi); in alternativa l'utente
/// indica un proprio file WAV nelle impostazioni.
///
/// Si riproduce sempre da file e mai da memoria: <see cref="SoundPlayer"/> con
/// uno stream usa PlaySound(SND_MEMORY | SND_ASYNC) su un array gestito, che il
/// GC può spostare o liberare mentre il suono è ancora in riproduzione.
///
/// <see cref="SoundPlayer"/> non ha un volume: il volume si applica ai campioni,
/// scrivendo nella cartella dati una copia attenuata del suono.
/// </summary>
public sealed class MotionSoundService
{
    /// <summary>Volume massimo (percento): il suono esce così com'è.</summary>
    public const int MaxVolume = 100;

    private const int MaxIntervalSeconds = 3600;

    /// <summary>Oltre questa dimensione un WAV dell'utente non viene copiato per attenuarlo.</summary>
    private const long MaxScalableBytes = 32 * 1024 * 1024;

    private const int WaveFormatPcm = 1;
    private const int WaveFormatIeeeFloat = 3;
    private const int WaveFormatExtensible = 0xFFFE;

    /// <summary>
    /// Note del suono predefinito: istante di attacco (s) e frequenza (Hz).
    /// Arpeggio di La maggiore che sale (La5 Do#6 Mi6 La6) e, dopo una pausa,
    /// ribatte le due note alte (Mi6 La6).
    /// </summary>
    private static readonly (double Start, double Freq)[] DefaultNotes =
    {
        (0.00, 880.00), (0.15, 1108.73), (0.30, 1318.51), (0.45, 1760.00),
        (0.75, 1318.51), (0.90, 1760.00)
    };

    /// <summary>Durata del suono predefinito: l'ultima nota più la sua coda.</summary>
    private const double DefaultDurationSeconds = 1.9;

    private readonly object _lock = new();
    private bool _enabled;
    private string _soundPath = string.Empty;
    private long _minIntervalMs;
    private long _lastPlayedTick = -1;

    private static string DataFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CamelotView");

    /// <summary>Suono dell'avviso al volume configurato (predefinito, o copia attenuata del file dell'utente).</summary>
    private static string AlertSoundPath => Path.Combine(DataFolder, "motion-alert.wav");

    /// <summary>
    /// File separato per il pulsante «Prova»: provare un volume non ancora
    /// salvato non deve cambiare il suono dell'avviso in uso.
    /// </summary>
    private static string PreviewSoundPath => Path.Combine(DataFolder, "motion-preview.wav");

    /// <summary>Suono pronto da riprodurre e, se serve, cosa non è andato nel prepararlo.</summary>
    /// <param name="Path">File da riprodurre.</param>
    /// <param name="Warning">Avviso per l'utente, o null.</param>
    /// <param name="IsFallback">True se il file dell'utente non è utilizzabile e <paramref name="Path"/> è il predefinito.</param>
    private readonly record struct PreparedSound(string Path, string? Warning, bool IsFallback);

    /// <summary>Applica la configurazione (all'avvio e a ogni salvataggio delle impostazioni).</summary>
    public void Configure(MotionSoundConfig config)
    {
        var volume = Math.Clamp(config.Volume, 0, MaxVolume);
        var sound = PrepareSound(config.File, volume, AlertSoundPath);
        if (sound.Warning != null)
            Log.Warning("MotionSound", $"{sound.Warning}{(sound.IsFallback ? ": uso il suono predefinito" : string.Empty)}");

        lock (_lock)
        {
            _enabled = config.Enabled;
            _soundPath = sound.Path;
            _minIntervalMs = Math.Clamp(config.MinIntervalSeconds, 0, MaxIntervalSeconds) * 1000L;
        }
        Log.Info("MotionSound", $"Avviso sonoro {(config.Enabled ? "attivo" : "spento")}, volume {volume}%, intervallo minimo {config.MinIntervalSeconds} s");
    }

    /// <summary>
    /// Da chiamare a ogni inizio movimento, da qualunque thread. Riproduce il
    /// suono se l'avviso è attivo e dall'ultimo è passato l'intervallo minimo
    /// (più telecamere che scattano insieme producono un solo avviso).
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
        if (error == null) Log.Debug("MotionSound", "Avviso riprodotto");
        else Log.Warning("MotionSound", $"Riproduzione non riuscita: {error}");
    }

    /// <summary>
    /// Riproduce subito il suono indicato al volume indicato (pulsante «Prova»
    /// delle impostazioni). Ritorna null se è andato tutto bene, altrimenti il
    /// messaggio per l'utente. A differenza di <see cref="NotifyMotion"/> non
    /// ripiega sul predefinito: l'utente deve sapere che il file scelto non va.
    /// </summary>
    public static string? PlayPreview(string? customFile, int volume)
    {
        var sound = PrepareSound(customFile, volume, PreviewSoundPath);
        if (sound.IsFallback)
            return sound.Warning;
        return Play(sound.Path) ?? sound.Warning;
    }

    /// <summary>
    /// Prepara il file da riprodurre: quello dell'utente se esiste ed è un WAV
    /// (attenuato in <paramref name="targetPath"/> se il volume non è il massimo),
    /// altrimenti il predefinito sintetizzato al volume richiesto.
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
    /// Da percento a fattore sui campioni. Quadratico perché l'orecchio non è
    /// lineare: con un fattore proporzionale il 50% suonerebbe quasi come il 100%.
    /// </summary>
    private static double VolumeToGain(int volume)
    {
        var v = (double)volume / MaxVolume;
        return v * v;
    }

    /// <summary>Controlla l'intestazione RIFF/WAVE (l'estensione non basta).</summary>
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
            // Play() è asincrono (PlaySound con SND_ASYNC): non blocca il chiamante
            // e il suono prosegue anche dopo il Dispose del SoundPlayer.
            using var player = new SoundPlayer(path);
            player.Play();
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException or UriFormatException)
        {
            // Un avviso sonoro non deve mai far cadere l'applicazione
            return ex.Message;
        }
    }

    /// <summary>
    /// Scrive il file nella cartella dati se manca o se il contenuto è diverso.
    /// Se la scrittura fallisce, l'errore emerge alla riproduzione.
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
            Log.Warning("MotionSound", $"Impossibile scrivere {path}: {ex.Message}");
        }
    }

    /// <summary>
    /// Legge il WAV dell'utente e ne ritorna una copia attenuata, oppure null
    /// con il motivo in <paramref name="reason"/>.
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
    /// Copia di un WAV con i campioni moltiplicati per <paramref name="gain"/>
    /// (0-1). Ritorna null se il formato non è PCM lineare (8/16/24/32 bit) o
    /// float a 32 bit, cioè se i campioni non si possono scalare uno a uno.
    /// </summary>
    internal static byte[]? ScaleWav(byte[] wav, double gain)
    {
        var result = (byte[])wav.Clone();
        var format = 0;
        var bits = 0;
        var scaled = false;

        long pos = 12; // dopo "RIFF" + dimensione + "WAVE"
        while (pos + 8 <= result.Length)
        {
            var header = result.AsSpan((int)pos, 8);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
            var body = (int)pos + 8;
            // Un blocco dichiarato più lungo del file si tronca alla fine del file
            var chunk = result.AsSpan(body, (int)Math.Min(size, result.Length - body));

            if (header[..4].SequenceEqual("fmt "u8) && chunk.Length >= 16)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(chunk);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);
                // WAVE_FORMAT_EXTENSIBLE: il formato vero sono i primi 2 byte del SubFormat
                if (format == WaveFormatExtensible && chunk.Length >= 26)
                    format = BinaryPrimitives.ReadUInt16LittleEndian(chunk[24..]);
            }
            else if (header[..4].SequenceEqual("data"u8))
            {
                if (!ScaleSamples(chunk, format, bits, gain))
                    return null;
                scaled = true;
            }

            pos = body + size + (size & 1); // i blocchi sono allineati a 2 byte
        }

        return scaled ? result : null;
    }

    private static bool ScaleSamples(Span<byte> data, int format, int bits, double gain)
    {
        switch (format, bits)
        {
            case (WaveFormatPcm, 8):
                // Unico formato senza segno: lo zero è a 128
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
    /// Sintetizza il suono predefinito: sei note con decadimento esponenziale
    /// (timbro da campanello, non da cicalino), WAV PCM 16 bit mono.
    /// </summary>
    /// <param name="gain">Fattore sui campioni, da 0 (muto) a 1 (volume pieno).</param>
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
        w.Write(16);            // dimensione del blocco fmt
        w.Write((short)1);      // PCM
        w.Write((short)1);      // mono
        w.Write(rate);
        w.Write(rate * 2);      // byte al secondo
        w.Write((short)2);      // byte per campione
        w.Write((short)16);     // bit per campione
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
                // Attacco di 4 ms (niente click) e decadimento esponenziale
                var envelope = Math.Min(1.0, nt / 0.004) * Math.Exp(-nt * 5.5);
                // 0.36 per nota: con le code delle precedenti sovrapposte il picco resta sotto 1
                value += 0.36 * envelope * Math.Sin(2 * Math.PI * freq * nt);
            }
            // Dissolvenza finale di 30 ms per chiudere a zero
            var tail = Math.Min(1.0, (duration - t) / 0.03);
            w.Write((short)(value * gain * tail * short.MaxValue));
        }

        w.Flush();
        return ms.ToArray();
    }
}
