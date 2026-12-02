using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Text.RegularExpressions;
using CamelotView.Localization;

namespace CamelotView.Tests;

/// <summary>
/// The text classes (<c>CamelotView.Localization.*Text</c>) and their resources agree: every
/// property has its text in English (neutral resources) and in Italian (satellite), with no key
/// left over, no empty value, the same placeholders in both languages, and the property really
/// returns the text of the interface language. Found by reflection: a new text class is checked
/// without touching this file.
/// </summary>
public partial class LocalizationTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    /// <summary>The public static classes of the localization namespace whose name ends in «Text».</summary>
    private static List<Type> TextClasses() =>
        typeof(CommonText).Assembly.GetTypes()
            .Where(t => t.Namespace == "CamelotView.Localization" && t.IsPublic && t.IsAbstract && t.IsSealed
                        && t.Name.EndsWith("Text", StringComparison.Ordinal))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();

    public static TheoryData<string> TextClassNames()
    {
        var data = new TheoryData<string>();
        foreach (var type in TextClasses()) data.Add(type.Name);
        return data;
    }

    private static Type TextClass(string name) => TextClasses().Single(t => t.Name == name);

    private static List<PropertyInfo> TextProperties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Static).Where(p => p.PropertyType == typeof(string)).ToList();

    /// <summary>The texts of one language only, without falling back to another (a key missing in Italian must show).</summary>
    private static Dictionary<string, string> Texts(Type type, CultureInfo culture)
    {
        var resources = new ResourceManager(type);
        var set = resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false);
        Assert.True(set != null, $"{type.Name}: no resources for «{culture.Name}» (missing {type.Name}{(culture.Name.Length > 0 ? "." + culture.Name : "")}.resx, or not built into the assembly)");
        return set.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => e.Value as string ?? "", StringComparer.Ordinal);
    }

    private static Dictionary<string, string> NeutralTexts(Type type) => Texts(type, CultureInfo.InvariantCulture);

    private static Dictionary<string, string> ItalianTexts(Type type) => Texts(type, TestCulture.Italian);

    private static string Report(IEnumerable<string> lines) => Environment.NewLine + string.Join(Environment.NewLine, lines);

    [Fact]
    public void The_text_classes_are_found()
    {
        Assert.Contains(typeof(CommonText), TextClasses());
    }

    [Fact]
    public void English_is_the_neutral_language()
    {
        var attribute = typeof(CommonText).Assembly.GetCustomAttribute<NeutralResourcesLanguageAttribute>();
        Assert.Equal("en", attribute?.CultureName);
    }

    [Theory]
    [MemberData(nameof(TextClassNames))]
    public void Every_property_has_a_text_in_both_languages_and_no_text_is_left_over(string className)
    {
        var type = TextClass(className);
        var properties = TextProperties(type).Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var problems = new List<string>();

        foreach (var (language, texts) in new[] { ("English", NeutralTexts(type)), ("Italian", ItalianTexts(type)) })
        {
            problems.AddRange(properties.Where(p => !texts.ContainsKey(p)).Order(StringComparer.Ordinal)
                .Select(p => $"{className}.{p}: no {language} text"));
            problems.AddRange(texts.Keys.Where(k => !properties.Contains(k)).Order(StringComparer.Ordinal)
                .Select(k => $"{className}.{k}: {language} text without a property"));
            problems.AddRange(texts.Where(t => string.IsNullOrWhiteSpace(t.Value)).Select(t => t.Key).Order(StringComparer.Ordinal)
                .Select(k => $"{className}.{k}: empty {language} text"));
        }

        Assert.True(problems.Count == 0, "Text classes and resources do not agree:" + Report(problems));
    }

    /// <summary>
    /// A placeholder of a composite format string: <c>{0}</c>, <c>{1,5}</c>, <c>{2:0.0}</c>. Escaped
    /// braces (<c>{{</c>, <c>}}</c>) are matched separately so they are not taken for one.
    /// </summary>
    [GeneratedRegex(@"\{\{|\}\}|\{(\d+(?:\s*,\s*-?\d+)?(?::[^{}]*)?)\}")]
    private static partial Regex Placeholder();

    private static List<string> Placeholders(string text) =>
        Placeholder().Matches(text).Where(m => m.Groups[1].Success).Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal).ToList();

    [Theory]
    [MemberData(nameof(TextClassNames))]
    public void Both_languages_have_the_same_placeholders_and_format_without_errors(string className)
    {
        var type = TextClass(className);
        var english = NeutralTexts(type);
        var italian = ItalianTexts(type);
        var problems = new List<string>();

        foreach (var key in english.Keys.Intersect(italian.Keys).Order(StringComparer.Ordinal))
        {
            var inEnglish = Placeholders(english[key]);
            var inItalian = Placeholders(italian[key]);
            if (!inEnglish.SequenceEqual(inItalian))
                problems.Add($"{className}.{key}: English has {{{string.Join("} {", inEnglish)}}}, Italian has {{{string.Join("} {", inItalian)}}}");

            // A text with placeholders must also be a valid format string (no lone brace)
            if (inEnglish.Count == 0) continue;
            var arguments = new object[inEnglish.Max(p => int.Parse(p.Split(',', ':')[0], CultureInfo.InvariantCulture)) + 1];
            Array.Fill(arguments, 1);
            foreach (var (language, text) in new[] { ("English", english[key]), ("Italian", italian[key]) })
            {
                try { _ = string.Format(CultureInfo.InvariantCulture, text, arguments); }
                catch (FormatException ex) { problems.Add($"{className}.{key}: {language} text is not a valid format string ({ex.Message})"); }
            }
        }

        Assert.True(problems.Count == 0, "Placeholders differ between the languages:" + Report(problems));
    }

    [Theory]
    [MemberData(nameof(TextClassNames))]
    public void Every_property_returns_the_text_of_the_interface_language(string className)
    {
        var type = TextClass(className);
        var problems = new List<string>();
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var (culture, texts) in new[] { (TestCulture.Italian, ItalianTexts(type)), (English, NeutralTexts(type)) })
            {
                // Only this thread: the default of the process stays Italian for the other tests
                CultureInfo.CurrentUICulture = culture;
                foreach (var property in TextProperties(type))
                {
                    var actual = (string?)property.GetValue(null);
                    if (!texts.TryGetValue(property.Name, out var expected) || actual != expected)
                        problems.Add($"{className}.{property.Name} under «{culture.Name}»: returns «{actual}», the resources say «{expected}»");
                }
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }

        Assert.True(problems.Count == 0, "Properties that do not return their resource text:" + Report(problems));
    }

    [Fact]
    public void Under_a_language_without_resources_the_texts_are_English()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal("Cancel", CommonText.Cancel);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("it-CH");
            Assert.Equal("Annulla", CommonText.Cancel);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void A_missing_key_gives_the_key_itself()
    {
        var resources = new ResourceManager(typeof(CommonText));

        Assert.Equal("NoSuchText", TextLookup.Get(resources, "NoSuchText"));
        Assert.Equal("NoSuchText", TextLookup.Get(new ResourceManager("CamelotView.Localization.NoSuchClass", typeof(CommonText).Assembly), "NoSuchText"));
    }

    [Fact]
    public async Task The_test_process_runs_in_Italian_on_every_thread()
    {
        Assert.Equal("it", CultureInfo.CurrentUICulture.Name);
        Assert.Equal("it", CultureInfo.DefaultThreadCurrentUICulture?.Name);
        Assert.Equal("Annulla", CommonText.Cancel);

        Assert.Equal("Annulla", await Task.Run(() => CommonText.Cancel));

        string? onSta = null;
        UiThread.RunSta(() => onSta = CommonText.Cancel);
        Assert.Equal("Annulla", onSta);
    }
}
