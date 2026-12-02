using System.Resources;
using System.Runtime.CompilerServices;

namespace CamelotView.Localization;

/// <summary>
/// Texts shared by the whole program: program name, startup and crash messages, the small
/// prompt dialog. English in <c>CommonText.resx</c>, Italian in <c>CommonText.it.resx</c>; the
/// property name is the resource key.
/// </summary>
public static class CommonText
{
    private static readonly ResourceManager Resources = new(typeof(CommonText));

    public static string AppTitle => Get();
    public static string AlreadyRunning => Get();
    public static string ErrorCaption => Get();
    /// <summary>{0} = path of the log file.</summary>
    public static string UnexpectedError => Get();
    public static string Ok => Get();
    public static string Cancel => Get();
    public static string EnterName => Get();

    private static string Get([CallerMemberName] string key = "") => TextLookup.Get(Resources, key);
}
