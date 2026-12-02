using System.IO;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>
/// Le disposizioni nel file di configurazione: andata e ritorno di personalizzate e barra, e i file
/// scritti prima che esistessero (senza i campi nuovi, con disposizioni con nome), che devono
/// caricarsi senza perdere niente e dare la barra di sempre. Su un file temporaneo.
/// </summary>
public sealed class ConfigServiceLayoutsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CamelotView.Tests-" + Guid.NewGuid().ToString("N"));
    private string ConfigPath => Path.Combine(_dir, "config.json");

    private ConfigService NewService() => new(ConfigPath, Path.Combine(_dir, "non-esiste.json"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private void WriteFile(string json)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ConfigPath, json);
    }

    /// <summary>Un file come lo scriveva il programma prima delle disposizioni personalizzate.</summary>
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
    public void Un_file_di_prima_si_carica_con_la_barra_di_sempre_e_le_disposizioni_con_nome_intatte()
    {
        WriteFile(OldFile);
        var service = NewService();

        var config = service.Load();

        Assert.Equal(ConfigLoadOutcome.Normal, service.LoadOutcome);
        Assert.Null(config.LayoutBar);
        Assert.Empty(config.CustomLayouts);
        Assert.Equal(["grid", "wide", "focus", "fullscreen"], LayoutCatalog.BarKeys(config));
        Assert.Equal(["preset:Notte"], LayoutCatalog.OtherEntries(config).Select(e => e.Key));
        var notte = Assert.Single(config.LayoutPresets);
        Assert.Equal(("wide", 1, 2, 0, 1), (notte.LayoutType, notte.FocusCamera, notte.Positions[1], notte.Positions[2], notte.Positions[3]));
        Assert.Equal([2], notte.HiddenChannels);

        // Il dal vivo riparte com'era e la disposizione con nome si applica come prima
        var live = new LiveLayoutViewModel(config, () => { });
        Assert.Equal(("focus", LayoutType.Focus), (live.ActiveKey, live.Layout));
        Assert.Equal(LayoutOutcome.Redrawn("Disposizione «Notte» applicata"), live.ChooseEntry("preset:Notte"));
        Assert.Equal(LayoutType.Wide, live.Layout);

        // Salvato, il file non ha la barra finché l'utente non la sceglie, e si rilegge uguale
        service.Save(config);
        var text = File.ReadAllText(ConfigPath);
        Assert.DoesNotContain("layoutBar", text, StringComparison.Ordinal);
        Assert.Contains("\"customLayouts\": []", text, StringComparison.Ordinal);
        var again = NewService().Load();
        Assert.Equal("Notte", Assert.Single(again.LayoutPresets).Name);
        Assert.Equal(AppConfig.CurrentVersion, again.Version);
    }

    [Fact]
    public void Personalizzate_e_barra_fanno_andata_e_ritorno()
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
    public void Una_barra_vuota_resta_vuota()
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
    public void Un_file_con_le_personalizzate_scritte_come_null_vale_come_rotto_e_si_riprende_la_copia()
    {
        var service = NewService();
        var config = service.Load();
        config.CustomLayouts.Add(new CustomLayout { Id = "x", Name = "Buona" });
        service.Save(config);
        service.Save(config);       // ora c'è anche la copia di riserva
        File.WriteAllText(ConfigPath, File.ReadAllText(ConfigPath).Replace("\"customLayouts\": [", "\"customLayouts\": null, \"x\": [", StringComparison.Ordinal));

        var recovering = NewService();
        var recovered = recovering.Load();

        Assert.Equal(ConfigLoadOutcome.RestoredFromBackup, recovering.LoadOutcome);
        Assert.Equal("Buona", Assert.Single(recovered.CustomLayouts).Name);
    }
}
