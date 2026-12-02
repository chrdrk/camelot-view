using System.Text.RegularExpressions;
using System.Windows.Automation;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>The Device page against the recorder's fake web interface.</summary>
public sealed class DeviceViewTests(ITestOutputHelper output)
{
    private static FakeRecorder FiveChannelsThreeCameras() => new(new FakeRecorderModel(
    [
        new FakeChannel(1, "Ingresso", FakeRecorderModel.DocumentationAddress(11)),
        new FakeChannel(2, "Cortile", FakeRecorderModel.DocumentationAddress(12)),
        new FakeChannel(3, "", null),
        new FakeChannel(4, "Garage", FakeRecorderModel.DocumentationAddress(14)),
        new FakeChannel(5, "", null),
    ]));

    private static void OpenDevicePage(AppSession app)
    {
        app.Find("NavDevice").Select();
        Wait.For(() => app.IsShown("GlobalStatusText"), TimeSpan.FromSeconds(10), () => "the Device page did not appear");
    }

    private static string WaitForGlobalStatus(AppSession app, Func<string, bool> done)
    {
        Wait.For(() => done(app.Text("GlobalStatusText")), TimeSpan.FromSeconds(30), () => $"overall status: «{app.Text("GlobalStatusText")}»");
        var status = app.Text("GlobalStatusText");
        app.Note($"overall status: {status}");
        return status;
    }

    private static int Rows(AppSession app, string gridId) =>
        ((GridPattern)app.Find(gridId).GetCurrentPattern(GridPattern.Pattern)).Current.RowCount;

    [UiFact]
    public void The_page_reads_all_the_tabs_with_a_single_login_and_Refresh_reuses_it()
    {
        using var recorder = FiveChannelsThreeCameras();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(3);
        OpenDevicePage(app);

        WaitForGlobalStatus(app, s => s.StartsWith("Updated at", StringComparison.Ordinal));
        Assert.Equal("3 cameras on 5 channels", app.Text("ChannelsStatusText"));
        Assert.Equal("Accounts: 2", app.Text("UsersStatusText"));
        Assert.Equal("1 sessions from 1 origins", app.Text("SessionsStatusText"));
        Assert.Equal("", app.Text("DeviceStatusText"));
        // In the channel table only those with a camera
        Assert.Equal(3, Rows(app, "ChannelsGrid"));
        Assert.Equal(3, Rows(app, "PlansGrid"));
        Assert.Equal(3, Rows(app, "MotionGrid"));
        Assert.Equal(2, Rows(app, "UsersGrid"));
        Assert.Equal(1, Rows(app, "SessionsGrid"));

        var page = app.MainWindow!;
        foreach (var label in new[] { "Firmware version", "Compatibility", "Channels", "IP address", "DNS", "Device time", "NTP" })
            Assert.True(page.FindByName(label) != null, $"Item «{label}» not found in the page");
        Assert.NotNull(page.FindByName("Ingresso"));
        Assert.Equal(1, recorder.Web.Logins);

        // "Refresh" reads everything again with the same session: no extra login on the recorder
        int reads = recorder.Web.Calls.Count(c => c == "GetFactoryInfo");
        int completed = app.Log.Matching(new Regex("Load completed")).Count;
        app.Find("RefreshButton").Invoke();
        Wait.For(() => app.Log.Matching(new Regex("Load completed")).Count > completed, TimeSpan.FromSeconds(30),
            () => $"«Refresh» did not read the page again; status «{app.Text("GlobalStatusText")}»");
        WaitForGlobalStatus(app, s => s.StartsWith("Updated at", StringComparison.Ordinal));
        Assert.True(recorder.Web.Calls.Count(c => c == "GetFactoryInfo") > reads);
        Assert.Equal(1, recorder.Web.Logins);
        Assert.Equal(3, Rows(app, "ChannelsGrid"));

        app.Find("NavLive").Select();
        app.WaitForStreams(3);
        app.CloseAndVerify();
    }

    [UiFact]
    public void A_recorder_without_the_web_interface_is_recognized_and_the_live_view_works()
    {
        using var recorder = new FakeRecorder();
        recorder.Web.Mode = FakeWebMode.NotSupported;
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);
        OpenDevicePage(app);

        var status = WaitForGlobalStatus(app, s => s.Contains("web interface", StringComparison.Ordinal));
        Assert.Contains("does not have the web interface the program knows", status, StringComparison.Ordinal);
        Assert.Equal("Not available", app.Text("ChannelsStatusText"));
        Assert.Equal(0, recorder.Web.Logins);

        app.Find("NavLive").Select();
        app.WaitForStreams(4);
        app.CloseAndVerify();
    }

    [UiFact]
    public void Credentials_refused_by_the_web_interface_are_reported_to_the_user()
    {
        using var recorder = new FakeRecorder();
        using var app = AppSession.Start(output, recorder, TestConfig.For(recorder));
        app.WaitForMainWindow();
        app.WaitForStreams(4);

        // On the recorder the password has changed (the video stays connected with the previous one)
        recorder.Model.Password = "cambiata";
        OpenDevicePage(app);

        var status = WaitForGlobalStatus(app, s => s.Contains("user name or password", StringComparison.Ordinal));
        Assert.Contains("does not accept the user name or password", status, StringComparison.Ordinal);
        Assert.Equal("Not available", app.Text("DeviceStatusText"));
        Assert.Equal(0, recorder.Web.Logins);

        app.CloseAndVerify();
    }
}
