using System.Text.RegularExpressions;

namespace CamelotView.Tests;

/// <summary>
/// The localization rule of CLAUDE.md, checked on the XAML sources: every text a user can see
/// or hear from a screen reader comes from a text class (<c>{x:Static loc:&lt;Area&gt;Text.Key}</c>)
/// or from a binding, never from a literal written in the view. A literal would show the same
/// words in every language. Like the other rule tests it reads the text of the sources (comments
/// excluded), not their meaning: it recognizes the attributes and elements that carry texts in
/// this project.
/// </summary>
public partial class LocalizationRulesTests
{
    /// <summary>
    /// Literals that are the same in every language, with the reason. Each entry names the view
    /// it is allowed in. An entry that no longer occurs makes the test fail: remove it.
    /// </summary>
    private static readonly (string File, string Text, string Reason)[] AllowedLiterals =
    [
        ("Controls/SettingsPanel.xaml", "NVR", "acronym used as the tab header in both languages"),
        ("Controls/DeviceView.xaml", "MAC", "acronym used as a column header in both languages"),
        ("MainWindow.xaml", "NVR", "placeholder of the status bar, replaced from code before the window is shown"),
        ("Controls/CameraPanel.xaml", "Camera", "placeholder of the tile title, replaced by the camera name from code"),
    ];

    /// <summary>Attributes that hold a text: <c>Content</c>, <c>Text</c>, <c>Header</c>, <c>ToolTip</c>, <c>Title</c> (also as <c>Owner.Property</c>) and the accessible name and help.</summary>
    [GeneratedRegex(@"(?<=\s)(?<name>(?:\w+\.)?(?:Content|Text|Header|ToolTip|Title)|AutomationProperties\.(?:Name|HelpText))\s*=\s*""(?<value>[^""]*)""")]
    private static partial Regex TextAttribute();

    /// <summary>A style setter that gives one of those properties a value.</summary>
    [GeneratedRegex(@"<Setter\s+Property\s*=\s*""(?<name>(?:\w+\.)?(?:Content|Text|Header|ToolTip|Title|Name|HelpText))""\s+Value\s*=\s*""(?<value>[^""]*)""")]
    private static partial Regex TextSetter();

    /// <summary>Text between two tags: the content of a <c>TextBlock</c>, a <c>Run</c> or any other element.</summary>
    [GeneratedRegex(@">(?<value>[^<>]+)<")]
    private static partial Regex TextNode();

    /// <summary>A word: three or more letters, not part of a longer run of letters and digits (so not "ACC" in "#B4007ACC").</summary>
    [GeneratedRegex(@"(?<![\p{L}\p{N}])\p{L}{3,}(?![\p{L}\p{N}])")]
    private static partial Regex Word();

    [GeneratedRegex(@"^#[0-9A-Fa-f]{3,8}$")]
    private static partial Regex HexColor();

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex XamlComment();

    /// <summary>The XAML without comments, with their line breaks kept so the line numbers stay those of the file.</summary>
    private static string WithoutComments(string xaml) =>
        XamlComment().Replace(xaml, m => new string('\n', m.Value.Count(c => c == '\n')));

    /// <summary>
    /// The text a user would read, or null when the value is not a literal: a markup extension
    /// (<c>{x:Static …}</c>, <c>{Binding …}</c>, <c>{StaticResource …}</c>) is fine, while the
    /// escape <c>{}</c> starts a literal.
    /// </summary>
    private static string? Literal(string value)
    {
        if (value.StartsWith("{}", StringComparison.Ordinal)) return value[2..];
        return value.StartsWith('{') ? null : value;
    }

    private static bool HasWord(string text) => !HexColor().IsMatch(text.Trim()) && Word().IsMatch(text);

