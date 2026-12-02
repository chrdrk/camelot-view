using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace CamelotView.Tests;

/// <summary>
/// The tests assert the Italian texts of the interface: that is what proves the localization
/// keeps the Italian interface as it was. The interface language is pinned to Italian for the
/// whole test process, whatever the Windows language of the PC that runs them. The default
/// covers every thread that does not set its own (the pool, <see cref="UiThread.RunSta"/>, the
/// xUnit workers); <c>LocalizationTests</c> switches language only on its own thread and puts
/// it back. Dates and numbers (<see cref="CultureInfo.CurrentCulture"/>) are not touched.
/// </summary>
internal static class TestCulture
{
    public static CultureInfo Italian { get; } = CultureInfo.GetCultureInfo("it");

    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries",
        Justification = "Test assembly, never used as a library: the language has to be pinned before any test reads a text")]
    public static void PinItalian()
    {
        CultureInfo.DefaultThreadCurrentUICulture = Italian;
        CultureInfo.CurrentUICulture = Italian;
    }
}
