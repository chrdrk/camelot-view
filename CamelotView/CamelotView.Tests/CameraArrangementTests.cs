using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.Tests;

/// <summary>Lo scambio di due telecamere nella disposizione, trascinando un riquadro o dal menu.</summary>
public class CameraArrangementTests
{
    private static AppConfig Config(int focus = 1)
    {
        var config = new AppConfig
        {
            Cameras =
            [
                new CameraConfig { Channel = 1, Name = "Ingresso", Position = 0 },
                new CameraConfig { Channel = 2, Name = "Cortile", Position = 1 },
                new CameraConfig { Channel = 5, Name = "Retro", Position = 2 },
            ]
        };
        config.Layout.FocusCamera = focus;
        return config;
    }

    private static int[] Order(AppConfig config) => config.Cameras.OrderBy(c => c.Position).Select(c => c.Channel).ToArray();

    [Fact]
    public void In_una_griglia_le_due_telecamere_si_scambiano_di_posto()
    {
        var config = Config();

        var result = CameraArrangement.Exchange(config, hasMainCamera: false, source: 1, target: 5);

        Assert.Equal(ArrangementChange.Swapped, result.Change);
        Assert.Equal([5, 2, 1], Order(config));
        Assert.Equal(("Ingresso", "Retro"), (result.FirstName, result.SecondName));
        Assert.Equal(1, config.Layout.FocusCamera);        // in griglia la principale non c'entra
    }

    [Fact]
    public void Portare_una_telecamera_sulla_principale_la_rende_principale()
    {
        var config = Config(focus: 1);

        var result = CameraArrangement.Exchange(config, hasMainCamera: true, source: 5, target: 1);

        Assert.Equal(ArrangementChange.FocusChanged, result.Change);
        Assert.Equal(5, result.FocusCamera);
        Assert.Equal(5, config.Layout.FocusCamera);
        Assert.Equal([1, 2, 5], Order(config));            // le posizioni restano
    }

    [Fact]
    public void Lo_scambio_con_la_principale_vale_in_tutti_e_due_i_versi()
    {
        // Portare la principale su una piccola, o la piccola sulla principale: la piccola diventa principale
        var fromMain = Config(focus: 1);
        var toMain = Config(focus: 1);

        Assert.Equal(2, CameraArrangement.Exchange(fromMain, true, source: 1, target: 2).FocusCamera);
        Assert.Equal(5, CameraArrangement.Exchange(toMain, true, source: 5, target: 1).FocusCamera);
        Assert.Equal(2, fromMain.Layout.FocusCamera);
        Assert.Equal(5, toMain.Layout.FocusCamera);
        Assert.Equal([1, 2, 5], Order(fromMain));          // le posizioni restano
    }

    [Fact]
    public void Due_telecamere_secondarie_si_scambiano_anche_con_una_principale()
    {
        var config = Config(focus: 1);

        var result = CameraArrangement.Exchange(config, hasMainCamera: true, source: 2, target: 5);

        Assert.Equal(ArrangementChange.Swapped, result.Change);
        Assert.Equal([1, 5, 2], Order(config));
        Assert.Equal(1, config.Layout.FocusCamera);
    }

    [Theory]
    [InlineData(1, 9)]      // la seconda non esiste
    [InlineData(9, 1)]      // la prima non esiste
    [InlineData(2, 2)]      // la stessa telecamera
    public void Uno_scambio_impossibile_non_tocca_niente(int source, int target)
    {
        var config = Config(focus: 5);

        var result = CameraArrangement.Exchange(config, hasMainCamera: false, source, target);

        Assert.Equal(ArrangementChange.None, result.Change);
        Assert.Equal([1, 2, 5], Order(config));
        Assert.Equal(5, config.Layout.FocusCamera);
    }
}
