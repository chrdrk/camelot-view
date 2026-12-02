using System.IO;
using System.Text;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Lettura di una sessione RTSP su TCP, con risposte e pacchetti mescolati. Flussi costruiti a
/// mano in memoria, nessuna rete.
/// </summary>
public class RtspInterleavedReaderTests
{
    private static byte[] Packet(int channel, params byte[] payload) =>
        [(byte)'$', (byte)channel, (byte)(payload.Length >> 8), (byte)payload.Length, .. payload];

    private static byte[] Text(string text) => Encoding.ASCII.GetBytes(text);

    private static RtspInterleavedReader Reader(params byte[][] parts) =>
        new(new MemoryStream(parts.SelectMany(p => p).ToArray()));

    /// <summary>Un flusso che consegna pochi byte per volta, come può fare la rete.</summary>
    private sealed class Trickle(byte[] data, int chunk) : MemoryStream(data)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, chunk));
    }

    [Fact]
    public void Una_risposta_viene_letta_con_il_suo_corpo()
    {
        var reader = Reader(Text("RTSP/1.0 200 OK\r\nCSeq: 1\r\nContent-Length: 5\r\n\r\nv=0\r\n"), Packet(0, 1, 2, 3));

        var response = reader.ReadResponse();

        Assert.StartsWith("RTSP/1.0 200 OK", response, StringComparison.Ordinal);
        Assert.EndsWith("v=0\r\n", response, StringComparison.Ordinal);
        Assert.Equal([1, 2, 3], reader.ReadPacket(out int channel));
        Assert.Equal(0, channel);
    }

    [Fact]
    public void I_pacchetti_prima_di_una_risposta_vengono_saltati()
    {
        var reader = Reader(Packet(0, 9, 9), Packet(1, 8), Text("RTSP/1.0 200 OK\r\nCSeq: 2\r\n\r\n"));

        Assert.StartsWith("RTSP/1.0 200 OK", reader.ReadResponse(), StringComparison.Ordinal);
    }

    [Fact]
    public void Una_risposta_in_mezzo_ai_pacchetti_viene_scartata()
    {
        var reader = Reader(Packet(0, 1), Text("RTSP/1.0 200 OK\r\nCSeq: 7\r\n\r\n"), Packet(2, 5, 6));

        Assert.Equal([1], reader.ReadPacket(out int first));
        Assert.Equal([5, 6], reader.ReadPacket(out int second));
        Assert.Equal((0, 2), (first, second));
    }

    [Fact]
    public void Alla_fine_del_flusso_il_pacchetto_è_null_e_la_risposta_è_un_errore()
    {
        var reader = Reader(Packet(0, 1));

        Assert.NotNull(reader.ReadPacket(out _));
        Assert.Null(reader.ReadPacket(out int channel));
        Assert.Equal(-1, channel);
        Assert.Throws<IOException>(() => Reader(Packet(0, 1)).ReadResponse());
    }

    [Fact]
    public void Un_pacchetto_tagliato_a_metà_dalla_chiusura_non_viene_consegnato()
    {
        var whole = Packet(0, 1, 2, 3, 4, 5, 6);

        Assert.Null(Reader(whole[..7]).ReadPacket(out _));
    }

    [Fact]
    public void I_dati_possono_arrivare_pochi_byte_per_volta()
    {
        var data = Text("RTSP/1.0 200 OK\r\nContent-Length: 3\r\n\r\nabc").Concat(Packet(0, 1, 2, 3, 4, 5)).Concat(Packet(1, 7)).ToArray();
        var reader = new RtspInterleavedReader(new Trickle(data, chunk: 3));

        Assert.EndsWith("abc", reader.ReadResponse(), StringComparison.Ordinal);
        Assert.Equal([1, 2, 3, 4, 5], reader.ReadPacket(out _));
        Assert.Equal([7], reader.ReadPacket(out int channel));
        Assert.Equal(1, channel);
    }

    [Fact]
    public void Un_flusso_che_non_è_RTSP_viene_rifiutato_invece_di_riempire_la_memoria()
    {
        var reader = Reader(Enumerable.Repeat((byte)'x', 20_000).ToArray());

        Assert.Throws<IOException>(() => reader.ReadPacket(out _));
    }

    [Fact]
    public void Una_lunghezza_del_corpo_assurda_non_viene_creduta()
    {
        var reader = Reader(Text("RTSP/1.0 200 OK\r\nContent-Length: 99999999\r\n\r\n"), Packet(0, 4));

        Assert.EndsWith("\r\n\r\n", reader.ReadResponse(), StringComparison.Ordinal);
        Assert.Equal([4], reader.ReadPacket(out _));
    }

    [Theory]
    [InlineData("RTSP/1.0 404 Not Found\r\nCSeq: 1\r\n\r\n", "RTSP/1.0 404 Not Found")]
    [InlineData("senza a capo", "senza a capo")]
    [InlineData("", "")]
    public void La_prima_riga_di_una_risposta(string response, string expected)
    {
        Assert.Equal(expected, RtspText.FirstLine(response));
    }

    [Theory]
    [InlineData("rtsp://utente:segreto@192.0.2.10:554/ch01.264", "rtsp://192.0.2.10:554/ch01.264")]
    [InlineData("rtsp://utente@192.0.2.10/ch01.264", "rtsp://192.0.2.10/ch01.264")]
    [InlineData("rtsp://192.0.2.10:554/ch01.264", "rtsp://192.0.2.10:554/ch01.264")]
    [InlineData("rtsp://192.0.2.10/percorso@strano", "rtsp://192.0.2.10/percorso@strano")]   // la «@» nel percorso resta
    [InlineData("non-un-indirizzo", "non-un-indirizzo")]
    public void Le_credenziali_non_restano_nell_indirizzo_della_richiesta(string url, string expected)
    {
        Assert.Equal(expected, RtspText.StripCredentials(url));
    }
}
