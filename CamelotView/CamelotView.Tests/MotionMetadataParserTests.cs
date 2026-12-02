using System.Text;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Lettura degli eventi di movimento dalla traccia metadata: documenti e pacchetti scritti a
/// mano nella forma descritta in docs/PROTOCOLLO.md §4, nessuna rete.
/// </summary>
public class MotionMetadataParserTests
{
    private static string Event(string topic, string data) =>
        "<tt:MetadataStream xmlns:tt=\"http://www.onvif.org/ver10/schema\"><tt:Event><wsnt:NotificationMessage>" +
        $"<wsnt:Topic>{topic}</wsnt:Topic><wsnt:Message><tt:Message UtcTime=\"2025-01-01T00:00:00\">" +
        "<tt:Source><tt:SimpleItem Name=\"VideoSourceToken\" Value=\"VideoSource01\"/></tt:Source>" +
        $"<tt:Data>{data}</tt:Data></tt:Message></wsnt:Message></wsnt:NotificationMessage></tt:Event></tt:MetadataStream>";

    private static string Motion(bool state) =>
        Event("tns1:VideoSource/MotionAlarm", $"<tt:SimpleItem Name=\"State\" Value=\"{(state ? "true" : "false")}\"/>");

    /// <summary>Pacchetto RTP: intestazione di 12 byte, più le sorgenti aggiuntive e l'estensione chieste.</summary>
    private static byte[] Rtp(string text, int csrc = 0, int extensionWords = -1)
    {
        var packet = new List<byte> { (byte)(0x80 | csrc | (extensionWords >= 0 ? 0x10 : 0)), 106 };
        packet.AddRange(new byte[10 + 4 * csrc]);
        if (extensionWords >= 0)
        {
            packet.AddRange([0xBE, 0xDE, (byte)(extensionWords >> 8), (byte)extensionWords]);
            packet.AddRange(new byte[4 * extensionWords]);
        }
        packet.AddRange(Encoding.UTF8.GetBytes(text));
        return [.. packet];
    }

    /// <summary>Pacchetto come viaggia sul socket RTSP: «$», canale, lunghezza, contenuto.</summary>
    private static byte[] Interleaved(int channel, byte[] payload) =>
        [(byte)'$', (byte)channel, (byte)(payload.Length >> 8), (byte)payload.Length, .. payload];

    private static List<bool> Drain(List<byte> buffer, StringBuilder? xml = null)
    {
        var states = new List<bool>();
        MotionMetadataParser.Drain(buffer, xml ?? new StringBuilder(), states);
        return states;
    }

    // ---------------------------------------------------------------- documento

    [Fact]
    public void Un_evento_di_movimento_viene_riconosciuto()
    {
        Assert.True(MotionMetadataParser.ReadMotionState(Motion(true)));
        Assert.False(MotionMetadataParser.ReadMotionState(Motion(false)));
    }

    [Fact]
    public void L_ordine_degli_attributi_non_conta()
    {
        var doc = Event("tns1:VideoSource/MotionAlarm", "<tt:SimpleItem Value=\"true\" Name=\"State\"/>");

        Assert.True(MotionMetadataParser.ReadMotionState(doc));
    }

    [Fact]
    public void Un_documento_che_non_parla_di_movimento_viene_ignorato()
    {
        var other = Event("tns1:Device/Trigger/DigitalInput", "<tt:SimpleItem Name=\"State\" Value=\"true\"/>");
        var noState = Event("tns1:VideoSource/MotionAlarm", "<tt:SimpleItem Name=\"Altro\" Value=\"true\"/>");

        Assert.Null(MotionMetadataParser.ReadMotionState(other));
        Assert.Null(MotionMetadataParser.ReadMotionState(noState));
        Assert.Null(MotionMetadataParser.ReadMotionState("<tt:MetadataStream></tt:MetadataStream>"));
    }

