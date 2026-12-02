using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using CamelotView.Localization;

namespace CamelotView.Services;

/// <summary>
/// Lettura di una sessione RTSP su TCP: sullo stesso collegamento arrivano mescolati risposte
/// testuali e pacchetti RTP incapsulati («$», canale, lunghezza a 16 bit, pacchetto). Chi apre la
/// sessione scrive le richieste per conto suo e legge da qui risposte e pacchetti.
///
/// Usato dalla riproduzione veloce e dal controllo dei flussi in arrivo. Lavora su un flusso
/// qualunque, così si prova senza rete.
/// </summary>
public sealed class RtspInterleavedReader
{
    /// <summary>Oltre questa quantità di byte che non sono né un pacchetto né una risposta, il flusso non è RTSP.</summary>
    private const int MaxUnrecognized = 8192;

    private readonly byte[] _buf = new byte[256 * 1024];
    private int _start;
    private int _end;

    /// <summary>Il flusso da cui si legge (per regolarne i tempi di attesa).</summary>
    public Stream Stream { get; }

    public RtspInterleavedReader(Stream stream) => Stream = stream;

    private bool Fill()
    {
        if (_start > 0 && _start == _end) _start = _end = 0;
        if (_end == _buf.Length)
        {
            if (_start == 0) throw new IOException(RecorderText.RtspStreamNotRecognized);
            Buffer.BlockCopy(_buf, _start, _buf, 0, _end - _start);
            _end -= _start;
            _start = 0;
        }
        int n = Stream.Read(_buf, _end, _buf.Length - _end);
        if (n <= 0) return false;
        _end += n;
        return true;
    }

    /// <summary>
    /// Legge una risposta RTSP completa (intestazioni e corpo), saltando i pacchetti che la
    /// precedono. Se il collegamento si chiude prima, lancia <see cref="IOException"/>.
    /// </summary>
    public string ReadResponse()
    {
        while (true)
        {
            if (_end - _start >= 4 && _buf[_start] == (byte)'$')
            {
                if (ReadPacket(out _) == null) throw new IOException(RecorderText.RtspConnectionClosed);
                continue;
            }
            int headerEnd = IndexOfHeaderEnd();
            if (headerEnd >= 0)
            {
                var header = Encoding.ASCII.GetString(_buf, _start, headerEnd - _start);
                var cl = Regex.Match(header, @"Content-Length:\s*(\d+)", RegexOptions.IgnoreCase);
                int bodyLength = cl.Success && int.TryParse(cl.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v < 65536 ? v : 0;
                int total = headerEnd - _start + 4 + bodyLength;
                while (_end - _start < total)
                    if (!Fill()) throw new IOException(RecorderText.RtspConnectionClosed);
                var text = Encoding.ASCII.GetString(_buf, _start, total);
                _start += total;
                return text;
            }
            if (!Fill()) throw new IOException(RecorderText.RtspConnectionClosed);
        }
    }

    /// <summary>
    /// Legge il prossimo pacchetto incapsulato; le risposte RTSP che arrivano in mezzo (per
    /// esempio a quella che tiene viva la sessione) vengono scartate. Null = collegamento chiuso.
    /// </summary>
    public byte[]? ReadPacket(out int channel)
    {
        channel = -1;
        while (true)
        {
            if (_end - _start >= 4)
            {
                if (_buf[_start] == (byte)'$')
                {
                    int length = BinaryPrimitives.ReadUInt16BigEndian(_buf.AsSpan(_start + 2, 2));
                    while (_end - _start < 4 + length)
                        if (!Fill()) return null;
                    channel = _buf[_start + 1];
                    var packet = _buf.AsSpan(_start + 4, length).ToArray();
                    _start += 4 + length;
                    return packet;
                }

                int headerEnd = IndexOfHeaderEnd();
                if (headerEnd >= 0)
                {
                    _start = headerEnd + 4;        // risposta senza corpo in mezzo ai pacchetti
                    continue;
                }
                if (_end - _start > MaxUnrecognized)
                    throw new IOException(RecorderText.RtspStreamNotRecognized);
            }
            if (!Fill()) return null;
        }
    }

    private int IndexOfHeaderEnd()
    {
        ReadOnlySpan<byte> crlfcrlf = [13, 10, 13, 10];
        int i = _buf.AsSpan(_start, _end - _start).IndexOf(crlfcrlf);
        return i < 0 ? -1 : _start + i;
    }
}

/// <summary>Piccole operazioni sul testo di RTSP comuni a chi apre una sessione a mano.</summary>
public static class RtspText
{
    /// <summary>La prima riga di una risposta («RTSP/1.0 404 Not Found»), per i messaggi d'errore.</summary>
    public static string FirstLine(string response)
    {
        int nl = response.IndexOf('\r', StringComparison.Ordinal);
        return nl < 0 ? response : response[..nl];
    }

    /// <summary>
    /// Toglie le credenziali dall'indirizzo (rtsp://utente:password@host/…): nella richiesta
    /// viaggiano nell'intestazione Authorization, non nell'indirizzo. Una «@» nel percorso resta.
    /// </summary>
    public static string StripCredentials(string url)
    {
        int schemeEnd = url.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0) return url;
        int at = url.IndexOf('@', schemeEnd);
        int slash = url.IndexOf('/', schemeEnd + 3);
        if (at < 0 || (slash >= 0 && at > slash)) return url;
        return string.Concat(url.AsSpan(0, schemeEnd + 3), url.AsSpan(at + 1));
    }
}
