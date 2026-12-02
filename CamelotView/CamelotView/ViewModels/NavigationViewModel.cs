using CamelotView.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>Main views of the application, selected from the side bar.</summary>
public enum AppView
{
    Live,
    Recordings,
    Device,
    Settings,
    Layouts
}

/// <summary>A decided view change: which one is left, which one is entered.</summary>
public sealed record ViewChange(AppView From, AppView To);

/// <summary>
/// The active view of the main window and the rules to change it. The actual change (stopping
/// the motion, closing the tiles, opening the other view, reopening the motion once the TEARDOWNs
/// are done) is an ordered sequence and the window runs it; here it is decided which view and whether
/// to change. A request for the view already shown changes nothing: so the side bar,
/// aligned from code, can fire its events without effects.
///
/// Created and used from the UI thread.
/// </summary>
public sealed partial class NavigationViewModel : ObservableObject
{
    /// <summary>The view on screen. At start-up it is the live view.</summary>
    [ObservableProperty]
    public partial AppView CurrentView { get; private set; }

    /// <summary>
    /// Asks to switch to a view. Returns the change to run, or null if already there;
    /// from here on <see cref="CurrentView"/> is the new view.
    /// </summary>
    public ViewChange? Navigate(AppView target)
    {
        if (target == CurrentView) return null;
        var change = new ViewChange(CurrentView, target);
        CurrentView = target;
        return change;
    }

    /// <summary>
    /// The view of a function key (F1 live view, F2 recordings, F3 settings, F4
    /// device, F5 layouts), or null. In full screen the side bar is hidden and the keys do not change
    /// view: the user would be left without controls.
    /// </summary>
    /// <param name="number">The number of the function key (1 for F1).</param>
    /// <param name="fullscreen">True if the window is in full screen.</param>
    public static AppView? ViewForFunctionKey(int number, bool fullscreen) => fullscreen ? null : number switch
    {
        1 => AppView.Live,
        2 => AppView.Recordings,
        3 => AppView.Settings,
        4 => AppView.Device,
        5 => AppView.Layouts,
        _ => null
    };

    /// <summary>Entering full screen: full screen makes sense only on the live view. Null if already there.</summary>
    public AppView? ViewForFullscreen() => CurrentView == AppView.Live ? null : AppView.Live;

    /// <summary>Leaving the Settings, by saving or cancelling, goes back to the live view.</summary>
    public static AppView ViewAfterSettings => AppView.Live;

    /// <summary>
    /// The status bar caption when entering a view without video. For the live view it is empty:
    /// there the layout just applied writes it.
    /// </summary>
    public static string Caption(AppView view) => view switch
    {
        AppView.Recordings => LiveText.CaptionRecordings,
        AppView.Device => LiveText.CaptionDevice,
        AppView.Settings => LiveText.CaptionSettings,
        AppView.Layouts => LiveText.CaptionLayouts,
        _ => string.Empty
    };
}
