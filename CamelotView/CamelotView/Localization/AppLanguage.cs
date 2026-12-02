using System.Globalization;

namespace CamelotView.Localization;

/// <summary>
/// The interface language: English (the neutral language, in the main assembly) or Italian
/// (satellite assembly). By default it follows the Windows display language; the configuration
/// (<c>language</c>) and the command line (<c>--lang</c>) can force one. It is applied once at
/// startup, before any text is produced, and takes effect at the next start: the views read
/// their texts once.
/// </summary>
public static class AppLanguage
{
    /// <summary>The languages the interface has, as written in the configuration and after <c>--lang</c>.</summary>
    public static IReadOnlyList<string> Supported { get; } = ["en", "it"];

    /// <summary>The setting value that follows Windows (as do null, empty and any unknown value).</summary>
    public const string Auto = "auto";

    /// <summary>
    /// A setting value as a supported language code (<c>"en"</c>, <c>"it"</c>), or null to follow
    /// Windows. Case and surrounding spaces do not matter; what comes from the configuration file
    /// or the command line is not trusted, so anything unknown counts as "follow Windows".
    /// </summary>
    public static string? Normalize(string? value)
    {
        var trimmed = value?.Trim();
        return Supported.FirstOrDefault(code => string.Equals(code, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The language to use, without touching the process: the command line wins whenever it has
    /// a value (<c>--lang auto</c> follows Windows even if the configuration names a language),
    /// otherwise the configured value. Null = follow Windows.
    /// </summary>
    public static string? Decide(string? commandLine, string? configured) =>
        commandLine != null ? Normalize(commandLine) : Normalize(configured);

    /// <summary>
    /// Makes <paramref name="language"/> (a result of <see cref="Decide"/>) the interface language
    /// of every thread: the default for new threads and the current thread. Dates and numbers
    /// (<see cref="CultureInfo.CurrentCulture"/>) stay as Windows has them. Null leaves the
    /// Windows display language. Call it once at startup, on the interface thread, before any
    /// text is read.
    /// </summary>
    public static void Apply(string? language)
    {
        if (Normalize(language) is not string code)
            return;
        var culture = CultureInfo.GetCultureInfo(code);
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }
}
