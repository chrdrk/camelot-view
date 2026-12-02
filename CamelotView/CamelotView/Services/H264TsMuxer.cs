namespace CamelotView.Services;

/// <summary>
/// Packages H.264 frames (Annex B) into a minimal MPEG-TS stream, with a single
/// program and a single video track.
///
/// It gives LibVLC the true times of the frames: with "bare" H.264 LibVLC has to
/// make up a fixed frame rate and cannot tell where the playback is; with
/// TS every frame carries its own instant (PTS) and the player reports the exact
/// position, even when the frame rate is irregular or the recording has gaps.
///
/// The result is a sequence of 188-byte packets: PAT and PMT tables before
/// every key frame, then the frame in a PES with PTS, with the PCR in the first
/// packet.
/// </summary>
public sealed class H264TsMuxer
{
    private const int PacketSize = 188;
    private const int PmtPid = 0x1000;
    private const int VideoPid = 0x0100;
    /// <summary>Lead of the PCR over the PTS, in 90 kHz ticks (100 ms): the PCR must precede the frame.</summary>
    private const long PcrLead = 9000;

    private static readonly byte[] AccessUnitDelimiter = [0x00, 0x00, 0x00, 0x01, 0x09, 0xF0];
    private static readonly byte[] PatSection = WithCrc([0x00, 0xB0, 0x0D, 0x00, 0x01, 0xC1, 0x00, 0x00, 0x00, 0x01, 0xF0, 0x00]);
    private static readonly byte[] PmtSection = WithCrc([0x02, 0xB0, 0x12, 0x00, 0x01, 0xC1, 0x00, 0x00, 0xE1, 0x00, 0xF0, 0x00, 0x1B, 0xE1, 0x00, 0xF0, 0x00]);

    private int _patCounter;
    private int _pmtCounter;
    private int _videoCounter;
    private bool _tablesSent;

    /// <summary>
    /// Returns the TS packets of a frame.
    /// </summary>
    /// <param name="frame">H.264 Annex B of the frame (one or more NAL units with start code).</param>
    /// <param name="pts">Instant of the frame in 90 kHz ticks, increasing.</param>
    /// <param name="keyFrame">Key frame: it is preceded by the tables and marked as a random access point.</param>
    public byte[] Mux(ReadOnlySpan<byte> frame, long pts, bool keyFrame)
    {
        // PES: start code, video stream id, length 0 (not declared), PTS
        Span<byte> pesHeader =
        [
            0x00, 0x00, 0x01, 0xE0, 0x00, 0x00, 0x84, 0x80, 0x05,
            (byte)(0x21 | ((pts >> 29) & 0x0E)),
            (byte)(pts >> 22),
            (byte)(0x01 | ((pts >> 14) & 0xFE)),
            (byte)(pts >> 7),
            (byte)(0x01 | ((pts << 1) & 0xFE)),
        ];
        int payloadLength = pesHeader.Length + AccessUnitDelimiter.Length + frame.Length;
        var payload = payloadLength <= 4096 ? stackalloc byte[payloadLength] : new byte[payloadLength];
        pesHeader.CopyTo(payload);
        AccessUnitDelimiter.CopyTo(payload[pesHeader.Length..]);
        frame.CopyTo(payload[(pesHeader.Length + AccessUnitDelimiter.Length)..]);

        bool tables = keyFrame || !_tablesSent;
        // The first packet carries 8 bytes of adaptation field with the PCR: 176 usable bytes, then 184
        int videoPackets = 1 + Math.Max(0, (payloadLength - 176 + 183) / 184);
        var output = new byte[((tables ? 2 : 0) + videoPackets) * PacketSize];
        int o = 0;
        if (tables)
        {
            WriteSection(output.AsSpan(o, PacketSize), 0, PatSection, ref _patCounter);
            o += PacketSize;
            WriteSection(output.AsSpan(o, PacketSize), PmtPid, PmtSection, ref _pmtCounter);
            o += PacketSize;
            _tablesSent = true;
        }

        long pcr = Math.Max(0, pts - PcrLead);
        int offset = 0;
        bool first = true;
        while (offset < payloadLength)
        {
            var packet = output.AsSpan(o, PacketSize);
            o += PacketSize;
            int remaining = payloadLength - offset;
            int mandatory = first ? 8 : 0;                 // length + flags + PCR
            int room = PacketSize - 4 - mandatory;
            int take = Math.Min(remaining, room);
            int stuffing = room - take;                    // bytes to fill in the adaptation field

            packet[0] = 0x47;
            packet[1] = (byte)((first ? 0x40 : 0x00) | (VideoPid >> 8));
            packet[2] = VideoPid & 0xFF;
            bool adaptation = first || stuffing > 0;
            packet[3] = (byte)((adaptation ? 0x30 : 0x10) | (_videoCounter & 0x0F));
            _videoCounter++;

            int p = 4;
            if (adaptation)
            {
                int fieldLength = mandatory + stuffing - 1;    // excludes the length byte
                packet[p++] = (byte)fieldLength;
                if (fieldLength > 0)
                {
                    int flagsAt = p;
                    packet[p++] = 0x00;
                    if (first)
                    {
                        packet[flagsAt] = (byte)(0x10 | (keyFrame ? 0x40 : 0x00));   // PCR, random access point
                        packet[p++] = (byte)(pcr >> 25);
                        packet[p++] = (byte)(pcr >> 17);
                        packet[p++] = (byte)(pcr >> 9);
                        packet[p++] = (byte)(pcr >> 1);
                        packet[p++] = (byte)(((pcr & 1) << 7) | 0x7E);
                        packet[p++] = 0x00;
                    }
                    int end = 4 + 1 + fieldLength;
                    packet[p..end].Fill(0xFF);
                    p = end;
                }
            }
            payload.Slice(offset, take).CopyTo(packet[p..]);
            offset += take;
            first = false;
        }
        return output;
    }

    private static void WriteSection(Span<byte> packet, int pid, byte[] section, ref int counter)
    {
        packet.Fill(0xFF);
        packet[0] = 0x47;
        packet[1] = (byte)(0x40 | (pid >> 8));
        packet[2] = (byte)(pid & 0xFF);
        packet[3] = (byte)(0x10 | (counter & 0x0F));
        counter++;
        packet[4] = 0x00;                                   // pointer field
        section.CopyTo(packet[5..]);
    }

    /// <summary>Appends the MPEG-2 CRC-32 (polynomial 0x04C11DB7, no reflection).</summary>
    private static byte[] WithCrc(byte[] section)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in section)
        {
            crc ^= (uint)b << 24;
            for (int i = 0; i < 8; i++)
                crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04C11DB7 : crc << 1;
        }
        return [.. section, (byte)(crc >> 24), (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc];
    }
}
