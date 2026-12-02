using System.IO;
using System.Text;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Reading an RTSP session over TCP, with responses and packets mixed together. Streams built by
/// hand in memory, no network.
/// </summary>
public class RtspInterleavedReaderTests
{
    private static byte[] Packet(int channel, params byte[] payload) =>
        [(byte)'$', (byte)channel, (byte)(payload.Length >> 8), (byte)payload.Length, .. payload];

    private static byte[] Text(string text) => Encoding.ASCII.GetBytes(text);

    private static RtspInterleavedReader Reader(params byte[][] parts) =>
        new(new MemoryStream(parts.SelectMany(p => p).ToArray()));

    /// <summary>A stream that delivers a few bytes at a time, as the network can do.</summary>
    private sealed class Trickle(byte[] data, int chunk) : MemoryStream(data)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, chunk));
    }

    [Fact]
    public void A_response_is_read_with_its_body()
    {
        var reader = Reader(Text("RTSP/1.0 200 OK\r\nCSeq: 1\r\nContent-Length: 5\r\n\r\nv=0\r\n"), Packet(0, 1, 2, 3));

        var response = reader.ReadResponse();

        Assert.StartsWith("RTSP/1.0 200 OK", response, StringComparison.Ordinal);
        Assert.EndsWith("v=0\r\n", response, StringComparison.Ordinal);
        Assert.Equal([1, 2, 3], reader.ReadPacket(out int channel));
        Assert.Equal(0, channel);
    }

    [Fact]
    public void Packets_before_a_response_are_skipped()
    {
        var reader = Reader(Packet(0, 9, 9), Packet(1, 8), Text("RTSP/1.0 200 OK\r\nCSeq: 2\r\n\r\n"));

        Assert.StartsWith("RTSP/1.0 200 OK", reader.ReadResponse(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_response_among_the_packets_is_discarded()
    {
        var reader = Reader(Packet(0, 1), Text("RTSP/1.0 200 OK\r\nCSeq: 7\r\n\r\n"), Packet(2, 5, 6));

        Assert.Equal([1], reader.ReadPacket(out int first));
        Assert.Equal([5, 6], reader.ReadPacket(out int second));
        Assert.Equal((0, 2), (first, second));
    }

    [Fact]
    public void At_the_end_of_the_stream_the_packet_is_null_and_the_response_is_an_error()
    {
        var reader = Reader(Packet(0, 1));

        Assert.NotNull(reader.ReadPacket(out _));
        Assert.Null(reader.ReadPacket(out int channel));
        Assert.Equal(-1, channel);
        Assert.Throws<IOException>(() => Reader(Packet(0, 1)).ReadResponse());
    }

    [Fact]
    public void A_packet_cut_in_half_by_the_close_is_not_delivered()
    {
        var whole = Packet(0, 1, 2, 3, 4, 5, 6);

        Assert.Null(Reader(whole[..7]).ReadPacket(out _));
    }

    [Fact]
    public void Data_can_arrive_a_few_bytes_at_a_time()
    {
        var data = Text("RTSP/1.0 200 OK\r\nContent-Length: 3\r\n\r\nabc").Concat(Packet(0, 1, 2, 3, 4, 5)).Concat(Packet(1, 7)).ToArray();
        var reader = new RtspInterleavedReader(new Trickle(data, chunk: 3));

        Assert.EndsWith("abc", reader.ReadResponse(), StringComparison.Ordinal);
        Assert.Equal([1, 2, 3, 4, 5], reader.ReadPacket(out _));
        Assert.Equal([7], reader.ReadPacket(out int channel));
        Assert.Equal(1, channel);
    }

    [Fact]
    public void A_stream_that_is_not_RTSP_is_rejected_instead_of_filling_memory()
    {
        var reader = Reader(Enumerable.Repeat((byte)'x', 20_000).ToArray());

        Assert.Throws<IOException>(() => reader.ReadPacket(out _));
    }

    [Fact]
    public void An_absurd_body_length_is_not_believed()
    {
        var reader = Reader(Text("RTSP/1.0 200 OK\r\nContent-Length: 99999999\r\n\r\n"), Packet(0, 4));

        Assert.EndsWith("\r\n\r\n", reader.ReadResponse(), StringComparison.Ordinal);
        Assert.Equal([4], reader.ReadPacket(out _));
    }

    [Theory]
    [InlineData("RTSP/1.0 404 Not Found\r\nCSeq: 1\r\n\r\n", "RTSP/1.0 404 Not Found")]
    [InlineData("senza a capo", "senza a capo")]
    [InlineData("", "")]
    public void The_first_line_of_a_response(string response, string expected)
    {
        Assert.Equal(expected, RtspText.FirstLine(response));
    }

    [Theory]
    [InlineData("rtsp://utente:segreto@192.0.2.10:554/ch01.264", "rtsp://192.0.2.10:554/ch01.264")]
    [InlineData("rtsp://utente@192.0.2.10/ch01.264", "rtsp://192.0.2.10/ch01.264")]
    [InlineData("rtsp://192.0.2.10:554/ch01.264", "rtsp://192.0.2.10:554/ch01.264")]
    [InlineData("rtsp://192.0.2.10/percorso@strano", "rtsp://192.0.2.10/percorso@strano")]   // the "@" in the path stays
    [InlineData("non-un-indirizzo", "non-un-indirizzo")]
    public void Credentials_do_not_stay_in_the_request_address(string url, string expected)
    {
        Assert.Equal(expected, RtspText.StripCredentials(url));
    }
}
