using System.Buffers.Binary;

namespace CamelotView.Services;

/// <summary>A video frame extracted from the AntsComb container.</summary>
/// <param name="IsKeyFrame">Key frame (also carries SPS and PPS).</param>
/// <param name="Number">Sequence number of the frame on the recorder.</param>
/// <param name="Time">Recording instant, in the recorder's local time.</param>
/// <param name="Timestamp90k">90 kHz clock of the stream (like the RTP timestamp).</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
/// <param name="Data">H.264 in Annex B format (NAL units preceded by a start code).</param>
public readonly record struct AntsCombFrame(
    bool IsKeyFrame, uint Number, DateTime Time, uint Timestamp90k, int Width, int Height, byte[] Data);

/// <summary>
/// Demuxer of the "AntsComb" container (RTP payload 110), in which antsvision
/// recorders send recordings on the <c>recording_comb</c> path: unlike the
/// <c>recording</c> path, here the stream arrives with no speed limit, and that is
/// what makes x2/x4/x8 playback possible.
///
/// Format worked out by observing the stream of an IPNVR116D (firmware 1.2.2) and
/// verified by decoding the extracted H.264:
///
/// RTP packet: standard header with the extension bit; the extension has profile
/// <c>0xC4DB</c> and 4 data words (the first byte is 0x40 on the first packet of
/// a frame, 0x80 on the last). After the extension, the payloads placed one after
/// another form a sequence of records, all with a 36-byte little-endian header:
///
/// <code>
///  +0  magic        00 00 01 AB  (a record with magic 0 is a 36-byte filler)
///  +4  type         main stream: 1 = key frame, 9 = predicted;
///                   sub stream (stream=1): 18 = key, 19 = predicted
///  +8  number       sequence number of the frame
/// +12  seconds      recorder's local time, as seconds since 1970
/// +16  microseconds within the second
/// +20  length       bytes of H.264 that follow the header
/// +24  width (16 bit), +26 height (16 bit)
/// +28  (not interpreted, observed 8)
/// +32  90 kHz timestamp
/// </code>
///
/// The class does no I/O: it receives the RTP packets and returns the frames.
/// </summary>
public sealed class AntsCombDemuxer
{
    public const int PayloadType = 110;

    private const int RecordHeaderSize = 36;
    private const uint FrameMagic = 0xAB010000;       // 00 00 01 AB read little-endian
    private const uint KeyFrameType = 1;
    private const uint DeltaFrameType = 9;
    private const uint SubKeyFrameType = 18;
    private const uint SubDeltaFrameType = 19;
    private const int MaxFrameSize = 16 * 1024 * 1024;   // beyond this the stream is out of sync

    private byte[] _buffer = new byte[512 * 1024];
    private int _start;
    private int _end;

    /// <summary>Bytes discarded to realign after unrecognized data (0 in a healthy stream).</summary>
    public long SkippedBytes { get; private set; }

    /// <summary>Queues the payload of an RTP packet (header and extension are removed here).</summary>
    public void PushRtpPacket(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 12 || (packet[0] >> 6) != 2) return;
        if ((packet[1] & 0x7F) != PayloadType) return;

        int offset = 12 + (packet[0] & 0x0F) * 4;
        if ((packet[0] & 0x10) != 0)
        {
            if (packet.Length < offset + 4) return;
            offset += 4 + BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset + 2, 2)) * 4;
        }
        int end = packet.Length;
        if ((packet[0] & 0x20) != 0 && end > offset) end -= packet[end - 1];
        if (end <= offset) return;

        Append(packet[offset..end]);
    }

    /// <summary>
    /// Extracts the next complete frame, if there is one. Records that are not video
    /// (fillers, unknown types) are skipped.
    /// </summary>
    public bool TryReadFrame(out AntsCombFrame frame)
    {
        while (_end - _start >= RecordHeaderSize)
        {
            var header = _buffer.AsSpan(_start, RecordHeaderSize);
            uint magic = BinaryPrimitives.ReadUInt32LittleEndian(header);

            if (magic == 0)
            {
                _start += RecordHeaderSize;      // filler
                continue;
            }
            if (magic != FrameMagic)
            {
                Resync();
                continue;
            }

            uint type = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(header[20..]);
            if (length > MaxFrameSize)
            {
                _start += 4;                      // implausible header: look for the next one
                SkippedBytes += 4;
                Resync();
                continue;
            }
            if (_end - _start < RecordHeaderSize + (int)length)
                break;                            // frame not yet fully arrived

            int dataStart = _start + RecordHeaderSize;
            _start = dataStart + (int)length;
            bool isKey = type is KeyFrameType or SubKeyFrameType;
            if (!isKey && type is not (DeltaFrameType or SubDeltaFrameType))
                continue;                         // non-video record: skipped by its length

            uint seconds = BinaryPrimitives.ReadUInt32LittleEndian(header[12..]);
            uint micros = BinaryPrimitives.ReadUInt32LittleEndian(header[16..]);
            var time = DateTime.UnixEpoch.AddSeconds(seconds).AddTicks(Math.Min(micros, 999_999u) * 10L);
            frame = new AntsCombFrame(
                isKey,
                BinaryPrimitives.ReadUInt32LittleEndian(header[8..]),
                DateTime.SpecifyKind(time, DateTimeKind.Unspecified),
                BinaryPrimitives.ReadUInt32LittleEndian(header[32..]),
                BinaryPrimitives.ReadUInt16LittleEndian(header[24..]),
                BinaryPrimitives.ReadUInt16LittleEndian(header[26..]),
                _buffer.AsSpan(dataStart, (int)length).ToArray());
            return true;
        }

        frame = default;
        return false;
    }

    private void Append(ReadOnlySpan<byte> data)
    {
        if (_end + data.Length > _buffer.Length)
        {
            int pending = _end - _start;
            if (pending + data.Length > _buffer.Length)
            {
                var bigger = new byte[Math.Max(_buffer.Length * 2, pending + data.Length)];
                Buffer.BlockCopy(_buffer, _start, bigger, 0, pending);
                _buffer = bigger;
            }
            else
            {
                Buffer.BlockCopy(_buffer, _start, _buffer, 0, pending);
            }
            _start = 0;
            _end = pending;
        }
        data.CopyTo(_buffer.AsSpan(_end));
        _end += data.Length;
    }

    /// <summary>Advances to the next 00 00 01 AB sequence (or keeps the last 3 bytes).</summary>
    private void Resync()
    {
        ReadOnlySpan<byte> magic = [0x00, 0x00, 0x01, 0xAB];
        int found = _buffer.AsSpan(_start, _end - _start).IndexOf(magic);
        int skip = found >= 0 ? found : Math.Max(0, _end - _start - 3);
        if (skip == 0 && found != 0) skip = 1;
        SkippedBytes += skip;
        _start += skip;
    }
}
