using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>The first-run wizard: the configuration file does not exist yet.</summary>
public sealed class FirstRunTests(ITestOutputHelper output)
{
    private const string WizardTitle = "Welcome to Camelot View 101";

    private static void WaitForWizard(AppSession app)
    {
        Wait.For(() => app.TopWindows().Any(w => w.Current.Name == WizardTitle), TimeSpan.FromSeconds(20), () => "the first-run wizard did not appear");
        app.Find("IpBox");
    }

    [UiFact]
    public void Set_up_later_leads_to_the_prompt_without_opening_connections()
    {
        using var app = AppSession.Start(output, recorder: null, config: null);
        WaitForWizard(app);
        Assert.Equal("", app.Text("IpBox"));
        Assert.Equal("admin", app.Text("UserBox"));
        Assert.Equal("4", app.Text("CameraCountBox"));

        app.Find("SkipButton").Invoke();
        app.WaitForMainWindow();
        Wait.For(() => app.IsShown("OpenSettingsButton"), TimeSpan.FromSeconds(10), () => "the «No recorder configured» prompt did not appear");
        Assert.Equal("No device configured", app.Text("ConnectionInfo"));
        Assert.Empty(app.TileNames());

        // A few seconds later: still no stream open
        Thread.Sleep(3000);
        Assert.Empty(app.Log.Matching(new Regex(@"StartStream CH\d+ \(")));
        Assert.Empty(app.Log.Matching(new Regex("metadata session active")));

        // "Open Settings" leads to the Settings, with the address empty
        app.Find("OpenSettingsButton").Invoke();
        Wait.For(() => app.IsShown("NvrIpBox"), TimeSpan.FromSeconds(10), () => "«Open Settings» did not open the Settings");
        Assert.Equal("", app.Text("NvrIpBox"));

        app.CloseAndVerify();
        Assert.True(File.Exists(app.ConfigPath));
        Assert.Equal("", TestConfig.Read(app.ConfigPath)["nvr"]?["ip"]?.GetValue<string>());
    }

    [UiFact]
    public void Empty_address_refused_then_connection_test_and_save()
    {
        using var recorder = new FakeRecorder(new FakeRecorderModel(
        [
            new FakeChannel(1, "Ingresso", FakeRecorderModel.DocumentationAddress(11)),
            new FakeChannel(2, "Cortile", FakeRecorderModel.DocumentationAddress(12)),
            new FakeChannel(3, "", null),
            new FakeChannel(4, "Garage", FakeRecorderModel.DocumentationAddress(14)),
            new FakeChannel(5, "", null),
        ]));
        using var app = AppSession.Start(output, recorder, config: null);
        WaitForWizard(app);

        // Without an address nothing is saved
        app.Find("StartButton").Invoke();
        var message = app.AnswerMessageBox("2", "1");
        app.Note($"message: {message}");
        Assert.Contains("Enter the IP address", message, StringComparison.Ordinal);
        Assert.NotNull(app.TryFind("IpBox"));

        // Test without an address: it says so and connects to nobody
        app.Find("TestButton").Invoke();
        Wait.For(() => app.Text("TestResultText") == "Enter an IP address", TimeSpan.FromSeconds(5), () => $"outcome: «{app.Text("TestResultText")}»");

        app.Note("test without address refused");
        app.Find("IpBox").SetValue("127.0.0.1");
        app.Find("RtspPortBox").SetValue(recorder.Rtsp.Port.ToString(CultureInfo.InvariantCulture));
        app.Find("HttpPortBox").SetValue(recorder.Web.Port.ToString(CultureInfo.InvariantCulture));
        app.Find("UserBox").SetValue(recorder.UserName);
        app.Note("fields written");
        app.Find("PasswordBox").SetValue(recorder.Password);
        app.Note("password written");

        app.Find("TestButton").Invoke();
        Wait.For(() => app.Text("TestResultText").Contains(" video: ", StringComparison.Ordinal), TimeSpan.FromSeconds(30),
            () => $"outcome: «{app.Text("TestResultText")}»");
        var result = app.Text("TestResultText");
        app.Note($"connection test: {result}");
        Assert.StartsWith("Connected", result, StringComparison.Ordinal);
        Assert.Contains("3 channels will be configured (of 5)", result, StringComparison.Ordinal);
        Assert.Contains("the main stream responds (H264) and so does the sub stream", result, StringComparison.Ordinal);
        Assert.Equal("3", app.Text("CameraCountBox"));

        app.Find("StartButton").Invoke();
        app.WaitForMainWindow();
        app.WaitForStreams(3);
        Assert.Equal(["Cortile", "Garage", "Ingresso"], app.TileNames());

        var saved = TestConfig.Read(app.ConfigPath);
        Assert.Equal("127.0.0.1", saved["nvr"]?["ip"]?.GetValue<string>());
        Assert.Equal(recorder.Rtsp.Port, saved["nvr"]?["port"]?.GetValue<int>());
        Assert.Equal(recorder.Web.Port, saved["nvr"]?["httpPort"]?.GetValue<int>());
        Assert.Equal("", saved["nvr"]?["password"]?.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(saved["nvr"]?["passwordProtected"]?.GetValue<string>()));
        Assert.Equal([1, 2, 4], saved["cameras"]!.AsArray().Select(c => c!["channel"]!.GetValue<int>()));
        Assert.Equal(1, recorder.Web.Logins);

        app.CloseAndVerify();
    }
}
