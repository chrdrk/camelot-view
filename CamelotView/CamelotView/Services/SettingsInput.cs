using System.Globalization;

namespace CamelotView.Services;

/// <summary>
/// Lettura tollerante dei campi delle Impostazioni: un numero non valido non è un errore a video,
/// il chiamante tiene il valore di prima (o usa quello di serie). Solo testo, senza interfaccia.
/// </summary>
public static class SettingsInput
{
    /// <summary>Un intero scritto senza separatori, spazi intorno ammessi.</summary>
    public static bool TryParseInt(string? text, out int value) =>
        int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    /// <summary>Una porta TCP: da 1 a 65535.</summary>
    public static bool TryParsePort(string? text, out int port)
    {
        if (TryParseInt(text, out port) && port >= 1 && port <= 65535)
            return true;
        port = 0;
        return false;
    }

    /// <summary>Il «Numero canali»: da 1 a 64.</summary>
    public static bool TryParseChannelCount(string? text, out int count)
    {
        if (TryParseInt(text, out count) && count >= 1 && count <= 64)
            return true;
        count = 0;
        return false;
    }

    /// <summary>L'«IP diretto» di una telecamera: vuoto (= via NVR) oppure un indirizzo IP o nome host, senza porta né schema.</summary>
    public static bool IsValidDirectAddress(string? text)
    {
        var address = text?.Trim() ?? string.Empty;
        return address.Length == 0 || Uri.CheckHostName(address) != UriHostNameType.Unknown;
    }
}
