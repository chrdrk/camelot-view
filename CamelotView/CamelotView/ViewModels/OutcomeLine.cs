using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>
/// The outcome of an operation on screen: the text and whether it succeeded, failed or is still running. Like
/// <see cref="StatusLine"/>, but with three states: the view chooses the color with the
/// <c>Text.Outcome</c> style of the theme (green succeeded, red failed, normal running).
/// </summary>
public sealed partial class OutcomeLine : ObservableObject
{
    public OutcomeLine() => Text = string.Empty;

    [ObservableProperty]
    public partial string Text { get; private set; }

    [ObservableProperty]
    public partial bool IsError { get; private set; }

    [ObservableProperty]
    public partial bool IsSuccess { get; private set; }

    /// <summary>Operation running (or neutral text).</summary>
    public void Progress(string text) => Set(text, error: false, success: false);

    public void Succeeded(string text) => Set(text, error: false, success: true);

    public void Failed(string text) => Set(text, error: true, success: false);

    /// <summary>Appends at the end, without changing the outcome.</summary>
    public void Append(string text) => Text += text;

    public void Clear() => Progress(string.Empty);

    private void Set(string text, bool error, bool success)
    {
        Text = text;
        IsError = error;
        IsSuccess = success;
    }
}
