using System.Globalization;
using System.Resources;

// The texts in the main assembly are the English ones; the other languages are satellite
// assemblies (it\CamelotView.resources.dll). Declared here, not with an MSBuild property.
[assembly: NeutralResourcesLanguage("en")]

namespace CamelotView.Localization;

/// <summary>
/// Reads the texts of the text classes (<see cref="CommonText"/> and the other <c>…Text</c>
/// classes) from their resources, in the interface language
/// (<see cref="CultureInfo.CurrentUICulture"/>, set at startup by <see cref="AppLanguage"/>).
/// </summary>
internal static class TextLookup
{
    /// <summary>
    /// The text with the given key. Never null and never throws: a key that is missing from the
    /// resources gives the key itself, so a mistake shows up on screen instead of closing the
    /// program (<c>LocalizationTests</c> catches it before it gets there).
    /// </summary>
    public static string Get(ResourceManager resources, string key)
    {
        try
        {
            return resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;
        }
        catch (Exception ex) when (ex is MissingManifestResourceException or MissingSatelliteAssemblyException)
        {
            return key;
        }
    }

    /// <summary>
    /// A text with values: <paramref name="format"/> is a composite format string from a text class
    /// (<c>"{0} cameras on {1} channels"</c>), the values are formatted with the Windows
    /// conventions for dates and numbers (<see cref="CultureInfo.CurrentCulture"/>).
    /// </summary>
    public static string Format(string format, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, format, args);
}
