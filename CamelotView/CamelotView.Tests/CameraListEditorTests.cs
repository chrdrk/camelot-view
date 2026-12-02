using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>L'elenco delle telecamere come lo salva la scheda «Telecamere» delle Impostazioni.</summary>
public class CameraListEditorTests
{
    private static readonly Dictionary<int, string> NoNames = [];

    private static AppConfig Config(params int[] channels) => new()
    {
        Cameras = channels.Select((c, i) => new CameraConfig { Channel = c, Name = $"Vecchio {c}", Position = i, Quality = "Auto" }).ToList()
    };

    private static CameraEdit Edit(int channel, string name = "Nome", string directIp = "", bool enabled = true) =>
        new(channel, name, "", enabled, true, "Main", 0.05, directIp);

    [Fact]
    public void Le_opzioni_del_pannello_arrivano_nella_configurazione()
    {
        var config = Config(1, 2);

        CameraListEditor.Apply(config, [Edit(1, "  Ingresso  ", " 192.0.2.50 ", enabled: false), Edit(2, "")], desiredCount: null, NoNames);

        var first = config.Cameras[0];
        Assert.Equal(("Ingresso", "192.0.2.50", false, "Main", 0.05), (first.Name, first.DirectIp, first.Enabled, first.Quality, first.MotionSensitivity));
        Assert.Equal("Camera 2", config.Cameras[1].Name);      // un nome lasciato vuoto torna quello generico
    }

    [Fact]
    public void Un_canale_tolto_dal_pannello_sparisce_anche_se_sta_in_mezzo()
    {
        var config = Config(1, 2, 3);

        CameraListEditor.Apply(config, [Edit(1), Edit(3)], desiredCount: null, NoNames);

        Assert.Equal([1, 3], config.Cameras.Select(c => c.Channel));
        Assert.Equal([0, 1], config.Cameras.Select(c => c.Position));       // le posizioni restano senza buchi
    }

    [Fact]
    public void Un_canale_nuovo_va_in_fondo_alla_disposizione_senza_spostare_gli_altri()
    {
        var config = Config(1, 5);
        config.Cameras[0].Position = 1;      // l'utente aveva scambiato i due riquadri
        config.Cameras[1].Position = 0;

        CameraListEditor.Apply(config, [Edit(1), Edit(3, "Cortile"), Edit(5)], desiredCount: null, NoNames);

        Assert.Equal([5, 1, 3], config.Cameras.OrderBy(c => c.Position).Select(c => c.Channel));
        Assert.Equal("Cortile", config.Cameras.Single(c => c.Channel == 3).Name);
    }

    [Fact]
    public void Un_numero_di_canali_più_alto_aggiunge_in_fondo_alla_numerazione_con_i_nomi_letti_dal_registratore()
    {
        var config = Config(1, 2);
        var names = new Dictionary<int, string> { [3] = "Retro" };

        CameraListEditor.Apply(config, [Edit(1), Edit(2)], desiredCount: 4, names);

        Assert.Equal([1, 2, 3, 4], config.Cameras.Select(c => c.Channel));
        Assert.Equal(["Retro", "Camera 4"], config.Cameras.Skip(2).Select(c => c.Name));
        Assert.All(config.Cameras.Skip(2), c => Assert.True(c.Enabled));
        Assert.Equal([0, 1, 2, 3], config.Cameras.Select(c => c.Position));
    }

    [Fact]
    public void Un_numero_di_canali_più_basso_toglie_quelli_con_il_numero_più_alto()
    {
        var config = Config(1, 2, 7, 9);

        CameraListEditor.Apply(config, [Edit(1), Edit(2), Edit(7), Edit(9)], desiredCount: 2, NoNames);

        Assert.Equal([1, 2], config.Cameras.Select(c => c.Channel));
    }

    [Fact]
    public void Da_un_elenco_vuoto_il_numero_di_canali_parte_da_uno()
    {
        var config = Config();

        CameraListEditor.Apply(config, [], desiredCount: 3, NoNames);

        Assert.Equal([1, 2, 3], config.Cameras.Select(c => c.Channel));
        Assert.Equal([0, 1, 2], config.Cameras.Select(c => c.Position));
    }

    [Fact]
    public void Il_numero_uguale_all_elenco_o_non_valido_non_cambia_niente()
    {
        var config = Config(1, 4);

        CameraListEditor.Apply(config, [Edit(1), Edit(4)], desiredCount: 2, NoNames);
        CameraListEditor.Apply(config, [Edit(1), Edit(4)], desiredCount: null, NoNames);

        Assert.Equal([1, 4], config.Cameras.Select(c => c.Channel));
    }
}
