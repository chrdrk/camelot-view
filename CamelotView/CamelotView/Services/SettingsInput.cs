using System.Globalization;

namespace CamelotView.Services;

/// <summary>
/// Tolerant reading of the Settings fields: an invalid number is not an error on screen,
/// the caller keeps the previous value (or uses the default one). Only text, without interface.
/// </summary>
public static class SettingsInput
{
    /// <summary>An integer written without separators, surrounding spaces allowed.</summary>
    public static bool TryParseInt(string? text, out int value) =>
        int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    /// <summary>A TCP port: from 1 to 65535.</summary>
    public static bool TryParsePort(string? text, out int port)
    {
        if (TryParseInt(text, out port) && port >= 1 && port <= 65535)
            return true;
        port = 0;
        return false;
    }

    /// <summary>The "Number of channels": from 1 to 64.</summary>
    public static bool TryParseChannelCount(string? text, out int count)
    {
        if (TryParseInt(text, out count) && count >= 1 && count <= 64)
            return true;
        count = 0;
        return false;
    }

    /// <summary>The "Direct IP" of a camera: empty (= via NVR) or an IP address or host name, without port or scheme.</summary>
    public static bool IsValidDirectAddress(string? text)
    {
        var address = text?.Trim() ?? string.Empty;
        return address.Length == 0 || Uri.CheckHostName(address) != UriHostNameType.Unknown;
    }
}
