using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>
/// The program started with <c>--lang en</c> shows its interface in English: window title,
/// navigation, the Settings tabs and the language selector, the titles of the Layouts and Device
/// pages. The other UI tests run in Italian (the driver adds <c>--lang it</c> when a test does not
/// pass its own); this one only checks that the other language is really applied at startup.
/// </summary>
public sealed class EnglishInterfaceTests(ITestOutputHelper output)
{
    private static void Show(AppSession app, string navId, string controlOfTheView)
    {
        app.Find(navId).Select();
        Wait.For(() => app.IsShown(controlOfTheView), TimeSpan.FromSeconds(10), () => $"after {navId} the control «{controlOfTheView}» is not on screen");
        app.Note($"view {navId}");
    }

    [UiFact]
    public void With_lang_en_the_interface_is_in_English()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder), "--lang", "en");
        var window = app.WaitForMainWindow();
        Assert.Equal("Camelot View 101", window.Current.Name);
        app.WaitForStreams(4);

        string[] navigation = ["NavLive", "NavLayouts", "NavRecordings", "NavDevice", "NavSettings"];
        Assert.Equal(["Live", "Layouts", "Recordings", "Device", "Settings"], navigation.Select(id => app.Find(id).Name()));

        Show(app, "NavSettings", "SaveButton");
        string[] tabs = ["NvrTab", "CamerasTab", "MotionTab", "StartupTab", "AdvancedTab"];
        Assert.Equal(["NVR", "Cameras", "Motion detection", "Startup and exit", "Advanced"], tabs.Select(id => app.Find(id).Name()));
        app.Find("StartupTab").Select();
        Wait.For(() => app.IsShown("LanguageCombo"), TimeSpan.FromSeconds(5), () => "the language selector is not on screen");
        var language = app.Find("LanguageCombo");
        Assert.Equal("Interface language", language.Name());
        Assert.Equal("Same as Windows", language.SelectedText());
        Assert.Equal(["Same as Windows", "English", "Italiano"], language.ComboItems());
        // Leaves Settings without saving: the configuration file stays as it was
        app.Find("CancelButton").Invoke();
        Wait.For(() => app.IsShown("LayoutGridButton"), TimeSpan.FromSeconds(10), () => "«Cancel» did not go back to the live view");
        app.WaitForStreams(4);

        Show(app, "NavLayouts", "NewLayoutButton");
        Assert.Equal("Layouts", app.Text("LayoutsPageTitle"));

        Show(app, "NavDevice", "GlobalStatusText");
        Assert.Equal("Device", app.Text("DevicePageTitle"));
        Wait.For(() => app.Text("GlobalStatusText").StartsWith("Updated at ", StringComparison.Ordinal), TimeSpan.FromSeconds(20),
            () => $"Device page: «{app.Text("GlobalStatusText")}»");

        Show(app, "NavLive", "LayoutGridButton");
        app.WaitForStreams(4);
        app.CloseAndVerify();
    }
}
