using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// The Device page without an interface: the model with the real session towards a fake
/// recorder (<see cref="FakeNvrWeb"/>). The tests run on a single thread, as
/// on the interface (<see cref="UiThread"/>).
/// </summary>
public class DeviceViewModelTests
{
    /// <summary>A stopped clock: "Updated at 12:00:00".</summary>
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2025, 1, 2, 12, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override long GetTimestamp() => 0;
    }

    private static readonly string[] VisitCalls =
    [
        "frmUserLogin", "GetFactoryInfo", "frmDevicePara",
        "frmNetWorkCap", "frmNetSetting_multi", "frmNetDDNSPara", "frmEmailSetting",
        "frmDeviceTimeCtrl", "frmNetNtpPara", "frmGetTimeZoneCap", "frmDDSTPara",
        "frmUserManage", "frmGetHDInfo", "frmGetPreviewInfo", "frmNetDevCFG", "frmUserOnline",
        "frmVideoPlanPara", "frmVideoPlanPara", "frmMotionDetPara", "frmMotionDetPara",
    ];

    private static DeviceViewModel Model(FakeNvrWeb recorder) => new(recorder.Open, new FixedClock());

    /// <summary>Enters the view and returns the load that started.</summary>
    private static Task Visit(DeviceViewModel model, string ip = "192.0.2.10")
    {
        model.Activate(FakeNvrWeb.Config(ip));
        return model.RefreshCommand.ExecutionTask ?? Task.CompletedTask;
    }

    private static StatusLine[] Cards(DeviceViewModel m) =>
        [m.DeviceStatus, m.NetworkStatus, m.DisksStatus, m.ChannelsStatus, m.PlansStatus, m.MotionStatus, m.UsersStatus, m.SessionsStatus];

    [Fact]
    public void A_visit_reads_the_cards_in_page_order_with_a_single_login() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        using var model = Model(recorder);

        await Visit(model);

        Assert.Equal(VisitCalls, recorder.Calls);
        Assert.Equal(1, recorder.SessionsOpened);
        Assert.False(model.IsLoading);
        Assert.True(model.RefreshCommand.CanExecute(null));
        Assert.StartsWith("Updated at 12:00:00 (", model.GlobalStatus.Text, StringComparison.Ordinal);
        Assert.All(Cards(model), s => Assert.False(s.IsError));

        Assert.Equal("", model.DeviceStatus.Text);
        Assert.Contains(model.DeviceRows, r => r.Label == "Address" && r.Value == "192.0.2.10:80");
        Assert.Equal("", model.NetworkStatus.Text);
        Assert.Contains(model.NetworkRows, r => r.Label == "Gateway" && r.Value == "192.0.2.1");
        Assert.Equal("Accounts: 2", model.UsersStatus.Text);
        Assert.Equal(["Administrator", "Normal user"], model.UserRows.Select(u => u.Role));
        Assert.StartsWith("1 disk(s) in 2 bays — ", model.DisksStatus.Text, StringComparison.Ordinal);
        Assert.Equal(["Disk 1", "Disk 2"], model.DiskRows.Select(d => d.Title));
        Assert.Equal((1024L, 1024L), (model.DiskRows[0].UsedMb, model.DiskRows[0].FreeMb));
        Assert.Equal("no disk in the slot", model.DiskRows[1].Detail);

        Assert.Equal("2 cameras on 4 channels", model.ChannelsStatus.Text);
        var first = model.ChannelRows[0];
        Assert.Equal((1, "Ingresso", "192.0.2.11", "554", "I8H", "—"), (first.Channel, first.Name, first.Ip, first.Port, first.Protocol, first.Mac));
        Assert.Equal(("—", "ONVIF"), (model.ChannelRows[1].Port, model.ChannelRows[1].Protocol));

        Assert.Equal("3 sessions from 2 origins", model.SessionsStatus.Text);
        Assert.Equal(("192.0.2.50", 2, "2025-01-02 11:30:00"), (model.SessionRows[0].Origin, model.SessionRows[0].Count, model.SessionRows[0].LastLogin));
        Assert.Equal("Local (at the NVR)", model.SessionRows[1].Origin);

        Assert.Equal("2 channels", model.PlansStatus.Text);
        Assert.Equal(("Scheduled", "Mon–Sun 00:00–23:59", "5 s / 30 s"), (model.PlanRows[0].Mode, model.PlanRows[0].Schedule, model.PlanRows[0].PrePost));
        Assert.Equal("2 channels", model.MotionStatus.Text);
        Assert.Equal(("enabled", "4"), (model.MotionRows[0].Enabled, model.MotionRows[0].Sensitivity));
    });

    [Fact]
    public void Refresh_reads_everything_again_with_the_same_session_without_duplicate_rows() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        using var model = Model(recorder);
        await Visit(model);

        await model.RefreshCommand.ExecuteAsync(null);

        Assert.Single(recorder.Calls, c => c == "frmUserLogin");
        Assert.Equal(1, recorder.SessionsOpened);
        Assert.Equal(0, recorder.SessionsClosed);
        Assert.Equal(2, recorder.Calls.Count(c => c == "frmGetHDInfo"));
        Assert.Equal((2, 2, 2, 2), (model.ChannelRows.Count, model.DiskRows.Count, model.UserRows.Count, model.PlanRows.Count));
    });

    [Fact]
    public void On_leaving_the_session_is_released_and_the_next_visit_logs_in_again() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        using var model = Model(recorder);
        await Visit(model);

        model.Deactivate();
        Assert.Equal(1, recorder.SessionsClosed);

        await Visit(model);
        Assert.Equal(2, recorder.SessionsOpened);
        Assert.Equal(2, recorder.Calls.Count(c => c == "frmUserLogin"));
        Assert.Equal(2, model.ChannelRows.Count);
    });

    [Fact]
    public void Without_a_configured_recorder_no_connection_is_opened() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        using var model = Model(recorder);

        await Visit(model, ip: "");

        Assert.Equal(0, recorder.SessionsOpened);
        Assert.Empty(recorder.Calls);
        Assert.All(Cards(model), s => Assert.Equal(("NVR not configured", true), (s.Text, s.IsError)));
        Assert.Equal(("NVR not configured: open Settings", true), (model.GlobalStatus.Text, model.GlobalStatus.IsError));
        Assert.False(model.IsLoading);
    });

    [Fact]
    public void With_a_failed_login_all_cards_are_unavailable_and_the_reason_is_on_top() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        recorder.Answer("frmUserLogin", null);      // like the recorders without this interface
        using var model = Model(recorder);

        await Visit(model);

        Assert.Equal(["frmUserLogin"], recorder.Calls);
        Assert.All(Cards(model), s => Assert.Equal(("Not available", true), (s.Text, s.IsError)));
        Assert.True(model.GlobalStatus.IsError);
        Assert.Contains("does not have the web interface", model.GlobalStatus.Text, StringComparison.Ordinal);
        Assert.False(model.IsLoading);
        Assert.True(model.RefreshCommand.CanExecute(null));
    });

    [Fact]
    public void During_the_load_Refresh_is_disabled_and_the_cards_say_what_they_read() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        var disks = recorder.HoldNext("frmGetHDInfo");
        using var model = Model(recorder);

        var load = Visit(model);
        await disks.Reached.Task;

        Assert.True(model.IsLoading);
        Assert.False(model.RefreshCommand.CanExecute(null));
        Assert.Equal("Accounts: 2", model.UsersStatus.Text);            // the cards already read
        Assert.Equal("Loading…", model.DisksStatus.Text);         // and the missing ones
        Assert.Equal("Reading from 192.0.2.10…", model.GlobalStatus.Text);

        var motion = recorder.HoldNext("frmMotionDetPara");
        disks.Release.SetResult();
        await motion.Reached.Task;
        Assert.Equal("2 channels", model.PlansStatus.Text);
        Assert.Equal("Channel 1 of 2…", model.MotionStatus.Text);

        motion.Release.SetResult();
        await load;
        Assert.True(model.RefreshCommand.CanExecute(null));
    });

    [Fact]
    public void Leaving_during_the_load_writes_nothing_more() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        var disks = recorder.HoldNext("frmGetHDInfo");
        using var model = Model(recorder);
        var load = Visit(model);
        await disks.Reached.Task;

        model.Deactivate();
        await load;

        Assert.Equal("frmGetHDInfo", recorder.Calls[^1]);              // no call afterwards
        Assert.Equal(1, recorder.SessionsClosed);
        Assert.Empty(model.DiskRows);
        Assert.Equal("Loading…", model.DisksStatus.Text);
        Assert.False(model.DisksStatus.IsError);
        Assert.Equal("Reading from 192.0.2.10…", model.GlobalStatus.Text);
        Assert.False(model.IsLoading);
        Assert.True(model.RefreshCommand.CanExecute(null));
    });

    [Fact]
    public void A_superseded_load_does_not_reenable_Refresh_and_does_not_overwrite_the_new_one() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        // The first visit hangs on a request that does not notice the exit
        var oldDisks = recorder.HoldNext("frmGetHDInfo", honorCancellation: false);
        using var model = Model(recorder);
        var oldLoad = Visit(model);
        await oldDisks.Reached.Task;
        model.Deactivate();

        var newDisks = recorder.HoldNext("frmGetHDInfo");
        var newLoad = Visit(model);
        await newDisks.Reached.Task;

        // Now the old request answers, and the old load ends while the new one is halfway
        oldDisks.Release.SetResult();
        await oldLoad;

        Assert.Equal(["frmGetHDInfo"], recorder.CallsOf(1).SkipWhile(c => c != "frmGetHDInfo"));
        Assert.True(model.IsLoading);
        Assert.False(model.RefreshCommand.CanExecute(null));
        Assert.Empty(model.DiskRows);
        Assert.Equal("Loading…", model.DisksStatus.Text);
        Assert.Equal("Reading from 192.0.2.10…", model.GlobalStatus.Text);

        newDisks.Release.SetResult();
        await newLoad;
        Assert.Equal(2, model.DiskRows.Count);
        Assert.False(model.IsLoading);
        Assert.StartsWith("Updated at", model.GlobalStatus.Text, StringComparison.Ordinal);
    });

    [Fact]
    public void A_status_in_error_goes_back_to_normal_after_a_successful_refresh() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        recorder.Answer("frmUserManage", """{"Result":-1}""");
        using var model = Model(recorder);
        await Visit(model);
        Assert.Equal(("User list not available", true), (model.UsersStatus.Text, model.UsersStatus.IsError));

        recorder.Answer("frmUserManage", """{"Result":0,"Data":{"UserInfoList":[{"UserName":"admin","Priority":0}]}}""");
        await model.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(("Accounts: 1", false), (model.UsersStatus.Text, model.UsersStatus.IsError));
    });

    [Fact]
    public void An_answer_of_unexpected_shape_stops_the_load_with_the_error_on_top() => UiThread.Run(async () =>
    {
        var recorder = new FakeNvrWeb();
        recorder.Answer("frmUserOnline", """{"Result":0,"Data":{"LoginUserInfoList":[{"UserName":5}]}}""");
        using var model = Model(recorder);

        await Visit(model);

        Assert.True(model.GlobalStatus.IsError);
        Assert.StartsWith("Error: ", model.GlobalStatus.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("frmVideoPlanPara", recorder.Calls);
        Assert.False(model.IsLoading);
        Assert.True(model.RefreshCommand.CanExecute(null));
    });
}
