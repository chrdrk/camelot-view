namespace CamelotView.Tests;

/// <summary>
/// Il lettore di sorgenti su cui si reggono i test delle regole del progetto: se sbagliasse a
/// togliere i commenti o a riconoscere le stringhe, quei test guarderebbero il codice sbagliato.
/// </summary>
public class SourceTreeTests
{
    [Fact]
    public void I_commenti_spariscono_e_i_numeri_di_riga_restano()
    {
        var code = "a(); // new Media(x)\n/* player.Stop();\n   ancora */ b();\nc();";

        var clean = SourceTree.CodeOnly(code, keepStrings: true);

        Assert.DoesNotContain("Media", clean, StringComparison.Ordinal);
        Assert.DoesNotContain("Stop", clean, StringComparison.Ordinal);
        Assert.Contains("b();", clean, StringComparison.Ordinal);
        Assert.Equal(code.Count(ch => ch == '\n'), clean.Count(ch => ch == '\n'));
    }

    [Fact]
    public void Le_stringhe_restano_o_vengono_svuotate_a_scelta()
    {
        var code = "Log(\"new Media(x) // non è un commento\"); d();";

        Assert.Contains("non è un commento", SourceTree.CodeOnly(code, keepStrings: true), StringComparison.Ordinal);

        var without = SourceTree.CodeOnly(code, keepStrings: false);
        Assert.Equal("Log(\"\"); d();", without);
    }

    [Theory]
    [InlineData("x = \"a\\\"b // c\"; y();", "x = \"\"; y();")]                       // virgoletta protetta
    [InlineData("x = @\"a\"\"b // c\"; y();", "x = @\"\"; y();")]                      // letterale, virgoletta doppia
    [InlineData("x = \"\"; y(); // via", "x = \"\"; y(); ")]                            // stringa vuota
    [InlineData("x = \"\"\"grezza \"con\" // tutto\"\"\"; y();", "x = \"\"; y();")]       // grezza
    [InlineData("c = '\"'; d = '\\''; e(); // via", "c = '\"'; d = '\\''; e(); ")]        // caratteri
    public void Le_forme_di_stringa_e_carattere_vengono_riconosciute(string code, string expected)
    {
        Assert.Equal(expected, SourceTree.CodeOnly(code, keepStrings: false));
    }

    [Fact]
    public void Una_stringa_letterale_può_andare_a_capo()
    {
        var code = "x = @\"riga uno\n// riga due\"; y();";

        Assert.Equal("x = @\"\"\n; y();", SourceTree.CodeOnly(code, keepStrings: false));
    }
}
