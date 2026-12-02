using System.Buffers.Binary;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// The format is documented in docs/PROTOCOL.md ("AntsComb container"). The test streams
/// are built here, byte by byte, following that description.
/// </summary>
public class AntsCombDemuxerTests
{
    internal const uint KeyMain = 1, DeltaMain = 9, KeySub = 18, DeltaSub = 19, Filler = 27;

    /// <summary>A record: a 36-byte little-endian header followed by the data.</summary>
    internal static byte[] Record(uint type, uint number, byte[] data, uint seconds = 1_795_770_055, uint micros = 640_185,
        ushort width = 1920, ushort height = 1080, uint timestamp = 725_072_901)
    {
        var r = new byte[36 + data.Length];
        r[2] = 0x01; r[3] = 0xAB;                                    // magic 00 00 01 AB
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(4), type);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(8), number);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(12), seconds);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(16), micros);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(20), (uint)data.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(24), width);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(26), height);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(28), 8);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(32), timestamp);
        data.CopyTo(r, 36);
        return r;
    }

    /// <summary>The filler observed in the stream: 36 bytes with magic 0 and type 27.</summary>
    private static byte[] FillerRecord()
    {
        var r = new byte[36];
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(4), Filler);
        return r;
    }

    /// <summary>An RTP packet as the recorder sends them: C4DB extension of 4 words, payload 110.</summary>
    internal static byte[] Rtp(ReadOnlySpan<byte> payload, int payloadType = 110, ushort sequence = 1)
    {
        var p = new byte[12 + 20 + payload.Length];
        p[0] = 0x90;                                                 // version 2, extension bit
        p[1] = (byte)payloadType;
        BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(2), sequence);
        p[12] = 0xC4; p[13] = 0xDB; p[14] = 0x00; p[15] = 0x04;      // profile, length in words
        p[16] = 0x80; p[17] = 0x01; p[18] = 0x04;
        payload.CopyTo(p.AsSpan(32));
        return p;
    }

    internal static byte[] Bytes(int length, int seed)
    {
        var b = new byte[length];
        new Random(seed).NextBytes(b);
        return b;
    }

    private static List<AntsCombFrame> ReadAll(AntsCombDemuxer demuxer)
    {
        var frames = new List<AntsCombFrame>();
        while (demuxer.TryReadFrame(out var f)) frames.Add(f);
        return frames;
    }

    [Fact]
    public void A_frame_in_one_packet_is_read_with_all_its_fields()
    {
        var data = Bytes(500, 1);
        var demuxer = new AntsCombDemuxer();
        demuxer.PushRtpPacket(Rtp(Record(KeyMain, 1_394_455, data)));

        var frame = Assert.Single(ReadAll(demuxer));
        Assert.True(frame.IsKeyFrame);
        Assert.Equal(1_394_455u, frame.Number);
        Assert.Equal(725_072_901u, frame.Timestamp90k);
        Assert.Equal(1920, frame.Width);
        Assert.Equal(1080, frame.Height);
        Assert.Equal(data, frame.Data);
        Assert.Equal(0, demuxer.SkippedBytes);
    }

    [Fact]
    public void The_time_is_the_recorder_local_time_with_the_microseconds()
    {
        var demuxer = new AntsCombDemuxer();
        // 1,795,770,055 s since 1970 = 27/11/2026 09:00:55, read as local time (not UTC)
        demuxer.PushRtpPacket(Rtp(Record(KeyMain, 1, Bytes(10, 1), seconds: 1_795_770_055, micros: 640_185)));

        var frame = Assert.Single(ReadAll(demuxer));
        Assert.Equal(new DateTime(2026, 11, 27, 9, 0, 55).AddTicks(640_185 * 10), frame.Time);
        Assert.Equal(DateTimeKind.Unspecified, frame.Time.Kind);
    }

    [Fact]
    public void A_frame_split_across_packets_is_reassembled()
    {
        var data = Bytes(100_000, 2);
        var record = Record(KeyMain, 7, data);
        var demuxer = new AntsCombDemuxer();

        // Pieces of 32,748 bytes like the real ones; until the last one arrives nothing comes out
        const int chunk = 32_748;
        for (int offset = 0; offset < record.Length; offset += chunk)
        {
            Assert.False(demuxer.TryReadFrame(out _));
            demuxer.PushRtpPacket(Rtp(record.AsSpan(offset, Math.Min(chunk, record.Length - offset))));
        }

        var frame = Assert.Single(ReadAll(demuxer));
        Assert.Equal(data, frame.Data);
    }

    [Fact]
    public void Several_records_in_the_same_packet_with_fillers_in_between()
    {
        var a = Bytes(300, 3);
        var b = Bytes(200, 4);
        byte[] stream = [.. Record(KeyMain, 10, a), .. FillerRecord(), .. Record(DeltaMain, 11, b), .. FillerRecord()];
        var demuxer = new AntsCombDemuxer();
        demuxer.PushRtpPacket(Rtp(stream));

        var frames = ReadAll(demuxer);
        Assert.Equal(2, frames.Count);
        Assert.True(frames[0].IsKeyFrame);
        Assert.False(frames[1].IsKeyFrame);
        Assert.Equal(a, frames[0].Data);
        Assert.Equal(b, frames[1].Data);
        Assert.Equal(0, demuxer.SkippedBytes);
    }

    [Fact]
    public void The_sub_stream_types_are_recognized()
    {
        var demuxer = new AntsCombDemuxer();
        demuxer.PushRtpPacket(Rtp([.. Record(KeySub, 1, Bytes(50, 5), width: 640, height: 360),
                                   .. Record(DeltaSub, 2, Bytes(40, 6), width: 640, height: 360)]));

        var frames = ReadAll(demuxer);
        Assert.Equal(2, frames.Count);
        Assert.True(frames[0].IsKeyFrame);
        Assert.False(frames[1].IsKeyFrame);
        Assert.Equal(640, frames[0].Width);
        Assert.Equal(360, frames[0].Height);
    }

    [Fact]
    public void A_record_of_unknown_type_is_skipped_by_its_length()
    {
        var wanted = Bytes(120, 7);
        var demuxer = new AntsCombDemuxer();
        demuxer.PushRtpPacket(Rtp([.. Record(99, 1, Bytes(77, 8)), .. Record(DeltaMain, 2, wanted)]));

        var frame = Assert.Single(ReadAll(demuxer));
        Assert.Equal(wanted, frame.Data);
        Assert.Equal(0, demuxer.SkippedBytes);
    }

    [Fact]
    public void After_unrecognized_bytes_it_realigns_on_the_next_record()
    {
        var wanted = Bytes(150, 9);
        var garbage = new byte[60];
        Array.Fill(garbage, (byte)0x55);
        var demuxer = new AntsCombDemuxer();
        demuxer.PushRtpPacket(Rtp([.. garbage, .. Record(KeyMain, 3, wanted)]));

        var frame = Assert.Single(ReadAll(demuxer));
        Assert.Equal(wanted, frame.Data);
        Assert.Equal(garbage.Length, demuxer.SkippedBytes);
    }

    [Fact]
    public void Packets_of_another_payload_type_are_ignored()
    {
        var demuxer = new AntsCombDemuxer();
        demuxer.PushRtpPacket(Rtp(Record(KeyMain, 1, Bytes(50, 10)), payloadType: 96));
        demuxer.PushRtpPacket([0x80, 110, 0, 1]);                    // too short to be RTP

        Assert.Empty(ReadAll(demuxer));
    }

    [Fact]
    public void An_implausible_length_does_not_block_the_stream()
    {
        var wanted = Bytes(90, 11);
        var broken = Record(KeyMain, 1, []);
        BinaryPrimitives.WriteUInt32LittleEndian(broken.AsSpan(20), 0x7FFF_FFFF);    // 2 GB declared
        var demuxer = new AntsCombDemuxer();
        demuxer.PushRtpPacket(Rtp([.. broken, .. Record(KeyMain, 2, wanted)]));

        var frame = Assert.Single(ReadAll(demuxer));
        Assert.Equal(2u, frame.Number);
        Assert.Equal(wanted, frame.Data);
    }
}
