using System.IO;
using System.Text.Json;
using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Scrittura che non lascia mai il file a metà, recupero di un file rotto e numero di versione
/// del formato. Tutto su una cartella temporanea: mai la configurazione vera dell'utente.
/// </summary>
public sealed class ConfigServiceRecoveryTests : IDisposable
{
    private const string Secret = "S3greta-di-prova!";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CamelotView.Tests-" + Guid.NewGuid().ToString("N"));
    private string ConfigPath => Path.Combine(_dir, "config.json");
    private string BackupPath => ConfigPath + ".bak";

    private ConfigService NewService() => new(ConfigPath, Path.Combine(_dir, "non-esiste.json"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    /// <summary>Due salvataggi: nel file l'indirizzo .11, nella copia di riserva il .10.</summary>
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
            case "zeri": File.WriteAllBytes(path, new byte[text.Length]); break; // come dopo un'interruzione di corrente
            default: throw new ArgumentOutOfRangeException(nameof(how));
        }
    }

    private string[] BrokenFiles() => Directory.GetFiles(_dir, "*.broken-*");

    [Fact]
    public void Il_salvataggio_lascia_la_versione_precedente_come_copia_di_riserva()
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
    public void Un_file_rotto_si_recupera_dalla_copia_di_riserva_e_resta_da_parte(string how)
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

        // Il file ripreso è stato riscritto: la volta dopo si legge normalmente
        var next = NewService();
        Assert.Equal("192.0.2.10", next.Load().Nvr.Ip);
        Assert.Equal(ConfigLoadOutcome.Normal, next.LoadOutcome);
    }

    [Theory]
    [InlineData("nvr")]
    [InlineData("cameras")]
    [InlineData("layout")]
    public void Un_file_con_una_sezione_nulla_vale_come_rotto(string section)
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
    public void Senza_il_file_ma_con_la_copia_di_riserva_si_riprende_quella()
    {
        // Ciò che resta se il PC si spegne a metà della sostituzione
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
    public void Con_file_e_copia_rotti_si_riparte_da_quella_di_serie_senza_cancellare_il_file_rotto()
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

        // Altri salvataggi non toccano i file messi da parte
        service.Save(config);
        service.Save(config);
        Assert.Equal(2, BrokenFiles().Length);
        Assert.Contains(BrokenFiles(), f => File.ReadAllText(f) == brokenContent);
    }

    [Fact]
    public void Il_file_porta_la_versione_del_formato()
    {
        var service = NewService();
        service.Save(service.Load());

        using var doc = JsonDocument.Parse(File.ReadAllText(ConfigPath));
        Assert.Equal(AppConfig.CurrentVersion, doc.RootElement.GetProperty("version").GetInt32());
    }

    [Fact]
    public void Un_file_senza_versione_si_legge_e_al_salvataggio_la_prende()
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
    public void Un_file_di_una_versione_futura_si_legge_e_lo_si_segnala()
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
    public void Nessun_file_prodotto_contiene_la_password_in_chiaro()
    {
        // Si parte da un file di prima della cifratura, con la password in chiaro: dopo il primo
        // salvataggio non deve restarne traccia nemmeno nella copia di riserva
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

        // Anche dopo un recupero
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
