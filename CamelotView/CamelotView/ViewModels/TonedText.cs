namespace CamelotView.ViewModels;

/// <summary>
/// Il tono di un testo a video: un dato, non un colore. Lo traduce in colore lo stile
/// <c>Text.Tone</c> del tema (Primary = testo in evidenza, Muted = grigio, Success = verde,
/// Warning = giallo, Danger = rosso).
/// </summary>
public enum TextTone
{
    Primary,
    Muted,
    Success,
    Warning,
    Danger,
}

/// <summary>Un testo con il suo tono: la vista lo mostra con lo stile <c>Text.Tone</c>.</summary>
public sealed record TonedText(string Text, TextTone Tone)
{
    public static TonedText Empty { get; } = new(string.Empty, TextTone.Primary);
}
