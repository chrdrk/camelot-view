using System.Buffers.Binary;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Il formato è documentato in docs/PROTOCOLLO.md («Contenitore AntsComb»). I flussi di
/// prova sono costruiti qui, byte per byte, secondo quella descrizione.
/// </summary>
public class AntsCombDemuxerTests
{
    internal const uint KeyMain = 1, DeltaMain = 9, KeySub = 18, DeltaSub = 19, Filler = 27;

    /// <summary>Un record: intestazione di 36 byte little-endian seguita dai dati.</summary>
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

    /// <summary>Il riempitivo osservato nel flusso: 36 byte con magic 0 e tipo 27.</summary>
    private static byte[] FillerRecord()
    {
        var r = new byte[36];
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(4), Filler);
        return r;
    }

    /// <summary>Pacchetto RTP come li manda il registratore: estensione C4DB di 4 parole, payload 110.</summary>
    internal static byte[] Rtp(ReadOnlySpan<byte> payload, int payloadType = 110, ushort sequence = 1)
    {
        var p = new byte[12 + 20 + payload.Length];
        p[0] = 0x90;                                                 // versione 2, bit di estensione
        p[1] = (byte)payloadType;
        BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(2), sequence);
        p[12] = 0xC4; p[13] = 0xDB; p[14] = 0x00; p[15] = 0x04;      // profilo, lunghezza in parole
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
    public void Un_fotogramma_in_un_pacchetto_viene_letto_con_tutti_i_campi()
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
    public void L_ora_e_quella_locale_del_registratore_con_i_microsecondi()
    {
        var demuxer = new AntsCombDemuxer();
        // 1.795.770.055 s dal 1970 = 27/11/2026 09:00:55, letto come ora locale (non UTC)
        demuxer.PushRtpPacket(Rtp(Record(KeyMain, 1, Bytes(10, 1), seconds: 1_795_770_055, micros: 640_185)));

        var frame = Assert.Single(ReadAll(demuxer));
        Assert.Equal(new DateTime(2026, 11, 27, 9, 0, 55).AddTicks(640_185 * 10), frame.Time);
        Assert.Equal(DateTimeKind.Unspecified, frame.Time.Kind);
    }

    [Fact]
    public void Un_fotogramma_spezzato_su_piu_pacchetti_viene_ricomposto()
    {
        var data = Bytes(100_000, 2);
        var record = Record(KeyMain, 7, data);
        var demuxer = new AntsCombDemuxer();

        // Pezzi da 32.748 byte come quelli veri; finché manca l'ultimo non esce nulla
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
    public void Piu_record_nello_stesso_pacchetto_e_riempitivi_in_mezzo()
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
    public void I_tipi_del_flusso_secondario_sono_riconosciuti()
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
    public void Un_record_di_tipo_sconosciuto_viene_saltato_con_la_sua_lunghezza()
    {
        var wanted = Bytes(120, 7);
        var demuxer = new AntsCombDemuxer();
        demuxer.PushRtpPacket(Rtp([.. Record(99, 1, Bytes(77, 8)), .. Record(DeltaMain, 2, wanted)]));

        var frame = Assert.Single(ReadAll(demuxer));
        Assert.Equal(wanted, frame.Data);
        Assert.Equal(0, demuxer.SkippedBytes);
    }

    [Fact]
    public void Dopo_byte_non_riconosciuti_si_riallinea_sul_record_successivo()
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
    public void I_pacchetti_di_un_altro_tipo_di_payload_sono_ignorati()
    {
        var demuxer = new AntsCombDemuxer();
        demuxer.PushRtpPacket(Rtp(Record(KeyMain, 1, Bytes(50, 10)), payloadType: 96));
        demuxer.PushRtpPacket([0x80, 110, 0, 1]);                    // troppo corto per essere RTP

        Assert.Empty(ReadAll(demuxer));
    }

    [Fact]
    public void Una_lunghezza_non_credibile_non_blocca_il_flusso()
    {
        var wanted = Bytes(90, 11);
        var broken = Record(KeyMain, 1, []);
        BinaryPrimitives.WriteUInt32LittleEndian(broken.AsSpan(20), 0x7FFF_FFFF);    // 2 GB dichiarati
        var demuxer = new AntsCombDemuxer();
        demuxer.PushRtpPacket(Rtp([.. broken, .. Record(KeyMain, 2, wanted)]));

        var frame = Assert.Single(ReadAll(demuxer));
        Assert.Equal(2u, frame.Number);
        Assert.Equal(wanted, frame.Data);
    }
}
