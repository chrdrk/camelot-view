using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using CamelotView.Localization;

namespace CamelotView.Services;

/// <summary>
/// Reading of an RTSP session over TCP: on the same connection text responses and
/// encapsulated RTP packets ("$", channel, 16-bit length, packet) arrive mixed. Whoever opens the
/// session writes the requests on its own and reads responses and packets from here.
///
/// Used by fast playback and by the check of the incoming streams. It works on any
/// stream, so it is tested without network.
/// </summary>
public sealed class RtspInterleavedReader
{
    /// <summary>Beyond this amount of bytes that are neither a packet nor a response, the stream is not RTSP.</summary>
    private const int MaxUnrecognized = 8192;

    private readonly byte[] _buf = new byte[256 * 1024];
    private int _start;
    private int _end;

    /// <summary>The stream being read from (to adjust its timeouts).</summary>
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
    /// Reads a complete RTSP response (headers and body), skipping the packets that
    /// precede it. If the connection closes before, it throws <see cref="IOException"/>.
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
    /// Reads the next encapsulated packet; the RTSP responses that arrive in between (for
    /// example to the request that keeps the session alive) are discarded. Null = connection closed.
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
                    _start = headerEnd + 4;        // response without body in the middle of the packets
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

/// <summary>Small operations on the RTSP text, common to whoever opens a session by hand.</summary>
public static class RtspText
{
    /// <summary>The first line of a response ("RTSP/1.0 404 Not Found"), for the error messages.</summary>
    public static string FirstLine(string response)
    {
        int nl = response.IndexOf('\r', StringComparison.Ordinal);
        return nl < 0 ? response : response[..nl];
    }

    /// <summary>
    /// Removes the credentials from the address (rtsp://user:password@host/…): in the request
    /// they travel in the Authorization header, not in the address. An "@" in the path stays.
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
