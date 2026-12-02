using System.Text;
using System.Text.RegularExpressions;

namespace CamelotView.Services;

/// <summary>
/// Reading of the motion events from the stream of an RTSP session on the ONVIF metadata
/// track: on the same socket RTP packets ("$" prefix, interleaved transport) and RTSP
/// responses alternate; inside the RTP packets travel XML documents <c>tt:MetadataStream</c>, which
/// can be split across several packets. Format in docs/PROTOCOL.md §4.
///
/// Only interpretation of the bytes, no network: the session is held by <see cref="MetadataMotionSource"/>.
/// </summary>
public static class MotionMetadataParser
{
    /// <summary>Beyond this size an accumulation without a complete message is discarded.</summary>
    public const int MaxBuffer = 64 * 1024;

    /// <summary>
    /// Consumes the complete messages (interleaved packets or RTSP responses) from the buffer and adds to
    /// <paramref name="states"/> the motion states found, in order of arrival. What
    /// is incomplete stays in the buffer for the next call.
    /// </summary>
    /// <param name="buffer">The bytes read from the socket and not yet interpreted.</param>
    /// <param name="xml">The XML text accumulated from one packet to the next.</param>
    /// <param name="states">True = motion, false = end of motion declared by the device.</param>
    public static void Drain(List<byte> buffer, StringBuilder xml, List<bool> states)
    {
        while (buffer.Count > 0)
        {
            if (buffer[0] == (byte)'$')
            {
                // Interleaved packet: '$' + channel(1) + length(2 big-endian) + content
                if (buffer.Count < 4) return;
                int interleavedChannel = buffer[1];
                int len = (buffer[2] << 8) | buffer[3];
                if (buffer.Count < 4 + len) return;

                var payload = buffer.GetRange(4, len).ToArray();
                buffer.RemoveRange(0, 4 + len);

                // Channel 0 = RTP data of the metadata track
                if (interleavedChannel == 0)
                    AppendRtpPacket(payload, xml, states);
            }
            else
            {
                // RTSP response (e.g. to the request that keeps the session alive): headers + body
                int headerEnd = IndexOfCrlfCrlf(buffer);
                if (headerEnd < 0)
                {
                    // Incomplete header; protection against stray bytes without "$"
                    if (buffer.Count > MaxBuffer) buffer.Clear();
                    return;
                }
                var header = Encoding.ASCII.GetString(buffer.GetRange(0, headerEnd).ToArray());
                int contentLength = ParseContentLength(header);
                long total = (long)headerEnd + 4 + contentLength;
                if (buffer.Count < total) return; // body not yet complete
                buffer.RemoveRange(0, (int)total);
            }
        }
    }

    /// <summary>
    /// Appends the XML content of an RTP packet to what has been accumulated and extracts the events of
    /// the <c>tt:MetadataStream</c> documents that have become complete.
    /// </summary>
    public static void AppendRtpPacket(byte[] packet, StringBuilder xml, List<bool> states)
    {
        if (packet.Length < 12) return;

        // Length of the RTP header: 12 base + 4*CSRC + (extension ? 4 + 4*words : 0)
        int csrc = packet[0] & 0x0F;
        bool hasExt = (packet[0] & 0x10) != 0;
        int headerLen = 12 + 4 * csrc;
        if (hasExt)
        {
            if (packet.Length < headerLen + 4) return;
            int extWords = (packet[headerLen + 2] << 8) | packet[headerLen + 3];
            headerLen += 4 + 4 * extWords;
        }
        if (packet.Length <= headerLen) return;

        xml.Append(Encoding.UTF8.GetString(packet, headerLen, packet.Length - headerLen));

        // All the complete <tt:MetadataStream>...</tt:MetadataStream> blocks
        while (true)
        {
            var s = xml.ToString();
            int start = s.IndexOf("<tt:MetadataStream", StringComparison.Ordinal);
            if (start < 0)
            {
                if (xml.Length > MaxBuffer) xml.Clear();
                break;
            }
            int endTag = s.IndexOf("</tt:MetadataStream>", start, StringComparison.Ordinal);
            if (endTag < 0)
            {
                // Document not yet complete; drop what precedes its start
                if (start > 0) xml.Remove(0, start);
                if (xml.Length > MaxBuffer) xml.Clear();
                break;
            }
            int endPos = endTag + "</tt:MetadataStream>".Length;
            var doc = s.Substring(start, endPos - start);
            xml.Remove(0, endPos);

            if (ReadMotionState(doc) is bool isMotion) states.Add(isMotion);
        }
    }

    /// <summary>
    /// The motion state declared by a metadata document, or null if the document is not
    /// a motion event. Recognizes the two forms provided for by ONVIF:
    /// <list type="bullet">
    /// <item><c>tns1:VideoSource/MotionAlarm</c> with the field <c>State</c>: the one of the devices
    /// tested;</item>
    /// <item><c>tns1:RuleEngine/CellMotionDetector/Motion</c> with the field <c>IsMotion</c>: read
    /// as the standard describes it, never seen on a device.</item>
    /// </list>
    /// The field's attributes can be in either order.
    /// </summary>
    public static bool? ReadMotionState(string document)
    {
        string? value =
            document.Contains("MotionAlarm", StringComparison.Ordinal) ? ReadItem(document, "State")
            : document.Contains("CellMotionDetector", StringComparison.Ordinal) ? ReadItem(document, "IsMotion")
            : null;

        return value?.Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The value of the field with that name (<c>SimpleItem Name="…" Value="…"</c>), or null.</summary>
    private static string? ReadItem(string document, string name)
    {
        var item = Regex.Match(document, $@"Name=""{name}""\s+Value=""([^""]+)""");
        if (!item.Success)
            item = Regex.Match(document, $@"Value=""(true|false)""\s+Name=""{name}""");
        return item.Success ? item.Groups[1].Value : null;
    }

    /// <summary>
    /// The body length declared by an RTSP header. An absurd or non-numeric
    /// value (stream out of sync) counts as 0 instead of breaking the reading.
    /// </summary>
    public static int ParseContentLength(string header)
    {
        var cl = Regex.Match(header, @"Content-Length:\s*(\d+)", RegexOptions.IgnoreCase);
        if (cl.Success && int.TryParse(cl.Groups[1].Value, out var len) && len >= 0 && len <= MaxBuffer)
            return len;
        return 0;
    }

    /// <summary>Position of the empty line that closes the headers, or -1.</summary>
    public static int IndexOfCrlfCrlf(List<byte> b)
    {
        for (int i = 0; i + 3 < b.Count; i++)
            if (b[i] == 13 && b[i + 1] == 10 && b[i + 2] == 13 && b[i + 3] == 10)
                return i;
        return -1;
    }
}
