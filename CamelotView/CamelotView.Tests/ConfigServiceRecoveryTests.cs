using System.IO;
using System.Text.Json;
using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Writing that never leaves the file half done, recovery of a broken file and version number
/// of the format. All on a temporary folder: never the user's real configuration.
/// </summary>
public sealed class ConfigServiceRecoveryTests : IDisposable
{
    private const string Secret = "S3greta-di-prova!";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CamelotView.Tests-" + Guid.NewGuid().ToString("N"));
    private string ConfigPath => Path.Combine(_dir, "config.json");
    private string BackupPath => ConfigPath + ".bak";

    private ConfigService NewService() => new(ConfigPath, Path.Combine(_dir, "does-not-exist.json"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    /// <summary>Two saves: address .11 in the file, .10 in the backup copy.</summary>
    private void SaveTwoGenerations()
    {
        var service = NewService();
        var config = service.Load();
        config.Nvr.Password = Secret;
        config.Nvr.Ip = "192.0.2.10";
        service.Save(config);
        config.Nvr.Ip = "192.0.2.11";
        service.Save(config);
    }

    private static void Break(string path, string how)
    {
        var text = File.ReadAllText(path);
        switch (how)
        {
            case "troncato": File.WriteAllText(path, text[..(text.Length / 2)]); break;
            case "vuoto": File.WriteAllText(path, string.Empty); break;
            case "zeri": File.WriteAllBytes(path, new byte[text.Length]); break; // as after a power cut
            default: throw new ArgumentOutOfRangeException(nameof(how));
        }
    }

    private string[] BrokenFiles() => Directory.GetFiles(_dir, "*.broken-*");

    [Fact]
    public void Saving_leaves_the_previous_version_as_the_backup_copy()
    {
        SaveTwoGenerations();

        Assert.True(File.Exists(BackupPath));
        Assert.Equal("192.0.2.10", JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(BackupPath))!.Nvr.Ip);
        Assert.Equal("192.0.2.11", JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(ConfigPath))!.Nvr.Ip);
        Assert.False(File.Exists(ConfigPath + ".tmp"));
    }

    [Theory]
    [InlineData("troncato")]
    [InlineData("vuoto")]
    [InlineData("zeri")]
    public void A_broken_file_is_recovered_from_the_backup_copy_and_set_aside(string how)
    {
        SaveTwoGenerations();
        Break(ConfigPath, how);
        var brokenContent = File.ReadAllBytes(ConfigPath);

        var service = NewService();
        var config = service.Load();

        Assert.Equal(ConfigLoadOutcome.RestoredFromBackup, service.LoadOutcome);
        Assert.False(service.IsFirstRun);
        Assert.Equal("192.0.2.10", config.Nvr.Ip);
        Assert.Equal(Secret, config.Nvr.Password);

        var setAside = Assert.Single(service.SetAsideFiles);
        Assert.Equal(brokenContent, File.ReadAllBytes(setAside));

        // The recovered file was rewritten: the next time it reads normally
        var next = NewService();
        Assert.Equal("192.0.2.10", next.Load().Nvr.Ip);
        Assert.Equal(ConfigLoadOutcome.Normal, next.LoadOutcome);
    }

    [Theory]
    [InlineData("nvr")]
    [InlineData("cameras")]
    [InlineData("layout")]
    public void A_file_with_a_null_section_counts_as_broken(string section)
    {
        SaveTwoGenerations();
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(ConfigPath))!.AsObject();
        Assert.True(json.ContainsKey(section));
        json[section] = null;
        File.WriteAllText(ConfigPath, json.ToJsonString());

        var service = NewService();
        var config = service.Load();

