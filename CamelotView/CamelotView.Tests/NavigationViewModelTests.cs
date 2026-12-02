using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>La vista attiva della finestra principale e le regole per cambiarla.</summary>
public class NavigationViewModelTests
{
    [Fact]
    public void Si_parte_dal_dal_vivo()
    {
        Assert.Equal(AppView.Live, new NavigationViewModel().CurrentView);
    }

    [Fact]
    public void Un_cambio_dice_da_dove_si_esce_e_dove_si_entra()
    {
        var nav = new NavigationViewModel();

        Assert.Equal(new ViewChange(AppView.Live, AppView.Recordings), nav.Navigate(AppView.Recordings));
        Assert.Equal(AppView.Recordings, nav.CurrentView);

        Assert.Equal(new ViewChange(AppView.Recordings, AppView.Device), nav.Navigate(AppView.Device));
        Assert.Equal(AppView.Device, nav.CurrentView);
    }

    [Fact]
    public void La_vista_in_cui_si_è_già_non_cambia_niente()
    {
        // È ciò che rende innocui gli eventi della barra laterale allineata dal codice
        var nav = new NavigationViewModel();
        Assert.Null(nav.Navigate(AppView.Live));

        nav.Navigate(AppView.Settings);
        Assert.Null(nav.Navigate(AppView.Settings));
        Assert.Equal(AppView.Settings, nav.CurrentView);
    }

    [Fact]
    public void Il_modello_avvisa_quando_cambia_la_vista()
    {
        var nav = new NavigationViewModel();
        var changed = new List<string?>();
        nav.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        nav.Navigate(AppView.Live);
        nav.Navigate(AppView.Device);

        Assert.Equal([nameof(NavigationViewModel.CurrentView)], changed);
    }

    [Theory]
    [InlineData(1, AppView.Live)]
    [InlineData(2, AppView.Recordings)]
    [InlineData(3, AppView.Settings)]
    [InlineData(4, AppView.Device)]
    [InlineData(5, AppView.Layouts)]
    public void I_tasti_funzione_portano_alle_viste(int key, AppView expected)
    {
        Assert.Equal(expected, NavigationViewModel.ViewForFunctionKey(key, fullscreen: false));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void A_tutto_schermo_i_tasti_funzione_non_cambiano_vista(int key)
    {
        Assert.Null(NavigationViewModel.ViewForFunctionKey(key, fullscreen: true));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void Gli_altri_tasti_non_portano_da_nessuna_parte(int key)
    {
        Assert.Null(NavigationViewModel.ViewForFunctionKey(key, fullscreen: false));
    }

    [Theory]
    [InlineData(AppView.Recordings)]
    [InlineData(AppView.Device)]
    [InlineData(AppView.Settings)]
    [InlineData(AppView.Layouts)]
    public void Il_tutto_schermo_riporta_al_dal_vivo(AppView from)
    {
        var nav = new NavigationViewModel();
        nav.Navigate(from);

        Assert.Equal(AppView.Live, nav.ViewForFullscreen());
    }

    [Fact]
    public void Dal_dal_vivo_il_tutto_schermo_non_cambia_vista()
    {
        Assert.Null(new NavigationViewModel().ViewForFullscreen());
    }

    [Fact]
    public void Uscendo_dalle_impostazioni_si_torna_al_dal_vivo()
    {
        var nav = new NavigationViewModel();
        nav.Navigate(AppView.Settings);

        Assert.Equal(new ViewChange(AppView.Settings, AppView.Live), nav.Navigate(NavigationViewModel.ViewAfterSettings));
    }

    [Fact]
    public void Ogni_vista_senza_video_ha_la_sua_scritta()
    {
        Assert.Equal("Registrazioni: ricerca in sola lettura sull'NVR", NavigationViewModel.Caption(AppView.Recordings));
        Assert.Equal("Dispositivo: stato e configurazione dell'NVR in sola lettura", NavigationViewModel.Caption(AppView.Device));
        Assert.Equal("Impostazioni", NavigationViewModel.Caption(AppView.Settings));
        Assert.Equal("Disposizioni: forme, telecamere e barra del dal vivo", NavigationViewModel.Caption(AppView.Layouts));
        Assert.Equal(string.Empty, NavigationViewModel.Caption(AppView.Live));
    }
}
