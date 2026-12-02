using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>Le disposizioni con nome: fotografare lo stato delle telecamere e richiamarlo.</summary>
public class LayoutPresetsTests
{
    private static AppConfig Config()
    {
        var config = new AppConfig
        {
            Cameras =
            [
                new CameraConfig { Channel = 1, Position = 0 },
                new CameraConfig { Channel = 2, Position = 1, Enabled = false },
                new CameraConfig { Channel = 5, Position = 2 },
            ]
        };
        config.Layout.FocusCamera = 5;
        return config;
    }

    [Fact]
    public void La_fotografia_prende_posizioni_visibilità_e_telecamera_principale()
    {
        var preset = LayoutPresets.Capture(Config(), "Giorno", "focus");

        Assert.Equal(("Giorno", "focus", 5), (preset.Name, preset.LayoutType, preset.FocusCamera));
        Assert.Equal(new Dictionary<int, int> { [1] = 0, [2] = 1, [5] = 2 }, preset.Positions);
        Assert.Equal([2], preset.HiddenChannels);
    }

    [Fact]
    public void Richiamare_una_disposizione_rimette_tutto_com_era()
    {
        var config = Config();
        var preset = LayoutPresets.Capture(config, "Giorno", "focus");

        // l'utente sposta, nasconde e cambia la principale
        (config.Cameras[0].Position, config.Cameras[2].Position) = (2, 0);
        config.Cameras[0].Enabled = false;
        config.Cameras[1].Enabled = true;
        config.Layout.FocusCamera = 1;
        Assert.False(LayoutPresets.Matches(config, preset));

        LayoutPresets.Apply(config, preset);

        Assert.True(LayoutPresets.Matches(config, preset));
        Assert.Equal([0, 1, 2], config.Cameras.Select(c => c.Position));
        Assert.Equal([true, false, true], config.Cameras.Select(c => c.Enabled));
        Assert.Equal(5, config.Layout.FocusCamera);
    }

    [Fact]
    public void Le_telecamere_aggiunte_dopo_restano_come_sono()
    {
        var config = Config();
        var preset = LayoutPresets.Capture(config, "Giorno", "grid");
        config.Cameras.Add(new CameraConfig { Channel = 9, Position = 3, Enabled = false });

        LayoutPresets.Apply(config, preset);

        var added = config.Cameras.Single(c => c.Channel == 9);
        Assert.Equal((3, false), (added.Position, added.Enabled));
        Assert.True(LayoutPresets.Matches(config, preset));       // una telecamera in più non la rende diversa
    }

    [Fact]
    public void Salvare_con_un_nome_già_usato_sostituisce_e_tiene_il_nome_com_era_scritto()
    {
        var config = Config();
        LayoutPresets.Save(config, "Giorno", "grid");
        config.Layout.FocusCamera = 1;

        var saved = LayoutPresets.Save(config, "GIORNO", "focus");

        var only = Assert.Single(config.LayoutPresets);
        Assert.Same(saved, only);
        Assert.Equal(("Giorno", "focus", 1), (only.Name, only.LayoutType, only.FocusCamera));
    }

    [Fact]
    public void La_ricerca_per_nome_non_distingue_le_maiuscole_e_i_nomi_escono_in_ordine()
    {
        var config = Config();
        LayoutPresets.Save(config, "notte", "grid");
        LayoutPresets.Save(config, "Giorno", "grid");

        Assert.NotNull(LayoutPresets.Find(config, "NOTTE"));
        Assert.Null(LayoutPresets.Find(config, "sera"));
        Assert.Null(LayoutPresets.Find(config, null));
        Assert.Equal(["Giorno", "notte"], LayoutPresets.Names(config));
    }
}