        Assert.Equal(ConfigLoadOutcome.RestoredFromBackup, service.LoadOutcome);
        Assert.Equal("192.0.2.10", config.Nvr.Ip);
        Assert.Single(service.SetAsideFiles);
    }

    [Fact]
    public void Without_the_file_but_with_the_backup_copy_that_one_is_restored()
    {
        // What is left if the PC turns off halfway through the replacement
        SaveTwoGenerations();
        File.Delete(ConfigPath);

        var service = NewService();
        var config = service.Load();

        Assert.Equal(ConfigLoadOutcome.RestoredFromBackup, service.LoadOutcome);
        Assert.False(service.IsFirstRun);
        Assert.Equal("192.0.2.10", config.Nvr.Ip);
        Assert.Empty(service.SetAsideFiles);
    }

    [Fact]
    public void With_file_and_backup_broken_it_restarts_from_the_default_without_deleting_the_broken_file()
    {
        SaveTwoGenerations();
        Break(ConfigPath, "troncato");
        Break(BackupPath, "vuoto");
        var brokenContent = File.ReadAllText(ConfigPath);

        var service = NewService();
        var config = service.Load();

        Assert.Equal(ConfigLoadOutcome.ResetToDefaults, service.LoadOutcome);
        Assert.Equal(string.Empty, config.Nvr.Ip);
        Assert.Equal(2, service.SetAsideFiles.Count);
        Assert.Contains(service.SetAsideFiles, f => File.ReadAllText(f) == brokenContent);

        // Further saves do not touch the files set aside
        service.Save(config);
        service.Save(config);
        Assert.Equal(2, BrokenFiles().Length);
        Assert.Contains(BrokenFiles(), f => File.ReadAllText(f) == brokenContent);
    }

    [Fact]
    public void The_file_carries_the_format_version()
    {
        var service = NewService();
        service.Save(service.Load());

        using var doc = JsonDocument.Parse(File.ReadAllText(ConfigPath));
        Assert.Equal(AppConfig.CurrentVersion, doc.RootElement.GetProperty("version").GetInt32());
    }

    [Fact]
    public void A_file_without_a_version_is_read_and_gets_one_when_saved()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ConfigPath, """
            {
              "nvr": { "ip": "192.0.2.10", "port": 554, "username": "admin" },
              "cameras": [ { "channel": 3, "name": "Ingresso", "position": 0 } ]
            }
            """);

        var service = NewService();
        var config = service.Load();

        Assert.Equal(ConfigLoadOutcome.Normal, service.LoadOutcome);
        Assert.Equal(0, service.LoadedVersion);
        Assert.False(service.IsFromNewerVersion);
        Assert.Equal("192.0.2.10", config.Nvr.Ip);
        Assert.Equal("Ingresso", Assert.Single(config.Cameras).Name);

        service.Save(config);
        Assert.Equal(AppConfig.CurrentVersion, NewService().Load().Version);
    }

    [Fact]
    public void A_file_from_a_future_version_is_read_and_flagged()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ConfigPath, """
            {
              "version": 99,
              "campoChe_non_esiste_ancora": { "x": 1 },
              "nvr": { "ip": "192.0.2.10" },
              "cameras": [ { "channel": 1, "name": "Cortile", "position": 0 } ]
            }
            """);

        var service = NewService();
        var config = service.Load();

        Assert.Equal(ConfigLoadOutcome.Normal, service.LoadOutcome);
        Assert.Equal(99, service.LoadedVersion);
        Assert.True(service.IsFromNewerVersion);
        Assert.Equal("192.0.2.10", config.Nvr.Ip);
        Assert.Equal("Cortile", Assert.Single(config.Cameras).Name);
    }

    [Fact]
    public void No_file_produced_contains_the_password_in_clear()
    {
        // It starts from a file from before encryption, with the password in clear: after the first
        // save no trace of it must remain, not even in the backup copy
        Directory.CreateDirectory(_dir);
        var legacy = new AppConfig();
        legacy.Nvr.Ip = "192.0.2.10";
        legacy.Nvr.Password = Secret;
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(legacy));

        var service = NewService();
        var config = service.Load();
        Assert.Equal(Secret, config.Nvr.Password);
        service.Save(config);
        AssertNoFileContainsSecret();

        config.Nvr.Ip = "192.0.2.11";
        service.Save(config);
        Assert.True(File.Exists(BackupPath));
        AssertNoFileContainsSecret();

        // Also after a recovery
        Break(ConfigPath, "troncato");
        Assert.Equal(Secret, NewService().Load().Nvr.Password);
        AssertNoFileContainsSecret();
    }

    private void AssertNoFileContainsSecret()
    {
        foreach (var file in Directory.GetFiles(_dir))
            Assert.DoesNotContain(Secret, File.ReadAllText(file), StringComparison.Ordinal);
    }
}
