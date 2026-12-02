using System.IO;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// The layouts in the configuration file: round trip of custom layouts and bar, and the files
/// written before they existed (without the new fields, with named layouts), which must load
/// without losing anything and give the usual bar. On a temporary file.
/// </summary>
public sealed class ConfigServiceLayoutsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CamelotView.Tests-" + Guid.NewGuid().ToString("N"));
    private string ConfigPath => Path.Combine(_dir, "config.json");

    private ConfigService NewService() => new(ConfigPath, Path.Combine(_dir, "does-not-exist.json"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private void WriteFile(string json)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ConfigPath, json);
    }

    /// <summary>A file as the program wrote it before custom layouts.</summary>
    private const string OldFile = """
        {
          "version": 1,
          "nvr": { "ip": "192.0.2.10", "port": 554, "username": "admin", "password": "", "httpPort": 80 },
          "cameras": [
            { "channel": 1, "name": "Ingresso", "enabled": true, "position": 0 },
            { "channel": 2, "name": "Cortile", "enabled": false, "position": 1 },
            { "channel": 3, "name": "Garage", "enabled": true, "position": 2 }
          ],
          "layout": { "current": "focus", "focusCamera": 3, "locked": true },
          "layoutPresets": [
            { "name": "Notte", "layoutType": "wide", "focusCamera": 1, "positions": { "1": 2, "2": 0, "3": 1 }, "hiddenChannels": [ 2 ] }
          ],
          "motionSound": { "enabled": false, "file": "", "volume": 100, "minIntervalSeconds": 10 }
        }
        """;

    [Fact]
    public void An_older_file_loads_with_the_usual_bar_and_the_named_layouts_intact()
    {
        WriteFile(OldFile);
        var service = NewService();

        var config = service.Load();

        Assert.Equal(ConfigLoadOutcome.Normal, service.LoadOutcome);
        Assert.Null(config.LayoutBar);
        Assert.Empty(config.CustomLayouts);
        Assert.Equal(["grid", "wide", "focus", "fullscreen"], LayoutCatalog.BarKeys(config));
        Assert.Equal(["preset:Notte"], LayoutCatalog.OtherEntries(config).Select(e => e.Key));
        var night = Assert.Single(config.LayoutPresets);
        Assert.Equal(("wide", 1, 2, 0, 1), (night.LayoutType, night.FocusCamera, night.Positions[1], night.Positions[2], night.Positions[3]));
        Assert.Equal([2], night.HiddenChannels);

        // The live view starts again as it was and the named layout applies as before
        var live = new LiveLayoutViewModel(config, () => { });
        Assert.Equal(("focus", LayoutType.Focus), (live.ActiveKey, live.Layout));
        Assert.Equal(LayoutOutcome.Redrawn("Layout “Notte” applied"), live.ChooseEntry("preset:Notte"));
        Assert.Equal(LayoutType.Wide, live.Layout);

        // Once saved, the file has no bar until the user chooses one, and reads back the same
        service.Save(config);
        var text = File.ReadAllText(ConfigPath);
        Assert.DoesNotContain("layoutBar", text, StringComparison.Ordinal);
        Assert.Null(config.RemovedLayouts);
        Assert.DoesNotContain("removedLayouts", text, StringComparison.Ordinal);
        Assert.Contains("\"customLayouts\": []", text, StringComparison.Ordinal);
        var again = NewService().Load();
        Assert.Equal("Notte", Assert.Single(again.LayoutPresets).Name);
        Assert.Equal(AppConfig.CurrentVersion, again.Version);
    }

    [Fact]
    public void Custom_layouts_and_bar_make_the_round_trip()
    {
        var service = NewService();
        var config = service.Load();
        config.CustomLayouts.Add(new CustomLayout { Id = "a1b2c3d4", Name = "Cancello", Shape = "w1+3", Channels = [3, null, 1] });
        config.LayoutBar = ["custom:a1b2c3d4", "grid"];
        config.Layout.Current = "custom:a1b2c3d4";
        config.Layout.ReturnLayout = "custom:a1b2c3d4";
        service.Save(config);

        var reloaded = NewService().Load();

        var layout = Assert.Single(reloaded.CustomLayouts);
        Assert.Equal(("a1b2c3d4", "Cancello", "w1+3"), (layout.Id, layout.Name, layout.Shape));
        Assert.Equal([3, null, 1], layout.Channels);
        Assert.Equal(["custom:a1b2c3d4", "grid"], reloaded.LayoutBar);
        Assert.Equal("custom:a1b2c3d4", reloaded.Layout.Current);
        Assert.Equal("custom:a1b2c3d4", reloaded.Layout.ReturnLayout);
        Assert.Equal(1, AppConfig.CurrentVersion);
    }

    [Fact]
    public void The_deleted_built_in_layouts_make_the_round_trip_without_changing_the_format()
    {
        var service = NewService();
        var config = service.Load();
        Assert.True(LayoutCatalog.Remove(config, "wide"));
        Assert.True(LayoutCatalog.Remove(config, "fullscreen"));
        service.Save(config);

        var reloaded = NewService().Load();

        Assert.Equal(["wide", "fullscreen"], reloaded.RemovedLayouts);
        Assert.Equal(["grid", "focus"], LayoutCatalog.All(reloaded).Select(e => e.Key));
        Assert.Equal(1, reloaded.Version);

        // Restored, the field leaves the file
        LayoutCatalog.RestoreAutomatics(reloaded);
        service.Save(reloaded);
        Assert.DoesNotContain("removedLayouts", File.ReadAllText(ConfigPath), StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_that_deletes_every_layout_starts_with_the_four_built_in_ones()
    {
        WriteFile(OldFile.Replace("\"layoutPresets\": [", "\"removedLayouts\": [\"grid\", \"wide\", \"focus\", \"fullscreen\"], \"x\": [", StringComparison.Ordinal));

        var config = NewService().Load();

        Assert.Empty(config.LayoutPresets);
        Assert.Equal(4, config.RemovedLayouts?.Count);
        Assert.Equal(["grid", "wide", "focus", "fullscreen"], LayoutCatalog.BarKeys(config));
        Assert.Equal(LayoutType.Focus, new LiveLayoutViewModel(config, () => { }).Layout);
    }

    [Fact]
    public void An_empty_bar_stays_empty()
    {
        var service = NewService();
        var config = service.Load();
        config.LayoutBar = [];
        service.Save(config);

        var reloaded = NewService().Load();

        Assert.NotNull(reloaded.LayoutBar);
        Assert.Empty(LayoutCatalog.BarKeys(reloaded));
        Assert.Equal(4, LayoutCatalog.OtherEntries(reloaded).Count);
    }

    [Fact]
    public void A_file_with_the_custom_layouts_written_as_null_counts_as_broken_and_the_backup_is_restored()
    {
        var service = NewService();
        var config = service.Load();
        config.CustomLayouts.Add(new CustomLayout { Id = "x", Name = "Buona" });
        service.Save(config);
        service.Save(config);       // now the backup copy exists too
        File.WriteAllText(ConfigPath, File.ReadAllText(ConfigPath).Replace("\"customLayouts\": [", "\"customLayouts\": null, \"x\": [", StringComparison.Ordinal));

        var recovering = NewService();
        var recovered = recovering.Load();

        Assert.Equal(ConfigLoadOutcome.RestoredFromBackup, recovering.LoadOutcome);
        Assert.Equal("Buona", Assert.Single(recovered.CustomLayouts).Name);
    }
}
