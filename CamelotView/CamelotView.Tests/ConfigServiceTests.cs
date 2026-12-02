using System.IO;
using System.Text.Json;
using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>
/// Salvataggio della configurazione su un file temporaneo: questi test non toccano mai
/// quella vera dell'utente. La cifratura usata è quella di Windows legata all'utente che
/// esegue i test.
/// </summary>
public sealed class ConfigServiceTests : IDisposable
{
    private const string Secret = "S3greta-di-prova!";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CamelotView.Tests-" + Guid.NewGuid().ToString("N"));
    private string ConfigPath => Path.Combine(_dir, "config.json");

    private ConfigService NewService() => new(ConfigPath, Path.Combine(_dir, "non-esiste.json"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void La_password_non_finisce_in_chiaro_nel_file_e_si_rilegge()
    {
        var service = NewService();
        var config = service.Load();
        config.Nvr.Password = Secret;
        service.Save(config);

        var onDisk = File.ReadAllText(ConfigPath);
        Assert.DoesNotContain(Secret, onDisk, StringComparison.Ordinal);
        Assert.Equal(Secret, config.Nvr.Password);                  // in memoria resta disponibile

        Assert.Equal(Secret, NewService().Load().Nvr.Password);     // un'altra istanza la decifra
    }

    [Fact]
    public void Una_configurazione_vecchia_con_la_password_in_chiaro_viene_letta_e_poi_cifrata()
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
    public void La_disposizione_a_cui_tornare_si_salva_solo_quando_c_e()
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
    public void La_posizione_della_finestra_si_salva_e_si_rilegge_anche_con_coordinate_negative()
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
    public void Una_password_vuota_resta_vuota()
    {
        var service = NewService();
        var config = service.Load();
        config.Nvr.Password = string.Empty;
        service.Save(config);

        Assert.Equal(string.Empty, NewService().Load().Nvr.Password);
    }

    [Fact]
    public void Al_primo_avvio_senza_modello_nasce_una_configurazione_predefinita()
    {
        var service = NewService();
        var config = service.Load();

        Assert.True(service.IsFirstRun);
        Assert.NotNull(config.Nvr);
        Assert.True(File.Exists(ConfigPath));
    }

    [Fact]
    public void La_configurazione_predefinita_non_punta_a_nessun_dispositivo()
    {
        var config = NewService().Load();

        Assert.Equal(string.Empty, config.Nvr.Ip);
        Assert.False(config.IsConfigured);
        Assert.All(config.Cameras, c => Assert.False(config.HasSource(c.Channel)));
    }

    [Fact]
    public void Anche_il_modello_distribuito_con_il_programma_non_punta_a_nessun_dispositivo()
    {
        // Il file copiato al primo avvio: non deve contenere l'indirizzo di un impianto vero
        var template = Path.Combine(AppContext.BaseDirectory, "Resources", "config.json");
        Assert.True(File.Exists(template), "modello non copiato accanto ai test");

        var config = new ConfigService(ConfigPath, template).Load();

        Assert.Equal(string.Empty, config.Nvr.Ip);
        Assert.Equal(string.Empty, config.Nvr.Password);
        Assert.False(config.IsConfigured);
        Assert.All(config.Cameras, c => Assert.True(string.IsNullOrEmpty(c.DirectIp)));
    }

    [Fact]
    public void Con_l_indirizzo_del_registratore_ogni_canale_ha_una_sorgente()
    {
        var config = NewService().Load();
        config.Nvr.Ip = "192.0.2.10";

        Assert.True(config.IsConfigured);
        Assert.All(config.Cameras, c => Assert.True(config.HasSource(c.Channel)));
    }

    [Fact]
    public void Senza_registratore_conta_solo_la_telecamera_con_l_indirizzo_diretto()
    {
        var config = NewService().Load();
        var first = config.Cameras[0];
        var second = config.Cameras[1];
        first.DirectIp = "192.0.2.21";

        Assert.True(config.IsConfigured);
        Assert.True(config.HasSource(first.Channel));
        Assert.False(config.HasSource(second.Channel));

        // Una telecamera disattivata non basta a dire che il programma è configurato
        first.Enabled = false;
        Assert.False(config.IsConfigured);
    }
}
