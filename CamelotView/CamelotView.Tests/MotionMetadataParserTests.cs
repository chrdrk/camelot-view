using System.Text;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Reading of motion events from the metadata track: documents and packets written by hand in
/// the form described in docs/PROTOCOL.md §4, no network.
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

    /// <summary>RTP packet: 12-byte header, plus the requested contributing sources and extension.</summary>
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

    /// <summary>Packet as it travels on the RTSP socket: "$", channel, length, payload.</summary>
    private static byte[] Interleaved(int channel, byte[] payload) =>
        [(byte)'$', (byte)channel, (byte)(payload.Length >> 8), (byte)payload.Length, .. payload];

    private static List<bool> Drain(List<byte> buffer, StringBuilder? xml = null)
    {
        var states = new List<bool>();
        MotionMetadataParser.Drain(buffer, xml ?? new StringBuilder(), states);
        return states;
    }

    // ---------------------------------------------------------------- document

    [Fact]
    public void A_motion_event_is_recognized()
    {
        Assert.True(MotionMetadataParser.ReadMotionState(Motion(true)));
        Assert.False(MotionMetadataParser.ReadMotionState(Motion(false)));
    }

    [Fact]
    public void The_order_of_the_attributes_does_not_matter()
    {
        var doc = Event("tns1:VideoSource/MotionAlarm", "<tt:SimpleItem Value=\"true\" Name=\"State\"/>");

        Assert.True(MotionMetadataParser.ReadMotionState(doc));
    }

    [Fact]
    public void A_document_that_is_not_about_motion_is_ignored()
    {
        var other = Event("tns1:Device/Trigger/DigitalInput", "<tt:SimpleItem Name=\"State\" Value=\"true\"/>");
        var noState = Event("tns1:VideoSource/MotionAlarm", "<tt:SimpleItem Name=\"Altro\" Value=\"true\"/>");

        Assert.Null(MotionMetadataParser.ReadMotionState(other));
        Assert.Null(MotionMetadataParser.ReadMotionState(noState));
        Assert.Null(MotionMetadataParser.ReadMotionState("<tt:MetadataStream></tt:MetadataStream>"));
    }

    /// <summary>
    /// The other form ONVIF provides for motion: rule CellMotionDetector, field IsMotion.
    /// Document written as the standard describes it: it does not appear on the tested devices,
    /// so this checks the reading, not the behavior of a device.
    /// </summary>
    [Fact]
    public void The_CellMotionDetector_form_is_read()
    {
        static string Cell(string item) => Event("tns1:RuleEngine/CellMotionDetector/Motion", item);

        Assert.True(MotionMetadataParser.ReadMotionState(Cell("<tt:SimpleItem Name=\"IsMotion\" Value=\"true\"/>")));
        Assert.False(MotionMetadataParser.ReadMotionState(Cell("<tt:SimpleItem Name=\"IsMotion\" Value=\"false\"/>")));
        Assert.True(MotionMetadataParser.ReadMotionState(Cell("<tt:SimpleItem Value=\"true\" Name=\"IsMotion\"/>")));
    }

    [Fact]
    public void Each_form_looks_only_at_its_own_field()
    {
        // The field of the other form does not count: a MotionAlarm without State is not an event
        var alarmWithOtherField = Event("tns1:VideoSource/MotionAlarm", "<tt:SimpleItem Name=\"IsMotion\" Value=\"true\"/>");
        var cellWithOtherField = Event("tns1:RuleEngine/CellMotionDetector/Motion", "<tt:SimpleItem Name=\"State\" Value=\"true\"/>");

        Assert.Null(MotionMetadataParser.ReadMotionState(alarmWithOtherField));
        Assert.Null(MotionMetadataParser.ReadMotionState(cellWithOtherField));
    }

    // ---------------------------------------------------------------- RTP packets

    [Theory]
    [InlineData(0, -1)]   // plain header
    [InlineData(2, -1)]   // two contributing sources
    [InlineData(0, 0)]    // empty extension
    [InlineData(1, 3)]    // contributing source and extension of three words
    public void The_payload_is_found_after_the_RTP_header_whatever_its_length(int csrc, int extensionWords)
    {
        var states = new List<bool>();

        MotionMetadataParser.AppendRtpPacket(Rtp(Motion(true), csrc, extensionWords), new StringBuilder(), states);

        Assert.Equal([true], states);
    }

    [Fact]
    public void A_packet_too_short_or_without_payload_does_no_harm()
    {
        var states = new List<bool>();
        var xml = new StringBuilder();

        MotionMetadataParser.AppendRtpPacket(new byte[5], xml, states);
        MotionMetadataParser.AppendRtpPacket(Rtp(string.Empty), xml, states);
        MotionMetadataParser.AppendRtpPacket([0x90, 106, .. new byte[10], 0xBE], xml, states);   // extension declared and cut off

        Assert.Empty(states);
        Assert.Equal(0, xml.Length);
    }

    [Fact]
    public void A_document_split_across_two_packets_is_reassembled()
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
    public void Several_documents_in_the_same_packet_give_the_events_in_order()
    {
        var states = new List<bool>();

        MotionMetadataParser.AppendRtpPacket(Rtp(Motion(true) + Motion(false) + Motion(true)), new StringBuilder(), states);

        Assert.Equal([true, false, true], states);
    }

    [Fact]
    public void The_text_before_the_start_of_a_document_is_discarded()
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
    public void A_buffer_without_documents_does_not_grow_without_limit()
    {
        var xml = new StringBuilder();
        var states = new List<bool>();
        var filler = new string('x', 60_000);

        MotionMetadataParser.AppendRtpPacket(Rtp(filler), xml, states);
        MotionMetadataParser.AppendRtpPacket(Rtp(filler), xml, states);

        Assert.Equal(0, xml.Length);
        Assert.Empty(states);
    }

    // ---------------------------------------------------------------- stream on the socket

    [Fact]
    public void Only_the_packets_of_the_data_channel_are_read_from_the_stream()
    {
        var buffer = new List<byte>();
        buffer.AddRange(Interleaved(1, Rtp(Motion(true))));    // channel 1: control, not data
        buffer.AddRange(Interleaved(0, Rtp(Motion(true))));

        Assert.Equal([true], Drain(buffer));
        Assert.Empty(buffer);
    }

    [Fact]
    public void An_RTSP_response_among_the_packets_is_skipped_with_its_body()
    {
        var buffer = new List<byte>();
        buffer.AddRange(Interleaved(0, Rtp(Motion(true))));
        buffer.AddRange(Encoding.ASCII.GetBytes("RTSP/1.0 200 OK\r\nCSeq: 5\r\nContent-Length: 4\r\n\r\n$$$$"));
        buffer.AddRange(Interleaved(0, Rtp(Motion(false))));

        Assert.Equal([true, false], Drain(buffer));
        Assert.Empty(buffer);
    }

    [Fact]
    public void A_half_arrived_packet_waits_for_the_rest()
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
    public void An_incomplete_RTSP_response_waits_for_the_rest()
    {
        var buffer = new List<byte>(Encoding.ASCII.GetBytes("RTSP/1.0 200 OK\r\nCSeq: 5\r\nContent-Length: 10\r\n\r\n12345"));

        Assert.Empty(Drain(buffer));
        Assert.NotEmpty(buffer);

        buffer.AddRange(Encoding.ASCII.GetBytes("67890"));
        buffer.AddRange(Interleaved(0, Rtp(Motion(true))));
        Assert.Equal([true], Drain(buffer));
    }

    [Fact]
    public void Endless_foreign_bytes_do_not_fill_the_memory()
    {
        var buffer = new List<byte>(Enumerable.Repeat((byte)'x', MotionMetadataParser.MaxBuffer + 1));

        Assert.Empty(Drain(buffer));
        Assert.Empty(buffer);
    }

    [Theory]
    [InlineData("CSeq: 1\r\nContent-Length: 120", 120)]
    [InlineData("CSeq: 1\r\ncontent-length:7", 7)]
    [InlineData("CSeq: 1", 0)]
    [InlineData("Content-Length: 99999999", 0)]            // absurd: stream out of sync
    [InlineData("Content-Length: 99999999999999999999", 0)]
    public void The_body_length_does_not_trust_absurd_values(string header, int expected)
    {
        Assert.Equal(expected, MotionMetadataParser.ParseContentLength(header));
    }
}
