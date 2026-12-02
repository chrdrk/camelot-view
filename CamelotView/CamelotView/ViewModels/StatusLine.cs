using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>
/// A status line on screen: the text and whether it reports an error. The color is not here: the
/// view chooses it with the <c>Text.Status</c> style of the theme (red when <see cref="IsError"/>).
/// </summary>
public sealed partial class StatusLine : ObservableObject
{
    public StatusLine() => Text = string.Empty;

    [ObservableProperty]
    public partial string Text { get; private set; }

    [ObservableProperty]
    public partial bool IsError { get; private set; }

    /// <summary>Shows a text; <paramref name="error"/> marks it as an error.</summary>
    public void Set(string text, bool error = false)
    {
        Text = text;
        IsError = error;
    }
}