    /// <summary>Every literal text with a word in the views: file, line and text.</summary>
    private static List<(string File, int Line, string Text)> LiteralTexts()
    {
        var found = new List<(string, int, string)>();
        foreach (var file in SourceTree.AppXaml())
        {
            var xaml = WithoutComments(file.Text);
            var matches = TextAttribute().Matches(xaml).Concat(TextSetter().Matches(xaml)).Concat(TextNode().Matches(xaml));
            foreach (var m in matches)
            {
                var group = m.Groups["value"];
                if (Literal(group.Value) is not string text || !HasWord(text)) continue;
                found.Add((file.Path, xaml.AsSpan(0, group.Index).Count('\n') + 1, text.Trim()));
            }
        }
        return found;
    }

    private static bool IsAllowed((string File, int Line, string Text) literal) =>
        AllowedLiterals.Any(a => a.File == literal.File && a.Text == literal.Text);

    /// <summary>
    /// No text attribute, style setter or element content in the views holds a literal with a word
    /// of three or more letters: texts come from the text classes or from a binding.
    /// </summary>
    [Fact]
    public void Views_take_their_texts_from_the_text_classes()
    {
        var literals = LiteralTexts().Where(l => !IsAllowed(l))
            .Select(l => $"{l.File}:{l.Line}: «{l.Text}»").ToList();

        Assert.True(literals.Count == 0,
            "Texts written as literals in the views: move each one to the text class of its area " +
            "(Localization/<Area>Text.cs with both .resx files) and use {x:Static loc:<Area>Text.Key}. " +
            "If it is the same in every language (an acronym, a placeholder replaced from code), add it " +
            $"to {nameof(AllowedLiterals)} with the reason." + Environment.NewLine + string.Join(Environment.NewLine, literals));
    }

    /// <summary>The allowlist stays short: an entry whose literal is gone is removed.</summary>
    [Fact]
    public void Every_allowed_literal_is_still_used()
    {
        var literals = LiteralTexts();
        var stale = AllowedLiterals.Where(a => !literals.Any(l => l.File == a.File && l.Text == a.Text))
            .Select(a => $"{a.File}: «{a.Text}»").ToList();

        Assert.True(stale.Count == 0,
            $"Entries of {nameof(AllowedLiterals)} that no longer occur: remove them." +
            Environment.NewLine + string.Join(Environment.NewLine, stale));
    }

    /// <summary>The rule recognizes the forms it is meant to catch, and lets the others through.</summary>
    [Theory]
    [InlineData("""<Button Content="Salva"/>""", true)]
    [InlineData("""<TextBlock Text="Nessun risultato" />""", true)]
    [InlineData("""<TabItem Header="Cameras">""", true)]
    [InlineData("""<Button ToolTipService.ToolTip="Opens the folder"/>""", true)]
    [InlineData("""<Image AutomationProperties.Name="Logo"/>""", true)]
    [InlineData("""<Setter Property="ToolTip" Value="Close"/>""", true)]
    [InlineData("""<TextBlock>Two words</TextBlock>""", true)]
    [InlineData("""<TextBlock Text="{}{0} items"/>""", true)]
    [InlineData("""<Button Content="{x:Static loc:CommonText.Ok}"/>""", false)]
    [InlineData("""<TextBlock Text="{Binding Name}"/>""", false)]
    [InlineData("""<TextBlock Text="{}{0:0} %"/>""", false)]
    [InlineData("""<Button Content="▾" ToolTip="x2"/>""", false)]
    [InlineData("""<TextBlock x:Name="StatusText" TextAlignment="Center"/>""", false)]
    [InlineData("""<Color x:Key="Accent">#B4007ACC</Color>""", false)]
    [InlineData("""<!-- <Button Content="Salva"/> -->""", false)]
    public void The_rule_recognizes_literal_texts(string xaml, bool literal)
    {
        var text = WithoutComments(xaml);
        var values = TextAttribute().Matches(text).Concat(TextSetter().Matches(text)).Concat(TextNode().Matches(text))
            .Select(m => Literal(m.Groups["value"].Value)).OfType<string>();

        Assert.Equal(literal, values.Any(HasWord));
    }
}
