using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// The packets produced are read back here with a small MPEG-TS reader independent of
/// the muxer: if the two do not agree on the format, the tests fail.
/// </summary>
public class H264TsMuxerTests
{
    private const int PacketSize = 188;
    private const int PatPid = 0x0000, PmtPid = 0x1000, VideoPid = 0x0100;
    private static readonly byte[] Aud = [0x00, 0x00, 0x00, 0x01, 0x09, 0xF0];

    private sealed record TsPacket(int Pid, bool UnitStart, int Counter, bool RandomAccess, long? Pcr, byte[] Payload);

    private static List<TsPacket> Parse(byte[] ts)
    {
        Assert.Equal(0, ts.Length % PacketSize);
        var packets = new List<TsPacket>();
        for (int o = 0; o < ts.Length; o += PacketSize)
        {
            var p = ts.AsSpan(o, PacketSize);
            Assert.Equal(0x47, p[0]);
            int pid = ((p[1] & 0x1F) << 8) | p[2];
            bool unitStart = (p[1] & 0x40) != 0;
            int control = (p[3] >> 4) & 3;
            int counter = p[3] & 0x0F;
            int i = 4;
            bool randomAccess = false;
            long? pcr = null;
            if ((control & 2) != 0)
            {
                int length = p[4];
                if (length > 0)
                {
                    randomAccess = (p[5] & 0x40) != 0;
                    if ((p[5] & 0x10) != 0)
                        pcr = ((long)p[6] << 25) | ((long)p[7] << 17) | ((long)p[8] << 9) | ((long)p[9] << 1) | (long)(p[10] >> 7);
                }
                i = 5 + length;
            }
            Assert.True((control & 1) != 0, "every packet must carry data");
            packets.Add(new TsPacket(pid, unitStart, counter, randomAccess, pcr, p[i..].ToArray()));
        }
        return packets;
    }

    private static long ReadPts(ReadOnlySpan<byte> p) =>
        ((long)(p[0] & 0x0E) << 29) | ((long)p[1] << 22) | ((long)(p[2] & 0xFE) << 14) | ((long)p[3] << 7) | (long)(p[4] >> 1);

    /// <summary>CRC-32 MPEG-2: computed on a section including its CRC it must give zero.</summary>
    private static uint Crc(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            crc ^= (uint)b << 24;
            for (int i = 0; i < 8; i++)
                crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04C11DB7 : crc << 1;
        }
        return crc;
    }

    private static byte[] Frame(int length, int seed)
    {
        var b = new byte[length];
        new Random(seed).NextBytes(b);
        return b;
    }

    [Fact]
    public void The_key_frame_is_preceded_by_the_tables()
    {
        var packets = Parse(new H264TsMuxer().Mux(Frame(1000, 1), pts: 180_000, keyFrame: true));

        Assert.Equal(PatPid, packets[0].Pid);
        Assert.Equal(PmtPid, packets[1].Pid);
        Assert.All(packets.Skip(2), p => Assert.Equal(VideoPid, p.Pid));

        // Sections: after the pointer field, three header bytes with the length
        foreach (var table in packets.Take(2))
        {
            var section = table.Payload.AsSpan(1);
            int length = ((section[1] & 0x0F) << 8) | section[2];
            Assert.Equal(0u, Crc(section[..(3 + length)]));
        }
        // The PAT points to the PMT, the PMT points to a single H.264 stream on the video PID
        var pat = packets[0].Payload.AsSpan(1);
        Assert.Equal(PmtPid, ((pat[10] & 0x1F) << 8) | pat[11]);
        var pmt = packets[1].Payload.AsSpan(1);
        Assert.Equal(0x1B, pmt[12]);
        Assert.Equal(VideoPid, ((pmt[13] & 0x1F) << 8) | pmt[14]);
    }

    [Fact]
    public void Only_key_frames_and_the_first_frame_carry_the_tables()
    {
        var muxer = new H264TsMuxer();
        var first = Parse(muxer.Mux(Frame(100, 1), 180_000, keyFrame: false));
        var second = Parse(muxer.Mux(Frame(100, 2), 183_600, keyFrame: false));
        var third = Parse(muxer.Mux(Frame(100, 3), 187_200, keyFrame: true));

        Assert.Equal(PatPid, first[0].Pid);              // without tables the stream would not be readable
        Assert.All(second, p => Assert.Equal(VideoPid, p.Pid));
        Assert.Equal(PatPid, third[0].Pid);
    }

    [Fact]
    public void The_first_packet_carries_PCR_and_the_PES_carries_PTS()
    {
        const long pts = 123_456_789;
        var video = Parse(new H264TsMuxer().Mux(Frame(400, 4), pts, keyFrame: true)).Where(p => p.Pid == VideoPid).ToList();

        Assert.True(video[0].UnitStart);
        Assert.True(video[0].RandomAccess);
        Assert.Equal(pts - 9000, video[0].Pcr);                     // the PCR precedes the frame by 100 ms
        Assert.All(video.Skip(1), p => Assert.False(p.UnitStart));

        var pes = video[0].Payload.AsSpan();
        Assert.Equal(new byte[] { 0x00, 0x00, 0x01, 0xE0 }, pes[..4].ToArray());
        Assert.Equal(0x80, pes[7] & 0xC0);                           // PTS only
        Assert.Equal(pts, ReadPts(pes[9..14]));
    }

    [Fact]
    public void A_predicted_frame_is_not_an_entry_point()
    {
        var muxer = new H264TsMuxer();
        muxer.Mux(Frame(50, 1), 180_000, keyFrame: true);
        var video = Parse(muxer.Mux(Frame(50, 2), 183_600, keyFrame: false));

        Assert.False(video[0].RandomAccess);
        Assert.NotNull(video[0].Pcr);
    }

    /// <summary>
    /// The lengths around the packet boundaries (176 usable bytes in the first, 184 in the
    /// others) are those where the padding can be off by one byte.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(155)]      // PES (14) + delimiter (6) + 155 = 175: one padding byte
    [InlineData(156)]      // exactly one packet
    [InlineData(157)]      // one byte in the second packet
    [InlineData(339)]      // second packet with a single padding byte
    [InlineData(340)]      // exactly two packets
    [InlineData(341)]
    [InlineData(5000)]
    [InlineData(272_152)]  // a real key frame of the main stream
    public void The_reassembled_data_is_the_original_data(int length)
    {
        var frame = Frame(length, length);
        var video = Parse(new H264TsMuxer().Mux(frame, 180_000, keyFrame: false)).Where(p => p.Pid == VideoPid).ToList();

        var payload = video.SelectMany(p => p.Payload).ToArray();
        int headerLength = 9 + payload[8];                           // PES header + optional fields
        Assert.Equal(Aud, payload[headerLength..(headerLength + Aud.Length)]);
        Assert.Equal(frame, payload[(headerLength + Aud.Length)..]);
    }

    [Fact]
    public void The_continuity_counters_advance_by_one_for_each_PID()
    {
        var muxer = new H264TsMuxer();
        var all = new List<TsPacket>();
        for (int i = 0; i < 40; i++)
            all.AddRange(Parse(muxer.Mux(Frame(700, i), 180_000 + i * 3600, keyFrame: i % 10 == 0)));

        foreach (var group in all.GroupBy(p => p.Pid))
        {
            int expected = group.First().Counter;
            foreach (var packet in group)
            {
                Assert.Equal(expected, packet.Counter);
                expected = (expected + 1) & 0x0F;
            }
        }
    }
}
