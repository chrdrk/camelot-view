using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// La verifica del collegamento video dalle risposte del dispositivo a una richiesta di
/// descrizione del flusso. Risposte scritte a mano, nessuna rete.
/// </summary>
public class VideoConnectionCheckTests
{
    private const string Sdp =
        "RTSP/1.0 200 OK\r\nCSeq: 1\r\nContent-Type: application/sdp\r\nContent-Length: 400\r\n\r\n" +
        "v=0\r\no=- 1 1 IN IP4 192.0.2.10\r\ns=Media\r\nt=0 0\r\n" +
        "m=video 0 RTP/AVP 96\r\na=control:trackID=0\r\na=rtpmap:96 H264/90000\r\n";

    private const string Audio = "m=audio 0 RTP/AVP 0\r\na=control:trackID=1\r\na=rtpmap:0 PCMU/8000\r\n";
    private const string Metadata = "m=application 0 RTP/AVP 106\r\na=control:trackID=2\r\na=rtpmap:106 vnd.onvif.metadata/90000\r\n";

    [Fact]
    public void Un_flusso_con_solo_video_viene_descritto()
    {
        var check = VideoConnectionCheck.ParseDescribeResponse(Sdp);

        Assert.Equal(VideoCheckOutcome.Ok, check.Outcome);
        Assert.Equal("H264", check.Codec);
        Assert.False(check.HasAudio);
        Assert.False(check.HasMotionEvents);
    }

    [Fact]
    public void Audio_ed_eventi_di_movimento_vengono_riconosciuti()
    {
        var check = VideoConnectionCheck.ParseDescribeResponse(Sdp + Audio + Metadata);

        Assert.True(check.Answers);
        Assert.Equal("H264", check.Codec);          // il codec è quello del video, non dell'audio
        Assert.True(check.HasAudio);
        Assert.True(check.HasMotionEvents);
    }

    [Fact]
    public void Una_risposta_senza_video_non_passa_per_buona()
    {
        var check = VideoConnectionCheck.ParseDescribeResponse("RTSP/1.0 200 OK\r\nCSeq: 1\r\n\r\nv=0\r\n" + Audio);

        Assert.Equal(VideoCheckOutcome.Unexpected, check.Outcome);
    }

    [Theory]
    [InlineData("RTSP/1.0 404 Not Found\r\nCSeq: 1\r\n\r\n", VideoCheckOutcome.WrongAddress)]
    [InlineData("RTSP/1.0 401 Unauthorized\r\nCSeq: 1\r\nWWW-Authenticate: Basic realm=\"x\"\r\n\r\n", VideoCheckOutcome.WrongCredentials)]
    [InlineData("RTSP/1.0 401 Unauthorized\r\nCSeq: 1\r\n\r\n", VideoCheckOutcome.WrongCredentials)]
    [InlineData("RTSP/1.0 401 Unauthorized\r\nCSeq: 1\r\nWWW-Authenticate: Digest realm=\"x\", nonce=\"y\"\r\n\r\n", VideoCheckOutcome.OtherAuthentication)]
    [InlineData("RTSP/1.0 503 Service Unavailable\r\nCSeq: 1\r\n\r\n", VideoCheckOutcome.Unexpected)]
    [InlineData("HTTP/1.1 400 Bad Request\r\n\r\n", VideoCheckOutcome.Unexpected)]
    [InlineData("", VideoCheckOutcome.Unexpected)]
    public void I_rifiuti_vengono_distinti(string response, VideoCheckOutcome expected)
    {
        Assert.Equal(expected, VideoConnectionCheck.ParseDescribeResponse(response).Outcome);
    }

    [Fact]
    public void Il_riepilogo_dice_cosa_risponde_e_cosa_no()
    {
        var ok = new VideoCheck(VideoCheckOutcome.Ok, "H264", HasAudio: false, HasMotionEvents: true);

        var both = VideoConnectionCheck.Summarize(3, ok, ok);
        Assert.Contains("canale 3", both, StringComparison.Ordinal);
        Assert.Contains("principale risponde (H264) e anche il secondario", both, StringComparison.Ordinal);
        Assert.Contains("Eventi di movimento: presenti", both, StringComparison.Ordinal);
        Assert.Contains("Audio: assente", both, StringComparison.Ordinal);

        var noSub = VideoConnectionCheck.Summarize(1, ok, new VideoCheck(VideoCheckOutcome.WrongAddress));
        Assert.Contains("il secondario no", noSub, StringComparison.Ordinal);

        var wrong = VideoConnectionCheck.Summarize(1, new VideoCheck(VideoCheckOutcome.WrongAddress), ok);
        Assert.Contains("non risponde", wrong, StringComparison.Ordinal);
        Assert.Contains("prova un'altra marca", wrong, StringComparison.Ordinal);

        var down = VideoConnectionCheck.Summarize(1, new VideoCheck(VideoCheckOutcome.Unreachable), ok);
        Assert.Contains("porta RTSP non è raggiungibile", down, StringComparison.Ordinal);
    }

    [Fact]
    public void Senza_eventi_di_movimento_si_indica_l_alternativa()
    {
        var plain = new VideoCheck(VideoCheckOutcome.Ok, "H265");

        var text = VideoConnectionCheck.Summarize(1, plain, plain);

        Assert.Contains("non dichiarati", text, StringComparison.Ordinal);
        Assert.Contains("rilevamento sull'immagine", text, StringComparison.Ordinal);
    }
}
