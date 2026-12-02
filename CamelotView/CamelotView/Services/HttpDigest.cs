using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CamelotView.Services;

/// <summary>
/// L'autenticazione HTTP Digest (RFC 2617, MD5) che l'interfaccia web del registratore chiede a
/// ogni richiesta: legge la sfida del dispositivo e costruisce l'intestazione di risposta. Solo
/// calcolo, niente rete.
/// </summary>
public sealed class HttpDigest
{
    private string? _realm;
    private string? _nonce;
    private string? _qop;
    private string? _opaque;
    private int _nonceCount;

    /// <summary>Vero quando il dispositivo ha già mandato la sua sfida e si può rispondere.</summary>
    public bool HasChallenge => _realm != null && _nonce != null;

    /// <summary>Legge la sfida dall'intestazione <c>WWW-Authenticate</c> del dispositivo.</summary>
    public void ReadChallenge(string wwwAuthenticate)
    {
        var realm = Regex.Match(wwwAuthenticate, @"realm=""([^""]+)""");
        var nonce = Regex.Match(wwwAuthenticate, @"nonce=""([^""]+)""");
        var qop = Regex.Match(wwwAuthenticate, @"qop=""([^""]+)""");
        var opaque = Regex.Match(wwwAuthenticate, @"opaque=""([^""]+)""");

        if (realm.Success) _realm = realm.Groups[1].Value;
        if (nonce.Success) _nonce = nonce.Groups[1].Value;
        if (qop.Success) _qop = qop.Groups[1].Value.Split(',')[0];   // la prima forma offerta
        if (opaque.Success) _opaque = opaque.Groups[1].Value;

        _nonceCount = 0;
    }

    /// <summary>
    /// L'intestazione <c>Authorization</c> per una richiesta; vuota se la sfida non è ancora arrivata.
    /// </summary>
    /// <param name="clientNonce">Il numero casuale del client; di norma generato qui, fissato solo nei test.</param>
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
        Justification = "MD5 è imposto dall'autenticazione HTTP Digest del registratore (RFC 2617), non è una scelta del programma")]
    private static string Md5(string input) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(input)));
}
