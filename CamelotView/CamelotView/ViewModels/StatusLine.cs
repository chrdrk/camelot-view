using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>
/// Una riga di stato a video: il testo e se segnala un errore. Il colore non sta qui: lo
/// sceglie la vista con lo stile <c>Text.Status</c> del tema (rosso quando <see cref="IsError"/>).
/// </summary>
public sealed partial class StatusLine : ObservableObject
{
    public StatusLine() => Text = string.Empty;

    [ObservableProperty]
    public partial string Text { get; private set; }

    [ObservableProperty]
    public partial bool IsError { get; private set; }

    /// <summary>Mostra un testo; <paramref name="error"/> lo segnala come errore.</summary>
    public void Set(string text, bool error = false)
    {
        Text = text;
        IsError = error;
    }
}