    /// <summary>
    /// L'altra forma prevista da ONVIF per il movimento: regola CellMotionDetector, campo
    /// IsMotion. Documento scritto come lo descrive lo standard: sui dispositivi provati non
    /// compare, quindi qui si verifica la lettura, non il comportamento di un apparecchio.
    /// </summary>
    [Fact]
    public void La_forma_CellMotionDetector_viene_letta()
    {
        static string Cell(string item) => Event("tns1:RuleEngine/CellMotionDetector/Motion", item);

        Assert.True(MotionMetadataParser.ReadMotionState(Cell("<tt:SimpleItem Name=\"IsMotion\" Value=\"true\"/>")));
        Assert.False(MotionMetadataParser.ReadMotionState(Cell("<tt:SimpleItem Name=\"IsMotion\" Value=\"false\"/>")));
        Assert.True(MotionMetadataParser.ReadMotionState(Cell("<tt:SimpleItem Value=\"true\" Name=\"IsMotion\"/>")));
    }

    [Fact]
    public void Ogni_forma_guarda_solo_il_proprio_campo()
    {
        // Il campo dell'altra forma non conta: un MotionAlarm senza State non è un evento
        var alarmWithOtherField = Event("tns1:VideoSource/MotionAlarm", "<tt:SimpleItem Name=\"IsMotion\" Value=\"true\"/>");
        var cellWithOtherField = Event("tns1:RuleEngine/CellMotionDetector/Motion", "<tt:SimpleItem Name=\"State\" Value=\"true\"/>");

        Assert.Null(MotionMetadataParser.ReadMotionState(alarmWithOtherField));
        Assert.Null(MotionMetadataParser.ReadMotionState(cellWithOtherField));
    }

    // ---------------------------------------------------------------- pacchetti RTP

    [Theory]
    [InlineData(0, -1)]   // intestazione semplice
    [InlineData(2, -1)]   // due sorgenti aggiuntive
    [InlineData(0, 0)]    // estensione vuota
    [InlineData(1, 3)]    // sorgente aggiuntiva ed estensione di tre parole
    public void Il_contenuto_si_trova_dopo_l_intestazione_RTP_qualunque_sia_la_sua_lunghezza(int csrc, int extensionWords)
    {
        var states = new List<bool>();

        MotionMetadataParser.AppendRtpPacket(Rtp(Motion(true), csrc, extensionWords), new StringBuilder(), states);

        Assert.Equal([true], states);
    }

    [Fact]
    public void Un_pacchetto_troppo_corto_o_senza_contenuto_non_fa_danni()
    {
        var states = new List<bool>();
        var xml = new StringBuilder();

        MotionMetadataParser.AppendRtpPacket(new byte[5], xml, states);
        MotionMetadataParser.AppendRtpPacket(Rtp(string.Empty), xml, states);
        MotionMetadataParser.AppendRtpPacket([0x90, 106, .. new byte[10], 0xBE], xml, states);   // estensione dichiarata e tagliata

        Assert.Empty(states);
        Assert.Equal(0, xml.Length);
    }

    [Fact]
    public void Un_documento_spezzato_su_due_pacchetti_viene_ricomposto()
    {
        var doc = Motion(true);
        var xml = new StringBuilder();
        var states = new List<bool>();

        MotionMetadataParser.AppendRtpPacket(Rtp(doc[..80]), xml, states);
        Assert.Empty(states);

        MotionMetadataParser.AppendRtpPacket(Rtp(doc[80..]), xml, states);
        Assert.Equal([true], states);
        Assert.Equal(0, xml.Length);
    }

    [Fact]
    public void Più_documenti_nello_stesso_pacchetto_danno_gli_eventi_in_ordine()
    {
        var states = new List<bool>();

        MotionMetadataParser.AppendRtpPacket(Rtp(Motion(true) + Motion(false) + Motion(true)), new StringBuilder(), states);

        Assert.Equal([true, false, true], states);
    }

