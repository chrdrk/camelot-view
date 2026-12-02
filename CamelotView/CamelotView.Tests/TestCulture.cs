using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace CamelotView.Tests;

/// <summary>
/// The tests assert the texts of the interface in English, the neutral language. Without a pin
/// the interface would follow the display language of the PC that runs the tests, and the same
/// suite would pass on one machine and fail on another: so the interface language is pinned to
/// English for the whole test process. The default covers every thread that does not set its
/// own (the pool, <see cref="UiThread.RunSta"/>, the xUnit workers); the tests about the
/// language itself (<c>LocalizationTests</c>, the <c>…LanguageTests</c>) switch to Italian only
/// on their own thread and put it back. Dates and numbers (<see cref="CultureInfo.CurrentCulture"/>)
/// are not touched.
/// </summary>
internal static class TestCulture
{
    public static CultureInfo English { get; } = CultureInfo.GetCultureInfo("en");

    public static CultureInfo Italian { get; } = CultureInfo.GetCultureInfo("it");

    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries",
        Justification = "Test assembly, never used as a library: the language has to be pinned before any test reads a text")]
    public static void PinEnglish()
    {
        CultureInfo.DefaultThreadCurrentUICulture = English;
        CultureInfo.CurrentUICulture = English;
    }
}
