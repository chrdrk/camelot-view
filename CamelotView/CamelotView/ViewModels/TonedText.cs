namespace CamelotView.ViewModels;

/// <summary>
/// The tone of a text on screen: a datum, not a color. The <c>Text.Tone</c> style of the theme
/// turns it into a color (Primary = prominent text, Muted = gray, Success = green,
/// Warning = yellow, Danger = red).
/// </summary>
public enum TextTone
{
    Primary,
    Muted,
    Success,
    Warning,
    Danger,
}

/// <summary>A text with its tone: the view shows it with the <c>Text.Tone</c> style.</summary>
public sealed record TonedText(string Text, TextTone Tone)
{
    public static TonedText Empty { get; } = new(string.Empty, TextTone.Primary);
}
