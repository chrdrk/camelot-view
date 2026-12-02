using System.Globalization;
using System.IO;
using System.Text;

namespace CamelotView.UiTests.Fakes;

/// <summary>Reading of RTSP and HTTP requests, which have the same shape: line, headers, body.</summary>
internal static class TextProtocol
{
    private const int MaxHeaderBytes = 32768;

    /// <summary>
    /// The header lines of a request, or null if the connection closed. With
    /// <paramref name="skipInterleaved"/> it skips the interleaved RTP/RTCP packets ("$", channel,
    /// length) that an RTSP client sends on the same connection (LibVLC's RTCP reports).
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
            if (bytes.Count > MaxHeaderBytes) throw new IOException("request too long");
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

    /// <summary>The headers (after the first line), with case-insensitive names.</summary>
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

    /// <summary>The body declared with Content-Length (empty if there is none).</summary>
    public static async Task<string> ReadBodyAsync(Stream stream, Dictionary<string, string> headers, CancellationToken token)
    {
        if (!headers.TryGetValue("content-length", out var cl) || !int.TryParse(cl, CultureInfo.InvariantCulture, out var length) || length <= 0)
            return string.Empty;
        var buffer = new byte[length];
        await stream.ReadExactlyAsync(buffer, token);
        return Encoding.UTF8.GetString(buffer);
    }
}
