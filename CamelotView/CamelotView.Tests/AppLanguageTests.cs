using System.IO;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Which interface language the program picks (command line, configuration, Windows) and the
/// <c>language</c> field of the configuration file, on a temporary file. The decision is tested
/// without applying it: the test process stays in Italian.
/// </summary>
public sealed class AppLanguageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CamelotView.Tests-" + Guid.NewGuid().ToString("N"));
    private string ConfigPath => Path.Combine(_dir, "config.json");

    private ConfigService NewService() => new(ConfigPath, Path.Combine(_dir, "does-not-exist.json"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private void WriteFile(string path, string json)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(path, json);
    }

    [Theory]
    [InlineData("it", "it")]
    [InlineData("en", "en")]
    [InlineData(" IT ", "it")]
    [InlineData("En", "en")]
    [InlineData("auto", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("fr", null)]
    [InlineData("it-IT", null)]
    [InlineData("italiano", null)]
    public void A_setting_value_is_a_supported_language_or_follows_Windows(string? value, string? expected)
    {
        Assert.Equal(expected, AppLanguage.Normalize(value));
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData(null, "it", "it")]
    [InlineData(null, "en", "en")]
    [InlineData(null, "klingon", null)]
    [InlineData("en", "it", "en")]
    [InlineData("it", "en", "it")]
    [InlineData("it", null, "it")]
    [InlineData("auto", "it", null)]
    [InlineData("xx", "it", null)]
    public void The_command_line_wins_over_the_configuration(string? commandLine, string? configured, string? expected)
    {
        Assert.Equal(expected, AppLanguage.Decide(commandLine, configured));
    }

    [Fact]
    public void The_supported_languages_are_English_and_Italian()
    {
        Assert.Equal(["en", "it"], AppLanguage.Supported);
    }

    [Fact]
    public void The_language_is_saved_and_read_back_and_left_out_when_it_follows_Windows()
    {
        var service = NewService();
        var config = service.Load();
        Assert.Null(config.Language);

        service.Save(config);
        Assert.DoesNotContain("\"language\"", File.ReadAllText(ConfigPath), StringComparison.Ordinal);
        Assert.Null(NewService().ReadLanguage());

        config.Language = "en";
        service.Save(config);
        Assert.Contains("\"language\": \"en\"", File.ReadAllText(ConfigPath), StringComparison.Ordinal);
        Assert.Equal("en", NewService().Load().Language);
        Assert.Equal("en", NewService().ReadLanguage());
        Assert.Equal(AppConfig.CurrentVersion, NewService().Load().Version);
    }

    [Fact]
    public void A_file_written_before_the_field_loads_with_the_Windows_language()
    {
        WriteFile(ConfigPath, """
            {
              "version": 1,
              "nvr": { "ip": "192.0.2.10", "port": 554, "username": "admin", "password": "", "httpPort": 80 },
              "cameras": [ { "channel": 1, "name": "Ingresso", "enabled": true, "position": 0 } ],
              "layout": { "current": "grid", "focusCamera": 1 }
            }
            """);

        Assert.Null(NewService().ReadLanguage());
        var service = NewService();
        Assert.Null(service.Load().Language);
        Assert.Equal(ConfigLoadOutcome.Normal, service.LoadOutcome);
    }

    [Fact]
    public void Reading_the_language_at_startup_writes_nothing_and_never_fails()
    {
        // No file at all (first run): nothing is created
        Assert.Null(NewService().ReadLanguage());
        Assert.False(Directory.Exists(_dir));

        // A broken file: the backup copy says the language, and both files stay as they are
        WriteFile(ConfigPath, "{ \"language\": \"it\", ");
        WriteFile(ConfigPath + ".bak", "{ \"language\": \"en\" }");
        Assert.Equal("en", NewService().ReadLanguage());
        Assert.Equal("{ \"language\": \"it\", ", File.ReadAllText(ConfigPath));
        Assert.Equal(2, Directory.GetFiles(_dir).Length);

        // A value of the wrong type, or JSON that is not an object, counts as «not said»
        WriteFile(ConfigPath, "{ \"language\": 42 }");
        Assert.Null(NewService().ReadLanguage());
        WriteFile(ConfigPath, "[ \"it\" ]");
        Assert.Equal("en", NewService().ReadLanguage());
    }
}