    [Fact]
    public void Il_testo_prima_dell_inizio_di_un_documento_viene_scartato()
    {
        var doc = Motion(true);
        var xml = new StringBuilder();
        var states = new List<bool>();

        MotionMetadataParser.AppendRtpPacket(Rtp("resto di un documento perso</tt:Altro>" + doc[..60]), xml, states);
        Assert.StartsWith("<tt:MetadataStream", xml.ToString(), StringComparison.Ordinal);

        MotionMetadataParser.AppendRtpPacket(Rtp(doc[60..]), xml, states);
        Assert.Equal([true], states);
    }

    [Fact]
    public void Un_accumulo_senza_documenti_non_cresce_senza_limite()
    {
        var xml = new StringBuilder();
        var states = new List<bool>();
        var filler = new string('x', 60_000);

        MotionMetadataParser.AppendRtpPacket(Rtp(filler), xml, states);
        MotionMetadataParser.AppendRtpPacket(Rtp(filler), xml, states);

        Assert.Equal(0, xml.Length);
        Assert.Empty(states);
    }

    // ---------------------------------------------------------------- flusso sul socket

    [Fact]
    public void Dal_flusso_si_leggono_solo_i_pacchetti_del_canale_dei_dati()
    {
        var buffer = new List<byte>();
        buffer.AddRange(Interleaved(1, Rtp(Motion(true))));    // canale 1: controllo, non dati
        buffer.AddRange(Interleaved(0, Rtp(Motion(true))));

        Assert.Equal([true], Drain(buffer));
        Assert.Empty(buffer);
    }

    [Fact]
    public void Una_risposta_RTSP_in_mezzo_ai_pacchetti_viene_saltata_con_il_suo_corpo()
    {
        var buffer = new List<byte>();
        buffer.AddRange(Interleaved(0, Rtp(Motion(true))));
        buffer.AddRange(Encoding.ASCII.GetBytes("RTSP/1.0 200 OK\r\nCSeq: 5\r\nContent-Length: 4\r\n\r\n$$$$"));
        buffer.AddRange(Interleaved(0, Rtp(Motion(false))));

        Assert.Equal([true, false], Drain(buffer));
        Assert.Empty(buffer);
    }

    [Fact]
    public void Un_pacchetto_arrivato_a_metà_aspetta_il_resto()
    {
        var frame = Interleaved(0, Rtp(Motion(true)));
        var buffer = new List<byte>(frame[..50]);
        var xml = new StringBuilder();

        Assert.Empty(Drain(buffer, xml));
        Assert.Equal(50, buffer.Count);

        buffer.AddRange(frame[50..]);
        Assert.Equal([true], Drain(buffer, xml));
        Assert.Empty(buffer);
    }

    [Fact]
    public void Una_risposta_RTSP_incompleta_aspetta_il_resto()
    {
        var buffer = new List<byte>(Encoding.ASCII.GetBytes("RTSP/1.0 200 OK\r\nCSeq: 5\r\nContent-Length: 10\r\n\r\n12345"));

        Assert.Empty(Drain(buffer));
        Assert.NotEmpty(buffer);

        buffer.AddRange(Encoding.ASCII.GetBytes("67890"));
        buffer.AddRange(Interleaved(0, Rtp(Motion(true))));
        Assert.Equal([true], Drain(buffer));
    }

    [Fact]
    public void Byte_estranei_senza_fine_non_riempiono_la_memoria()
    {
        var buffer = new List<byte>(Enumerable.Repeat((byte)'x', MotionMetadataParser.MaxBuffer + 1));

        Assert.Empty(Drain(buffer));
        Assert.Empty(buffer);
    }

    [Theory]
    [InlineData("CSeq: 1\r\nContent-Length: 120", 120)]
    [InlineData("CSeq: 1\r\ncontent-length:7", 7)]
    [InlineData("CSeq: 1", 0)]
    [InlineData("Content-Length: 99999999", 0)]            // assurdo: flusso fuori sincronia
    [InlineData("Content-Length: 99999999999999999999", 0)]
    public void La_lunghezza_del_corpo_non_si_fida_di_valori_assurdi(string header, int expected)
    {
        Assert.Equal(expected, MotionMetadataParser.ParseContentLength(header));
    }
}
