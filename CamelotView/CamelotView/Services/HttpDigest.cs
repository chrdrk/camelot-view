using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CamelotView.Services;

/// <summary>
/// The HTTP Digest authentication (RFC 2617, MD5) that the recorder's web interface requires on
/// every request: it reads the device's challenge and builds the response header. Computation
/// only, no network.
/// </summary>
public sealed class HttpDigest
{
    private string? _realm;
    private string? _nonce;
    private string? _qop;
    private string? _opaque;
    private int _nonceCount;

    /// <summary>True when the device has already sent its challenge and an answer can be given.</summary>
    public bool HasChallenge => _realm != null && _nonce != null;

    /// <summary>Reads the challenge from the device's <c>WWW-Authenticate</c> header.</summary>
    public void ReadChallenge(string wwwAuthenticate)
    {
        var realm = Regex.Match(wwwAuthenticate, @"realm=""([^""]+)""");
        var nonce = Regex.Match(wwwAuthenticate, @"nonce=""([^""]+)""");
        var qop = Regex.Match(wwwAuthenticate, @"qop=""([^""]+)""");
        var opaque = Regex.Match(wwwAuthenticate, @"opaque=""([^""]+)""");

        if (realm.Success) _realm = realm.Groups[1].Value;
        if (nonce.Success) _nonce = nonce.Groups[1].Value;
        if (qop.Success) _qop = qop.Groups[1].Value.Split(',')[0];   // the first form offered
        if (opaque.Success) _opaque = opaque.Groups[1].Value;

        _nonceCount = 0;
    }

    /// <summary>
    /// The <c>Authorization</c> header for a request; empty if the challenge has not arrived yet.
    /// </summary>
    /// <param name="clientNonce">The client's random number; normally generated here, fixed only in tests.</param>
    public string BuildHeader(string username, string password, string method, string uri, string? clientNonce = null)
    {
        if (!HasChallenge) return string.Empty;

        _nonceCount++;
        var nc = _nonceCount.ToString("x8", CultureInfo.InvariantCulture);
        var cnonce = clientNonce ?? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        bool withQop = !string.IsNullOrEmpty(_qop);

        var ha1 = Md5($"{username}:{_realm}:{password}");
        var ha2 = Md5($"{method}:{uri}");
        var response = withQop
            ? Md5($"{ha1}:{_nonce}:{nc}:{cnonce}:{_qop}:{ha2}")
            : Md5($"{ha1}:{_nonce}:{ha2}");

        var header = new StringBuilder($"Digest username=\"{username}\",realm=\"{_realm}\",nonce=\"{_nonce}\",uri=\"{uri}\"");
        if (withQop) header.Append(CultureInfo.InvariantCulture, $",cnonce=\"{cnonce}\",nc={nc},qop={_qop}");
        header.Append(CultureInfo.InvariantCulture, $",response=\"{response}\"");
        if (!string.IsNullOrEmpty(_opaque)) header.Append(CultureInfo.InvariantCulture, $",opaque=\"{_opaque}\"");
        header.Append(",algorithm=MD5");
        return header.ToString();
    }

    [SuppressMessage("Security", "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "MD5 is imposed by the recorder's HTTP Digest authentication (RFC 2617), it is not the program's choice")]
    private static string Md5(string input) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(input)));
}
