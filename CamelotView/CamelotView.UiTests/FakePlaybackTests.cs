using System.IO;
using System.Net.Sockets;
using System.Text;
using CamelotView.UiTests.Fakes;

namespace CamelotView.UiTests;

/// <summary>
/// Il finto registratore stesso, senza il programma (prove normali, non aprono finestre): la
/// regola «dopo il TEARDOWN si legge finché il registratore tace» le prove della vista la
/// verificano solo se il finto distingue davvero un client che legge fino in fondo da uno che
/// chiude subito.
/// </summary>
public sealed class FakePlaybackTests
{
    private const string Path = "/recording_comb?ch=1&stream=0&start=20260102010000&stop=20260102011000&rec_inquiry_type=32767";

    [Fact]
    public void Un_client_che_legge_fino_al_silenzio_dopo_il_TEARDOWN_chiude_con_garbo()
    {
        using var recorder = new FakeRecorder();
        var playback = Play(recorder, out var client, out var stream);
        using (client)
        {
            Send(stream, recorder, "TEARDOWN", 4);
            stream.ReadTimeout = 250;
            var scratch = new byte[65536];
            try
            {
                while (stream.Read(scratch, 0, scratch.Length) > 0)
                {
                    // Si scarta tutto fino al silenzio, come FastPlaybackSession
                }
            }
            catch (IOException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.TimedOut })
            {
                // Silenzio: il registratore ha smesso di mandare
            }
            client.Client.Shutdown(SocketShutdown.Both);
        }
        Assert.True(Wait.Until(() => playback.End == FakePlaybackEnd.TeardownAndDrained, TimeSpan.FromSeconds(5)), playback.ToString());
        Assert.True(playback.FramesSent > 0);
    }

    [Fact]
    public void Un_client_che_chiude_subito_dopo_il_TEARDOWN_viene_segnalato()
    {
        using var recorder = new FakeRecorder();
        var playback = Play(recorder, out var client, out var stream);
        using (client)
        {
            Send(stream, recorder, "TEARDOWN", 4);
            Thread.Sleep(100);              // dati in arrivo non letti: la chiusura diventa un RESET
        }
        Assert.True(Wait.Until(() => playback.End == FakePlaybackEnd.ResetAfterTeardown, TimeSpan.FromSeconds(5)), playback.ToString());
    }

    /// <summary>DESCRIBE, SETUP e PLAY sul formato veloce; aspetta che arrivino dati.</summary>
    private static FakePlayback Play(FakeRecorder recorder, out TcpClient client, out NetworkStream stream)
    {
        client = new TcpClient("127.0.0.1", recorder.Rtsp.Port) { ReceiveBufferSize = 1 << 20 };
        stream = client.GetStream();
        Send(stream, recorder, "DESCRIBE", 1);
        Send(stream, recorder, "SETUP", 2, "Transport: RTP/AVP/TCP;unicast;interleaved=0-1\r\n", "/trackID=0");
        Send(stream, recorder, "PLAY", 3);
        var playback = Assert.Single(recorder.Rtsp.Playbacks);
        Assert.True(Wait.Until(() => playback.FramesSent > 30, TimeSpan.FromSeconds(5)), playback.ToString());
        Assert.True(playback.Fast);
        return playback;
    }

    /// <summary>Manda una richiesta; prima del PLAY legge anche la risposta (dopo arrivano i dati e la si salta).</summary>
    private static void Send(NetworkStream stream, FakeRecorder recorder, string method, int cseq, string extra = "", string suffix = "")
    {
        var auth = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{recorder.UserName}:{recorder.Password}"));
        var session = recorder.Rtsp.Playbacks.Count > 0 ? "Session: x\r\n" : "";
        var text = $"{method} rtsp://127.0.0.1:{recorder.Rtsp.Port}{Path}{suffix} RTSP/1.0\r\nCSeq: {cseq}\r\nAuthorization: Basic {auth}\r\n{session}{extra}\r\n";
        stream.Write(Encoding.ASCII.GetBytes(text));
        if (method is "DESCRIBE" or "SETUP") ReadResponse(stream);
    }

    private static void ReadResponse(NetworkStream stream)
    {
        var head = new List<byte>();
        var one = new byte[1];
        while (!(head.Count >= 4 && head[^4] == 13 && head[^3] == 10 && head[^2] == 13 && head[^1] == 10))
        {
            if (stream.Read(one, 0, 1) == 0) throw new IOException("collegamento chiuso");
            head.Add(one[0]);
        }
        var text = Encoding.ASCII.GetString([.. head]);
        Assert.StartsWith("RTSP/1.0 200", text, StringComparison.Ordinal);
        var length = text.Split("\r\n").FirstOrDefault(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
        if (length != null) stream.ReadExactly(new byte[int.Parse(length["Content-Length:".Length..].Trim(), System.Globalization.CultureInfo.InvariantCulture)]);
    }
}
