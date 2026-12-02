using CamelotView.ViewModels;

namespace CamelotView.Tests;

/// <summary>The active view of the main window and the rules for changing it.</summary>
public class NavigationViewModelTests
{
    [Fact]
    public void It_starts_from_live_view()
    {
        Assert.Equal(AppView.Live, new NavigationViewModel().CurrentView);
    }

    [Fact]
    public void A_change_says_where_it_leaves_from_and_where_it_enters()
    {
        var nav = new NavigationViewModel();

        Assert.Equal(new ViewChange(AppView.Live, AppView.Recordings), nav.Navigate(AppView.Recordings));
        Assert.Equal(AppView.Recordings, nav.CurrentView);

        Assert.Equal(new ViewChange(AppView.Recordings, AppView.Device), nav.Navigate(AppView.Device));
        Assert.Equal(AppView.Device, nav.CurrentView);
    }

    [Fact]
    public void The_view_already_active_changes_nothing()
    {
        // This is what makes the events of the side bar aligned from code harmless
        var nav = new NavigationViewModel();
        Assert.Null(nav.Navigate(AppView.Live));

        nav.Navigate(AppView.Settings);
        Assert.Null(nav.Navigate(AppView.Settings));
        Assert.Equal(AppView.Settings, nav.CurrentView);
    }

    [Fact]
    public void The_model_announces_when_the_view_changes()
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
    public void Function_keys_lead_to_the_views(int key, AppView expected)
    {
        Assert.Equal(expected, NavigationViewModel.ViewForFunctionKey(key, fullscreen: false));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void In_full_screen_function_keys_do_not_change_view(int key)
    {
        Assert.Null(NavigationViewModel.ViewForFunctionKey(key, fullscreen: true));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void Other_keys_lead_nowhere(int key)
    {
        Assert.Null(NavigationViewModel.ViewForFunctionKey(key, fullscreen: false));
    }

    [Theory]
    [InlineData(AppView.Recordings)]
    [InlineData(AppView.Device)]
    [InlineData(AppView.Settings)]
    [InlineData(AppView.Layouts)]
    public void Full_screen_brings_back_to_live_view(AppView from)
    {
        var nav = new NavigationViewModel();
        nav.Navigate(from);

        Assert.Equal(AppView.Live, nav.ViewForFullscreen());
    }

    [Fact]
    public void From_live_view_full_screen_does_not_change_view()
    {
        Assert.Null(new NavigationViewModel().ViewForFullscreen());
    }

    [Fact]
    public void Leaving_settings_returns_to_live_view()
    {
        var nav = new NavigationViewModel();
        nav.Navigate(AppView.Settings);

        Assert.Equal(new ViewChange(AppView.Settings, AppView.Live), nav.Navigate(NavigationViewModel.ViewAfterSettings));
    }

    [Fact]
    public void Every_view_without_video_has_its_caption()
    {
        Assert.Equal("Registrazioni: ricerca in sola lettura sull'NVR", NavigationViewModel.Caption(AppView.Recordings));
        Assert.Equal("Dispositivo: stato e configurazione dell'NVR in sola lettura", NavigationViewModel.Caption(AppView.Device));
        Assert.Equal("Impostazioni", NavigationViewModel.Caption(AppView.Settings));
        Assert.Equal("Disposizioni: forme, telecamere e barra del dal vivo", NavigationViewModel.Caption(AppView.Layouts));
        Assert.Equal(string.Empty, NavigationViewModel.Caption(AppView.Live));
    }
}
