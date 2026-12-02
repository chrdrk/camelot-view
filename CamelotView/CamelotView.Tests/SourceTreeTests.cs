namespace CamelotView.Tests;

/// <summary>
/// The source reader the project rule tests rely on: if it got removing comments or
/// recognizing strings wrong, those tests would look at the wrong code.
/// </summary>
public class SourceTreeTests
{
    [Fact]
    public void Comments_disappear_and_line_numbers_stay()
    {
        var code = "a(); // new Media(x)\n/* player.Stop();\n   ancora */ b();\nc();";

        var clean = SourceTree.CodeOnly(code, keepStrings: true);

        Assert.DoesNotContain("Media", clean, StringComparison.Ordinal);
        Assert.DoesNotContain("Stop", clean, StringComparison.Ordinal);
        Assert.Contains("b();", clean, StringComparison.Ordinal);
        Assert.Equal(code.Count(ch => ch == '\n'), clean.Count(ch => ch == '\n'));
    }

    [Fact]
    public void Strings_stay_or_are_emptied_on_request()
    {
        var code = "Log(\"new Media(x) // non è un commento\"); d();";

        Assert.Contains("non è un commento", SourceTree.CodeOnly(code, keepStrings: true), StringComparison.Ordinal);

        var without = SourceTree.CodeOnly(code, keepStrings: false);
        Assert.Equal("Log(\"\"); d();", without);
    }

    [Theory]
    [InlineData("x = \"a\\\"b // c\"; y();", "x = \"\"; y();")]                       // escaped quote
    [InlineData("x = @\"a\"\"b // c\"; y();", "x = @\"\"; y();")]                      // verbatim, doubled quote
    [InlineData("x = \"\"; y(); // via", "x = \"\"; y(); ")]                            // empty string
    [InlineData("x = \"\"\"grezza \"con\" // tutto\"\"\"; y();", "x = \"\"; y();")]       // raw
    [InlineData("c = '\"'; d = '\\''; e(); // via", "c = '\"'; d = '\\''; e(); ")]        // chars
    public void String_and_char_forms_are_recognized(string code, string expected)
    {
        Assert.Equal(expected, SourceTree.CodeOnly(code, keepStrings: false));
    }

    [Fact]
    public void A_verbatim_string_can_span_lines()
    {
        var code = "x = @\"riga uno\n// riga due\"; y();";

        Assert.Equal("x = @\"\"\n; y();", SourceTree.CodeOnly(code, keepStrings: false));
    }
}
