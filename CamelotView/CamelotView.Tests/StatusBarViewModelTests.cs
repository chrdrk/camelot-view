using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>The status bar of the main window: dot, stream count, motion.</summary>
public class StatusBarViewModelTests
{
    private static AppConfig Config(string nvrIp = "192.0.2.10")
    {
        var config = new AppConfig
        {
            Cameras =
            [
                new CameraConfig { Channel = 1, Name = "Ingresso" },
                new CameraConfig { Channel = 2, Name = "Cortile" },
                new CameraConfig { Channel = 3, Name = "Garage" },
            ]
        };
        config.Nvr.Ip = nvrIp;
        return config;
    }

    [Fact]
    public void Without_cameras_on_screen_the_dot_is_off_and_only_the_source_remains()
    {
        var status = new StatusBarViewModel(Config());

        Assert.Null(status.Refresh([], liveVisible: true));

        Assert.Equal(StreamHealth.Idle, status.Health);
        Assert.Equal("NVR 192.0.2.10", status.ConnectionText);
    }

    [Fact]
    public void All_connected_give_green_and_the_count()
    {
        var status = new StatusBarViewModel(Config());
        status.SetStreamStatus(1, CameraStatus.Connected);
        status.SetStreamStatus(2, CameraStatus.Connected);

        Assert.Null(status.Refresh([1, 2], liveVisible: true));

        Assert.Equal(StreamHealth.AllConnected, status.Health);
        Assert.Equal("NVR 192.0.2.10 · 2/2 stream", status.ConnectionText);
    }

    [Fact]
    public void A_stream_still_connecting_gives_yellow()
    {
        var status = new StatusBarViewModel(Config());
        status.SetStreamStatus(1, CameraStatus.Connected);
        status.SetStreamStatus(2, CameraStatus.Connecting);

        status.Refresh([1, 2, 3], liveVisible: true);       // nothing has arrived yet from 3

        Assert.Equal(StreamHealth.Partial, status.Health);
        Assert.Equal("NVR 192.0.2.10 · 1/3 stream", status.ConnectionText);
    }

    [Fact]
    public void An_error_gives_red_and_the_warning_only_on_the_live_view()
    {
        var status = new StatusBarViewModel(Config());
        status.SetStreamStatus(1, CameraStatus.Error);
        status.SetStreamStatus(2, CameraStatus.Error);
        status.SetStreamStatus(3, CameraStatus.Connected);

        Assert.Equal("2 stream in errore: riconnessione automatica in corso", status.Refresh([1, 2, 3], liveVisible: true));
        Assert.Equal(StreamHealth.Error, status.Health);

        Assert.Null(status.Refresh([1, 2, 3], liveVisible: false));
        Assert.Equal(StreamHealth.Error, status.Health);
    }

    [Fact]
    public void Only_the_channels_on_screen_count_and_a_removed_channel_does_not_remember_its_state()
    {
        var status = new StatusBarViewModel(Config());
        status.SetStreamStatus(1, CameraStatus.Connected);
        status.SetStreamStatus(2, CameraStatus.Error);

        Assert.Null(status.Refresh([1], liveVisible: true));      // 2 is in error but not on screen
        Assert.Equal(StreamHealth.AllConnected, status.Health);

        status.ForgetStream(1);
        status.Refresh([1], liveVisible: true);                     // tile put back: it starts again from "no news"
        Assert.Equal(StreamHealth.Partial, status.Health);

        status.SetStreamStatus(3, CameraStatus.Connected);
        status.ForgetAllStreams();
        status.Refresh([3], liveVisible: true);
        Assert.Equal("NVR 192.0.2.10 · 0/1 stream", status.ConnectionText);
    }

    [Theory]
    [InlineData("192.0.2.10", true, "NVR 192.0.2.10")]
    [InlineData("", true, "Telecamere dirette")]
    [InlineData("", false, "Nessun dispositivo configurato")]
    public void The_source_tells_what_the_program_is_connected_to(string nvrIp, bool directCamera, string expected)
    {
        var config = Config(nvrIp);
        if (directCamera) config.Cameras[0].DirectIp = "192.0.2.21";

        Assert.Equal(expected, new StatusBarViewModel(config).ConnectionLabel);
    }

    [Fact]
    public void After_a_configuration_change_the_text_goes_back_to_the_source_only()
    {
        var config = Config();
        var status = new StatusBarViewModel(config);
        status.SetStreamStatus(1, CameraStatus.Connected);
        status.Refresh([1], liveVisible: true);

        config.Nvr.Ip = "192.0.2.11";
        status.ResetConnection();

        Assert.Equal("NVR 192.0.2.11", status.ConnectionText);
    }

    [Fact]
    public void Motion_tells_which_camera_and_when_then_stays_as_the_last_one()
    {
        var status = new StatusBarViewModel(Config());
        var at = new DateTime(2026, 12, 1, 14, 5, 9, DateTimeKind.Local);

        status.ShowMotion(2, active: true, at);
        Assert.Equal("⚠ Movimento: Cortile · 14:05:09", status.MotionText);
        Assert.True(status.IsMotionActive);

        status.ShowMotion(2, active: false, at.AddSeconds(5));
        Assert.Equal("Ultimo movimento: Cortile · 14:05:14", status.MotionText);
        Assert.False(status.IsMotionActive);
    }

    [Fact]
    public void Motion_on_a_channel_without_a_name_in_the_configuration_uses_the_number()
    {
        var status = new StatusBarViewModel(Config());

        status.ShowMotion(9, active: true, new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Local));

        Assert.Equal("⚠ Movimento: Camera 9 · 08:00:00", status.MotionText);
    }
}
