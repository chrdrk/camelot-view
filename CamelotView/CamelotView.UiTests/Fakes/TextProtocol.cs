using System.Globalization;
using System.IO;
using System.Text;

namespace CamelotView.UiTests.Fakes;

/// <summary>La lettura delle richieste di RTSP e HTTP, che hanno la stessa forma: riga, intestazioni, corpo.</summary>
internal static class TextProtocol
{
    private const int MaxHeaderBytes = 32768;

    /// <summary>
    /// Le righe di intestazione di una richiesta, o null se il collegamento si è chiuso. Con
    /// <paramref name="skipInterleaved"/> salta i pacchetti RTP/RTCP interleaved («$», canale,
    /// lunghezza) che un client RTSP manda sullo stesso collegamento (i rapporti RTCP di LibVLC).
    /// </summary>
    public static async Task<string[]?> ReadHeadAsync(Stream stream, bool skipInterleaved, CancellationToken token)
    {
        var one = new byte[1];
        var bytes = new List<byte>(1024);
        while (!EndsWithBlankLine(bytes))
        {
            if (await stream.ReadAsync(one, token) == 0) return null;
            if (skipInterleaved && bytes.Count == 0 && one[0] == (byte)'$')
            {
                await SkipInterleavedAsync(stream, token);
                continue;
            }
            bytes.Add(one[0]);
            if (bytes.Count > MaxHeaderBytes) throw new IOException("richiesta troppo lunga");
        }
        return Encoding.ASCII.GetString([.. bytes]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
    }

    private static bool EndsWithBlankLine(List<byte> b)
    {
        int n = b.Count;
        return n >= 4 && b[n - 4] == 13 && b[n - 3] == 10 && b[n - 2] == 13 && b[n - 1] == 10;
    }

    private static async Task SkipInterleavedAsync(Stream stream, CancellationToken token)
    {
        var head = new byte[3];
        await stream.ReadExactlyAsync(head, token);
        await stream.ReadExactlyAsync(new byte[(head[1] << 8) | head[2]], token);
    }

    /// <summary>Le intestazioni (dopo la prima riga), con i nomi senza distinzione fra maiuscole e minuscole.</summary>
    public static Dictionary<string, string> Headers(string[] lines)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            int c = line.IndexOf(':', StringComparison.Ordinal);
            if (c > 0) headers[line[..c].Trim()] = line[(c + 1)..].Trim();
        }
        return headers;
    }

    /// <summary>Il corpo dichiarato con Content-Length (vuoto se non c'è).</summary>
    public static async Task<string> ReadBodyAsync(Stream stream, Dictionary<string, string> headers, CancellationToken token)
    {
        if (!headers.TryGetValue("content-length", out var cl) || !int.TryParse(cl, CultureInfo.InvariantCulture, out var length) || length <= 0)
            return string.Empty;
        var buffer = new byte[length];
        await stream.ReadExactlyAsync(buffer, token);
        return Encoding.UTF8.GetString(buffer);
    }
}
