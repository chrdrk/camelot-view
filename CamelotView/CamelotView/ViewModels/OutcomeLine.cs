using CommunityToolkit.Mvvm.ComponentModel;

namespace CamelotView.ViewModels;

/// <summary>
/// L'esito di un'operazione a video: il testo e se è riuscita, fallita o ancora in corso. Come
/// <see cref="StatusLine"/>, ma con tre stati: il colore lo sceglie la vista con lo stile
/// <c>Text.Outcome</c> del tema (verde riuscito, rosso fallito, normale in corso).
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

    /// <summary>Operazione in corso (o testo neutro).</summary>
    public void Progress(string text) => Set(text, error: false, success: false);

    public void Succeeded(string text) => Set(text, error: false, success: true);

    public void Failed(string text) => Set(text, error: true, success: false);

    /// <summary>Aggiunge in fondo, senza cambiare l'esito.</summary>
    public void Append(string text) => Text += text;

    public void Clear() => Progress(string.Empty);

    private void Set(string text, bool error, bool success)
    {
        Text = text;
        IsError = error;
        IsSuccess = success;
    }
}
