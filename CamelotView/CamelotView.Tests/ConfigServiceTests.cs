using System.IO;
using System.Text.Json;
using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Saving the configuration on a temporary file: these tests never touch the user's real
/// one. The encryption used is the Windows one tied to the user who runs the
/// tests.
/// </summary>
public sealed class ConfigServiceTests : IDisposable
{
    private const string Secret = "S3greta-di-prova!";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CamelotView.Tests-" + Guid.NewGuid().ToString("N"));
    private string ConfigPath => Path.Combine(_dir, "config.json");

    private ConfigService NewService() => new(ConfigPath, Path.Combine(_dir, "does-not-exist.json"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void The_password_does_not_end_up_in_clear_in_the_file_and_reads_back()
    {
        var service = NewService();
        var config = service.Load();
        config.Nvr.Password = Secret;
        service.Save(config);

        var onDisk = File.ReadAllText(ConfigPath);
        Assert.DoesNotContain(Secret, onDisk, StringComparison.Ordinal);
        Assert.Equal(Secret, config.Nvr.Password);                  // it stays available in memory

        Assert.Equal(Secret, NewService().Load().Nvr.Password);     // another instance decrypts it
    }

    [Fact]
    public void An_old_configuration_with_the_password_in_clear_is_read_and_then_encrypted()
    {
        Directory.CreateDirectory(_dir);
        var legacy = new AppConfig();
        legacy.Nvr.Password = Secret;
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(legacy));
        Assert.Contains(Secret, File.ReadAllText(ConfigPath), StringComparison.Ordinal);

        var service = NewService();
        var config = service.Load();
        Assert.Equal(Secret, config.Nvr.Password);

        service.Save(config);
        Assert.DoesNotContain(Secret, File.ReadAllText(ConfigPath), StringComparison.Ordinal);
    }

    [Fact]
    public void The_layout_to_return_to_is_saved_only_when_there_is_one()
    {
        var service = NewService();
        var config = service.Load();
        service.Save(config);
        Assert.DoesNotContain("returnLayout", File.ReadAllText(ConfigPath), StringComparison.Ordinal);

        config.Layout.ReturnLayout = "focus";
        config.Layout.ReturnFocusCamera = 5;
        service.Save(config);

        var reloaded = NewService().Load();
        Assert.Equal("focus", reloaded.Layout.ReturnLayout);
        Assert.Equal(5, reloaded.Layout.ReturnFocusCamera);
    }

    [Fact]
    public void The_window_position_is_saved_and_read_back_even_with_negative_coordinates()
    {
        var service = NewService();
        var config = service.Load();
        Assert.Null(config.Window);

        config.Window = new WindowPlacementConfig { Left = -1920, Top = 40, Width = 1600, Height = 900, Maximized = true };
        service.Save(config);

        var window = NewService().Load().Window;
        Assert.NotNull(window);
        Assert.Equal((-1920, 40, 1600, 900, true), (window.Left, window.Top, window.Width, window.Height, window.Maximized));
    }

    [Fact]
    public void An_empty_password_stays_empty()
    {
        var service = NewService();
        var config = service.Load();
        config.Nvr.Password = string.Empty;
        service.Save(config);

        Assert.Equal(string.Empty, NewService().Load().Nvr.Password);
    }

    [Fact]
    public void At_first_run_without_a_template_a_default_configuration_is_created()
    {
        var service = NewService();
        var config = service.Load();

        Assert.True(service.IsFirstRun);
        Assert.NotNull(config.Nvr);
        Assert.True(File.Exists(ConfigPath));
    }

    [Fact]
    public void The_default_configuration_points_to_no_device()
    {
        var config = NewService().Load();

        Assert.Equal(string.Empty, config.Nvr.Ip);
        Assert.False(config.IsConfigured);
        Assert.All(config.Cameras, c => Assert.False(config.HasSource(c.Channel)));
    }

    [Fact]
    public void The_template_shipped_with_the_program_also_points_to_no_device()
    {
        // The file copied at first run: it must not contain the address of a real installation
        var template = Path.Combine(AppContext.BaseDirectory, "Resources", "config.json");
        Assert.True(File.Exists(template), "template not copied next to the tests");

        var config = new ConfigService(ConfigPath, template).Load();

        Assert.Equal(string.Empty, config.Nvr.Ip);
        Assert.Equal(string.Empty, config.Nvr.Password);
        Assert.False(config.IsConfigured);
        Assert.All(config.Cameras, c => Assert.True(string.IsNullOrEmpty(c.DirectIp)));
    }

    [Fact]
    public void With_the_recorder_address_every_channel_has_a_source()
    {
        var config = NewService().Load();
        config.Nvr.Ip = "192.0.2.10";

        Assert.True(config.IsConfigured);
        Assert.All(config.Cameras, c => Assert.True(config.HasSource(c.Channel)));
    }

    [Fact]
    public void Without_a_recorder_only_the_camera_with_the_direct_address_counts()
    {
        var config = NewService().Load();
        var first = config.Cameras[0];
        var second = config.Cameras[1];
        first.DirectIp = "192.0.2.21";

        Assert.True(config.IsConfigured);
        Assert.True(config.HasSource(first.Channel));
        Assert.False(config.HasSource(second.Channel));

        // A disabled camera is not enough to say the program is configured
        first.Enabled = false;
        Assert.False(config.IsConfigured);
    }
}
