using System.Text.RegularExpressions;

namespace CamelotView.Tests;

/// <summary>
/// Cosa non deve entrare nel repository, verificato sui file: indirizzi di un impianto vero e
/// indirizzi fisici di dispositivi. Non sostituisce la ricerca dei segreti (gitleaks): copre
/// ciò che un cercatore di password non guarda.
/// </summary>
public partial class RepositoryContentTests
{
    private static readonly string[] TextExtensions =
        [".cs", ".xaml", ".resx", ".md", ".py", ".json", ".csproj", ".sln", ".props", ".targets", ".manifest", ".yml", ".yaml", ".txt"];

    /// <summary>File locali, esclusi dal repository, che possono trovarsi nella cartella di chi sviluppa.</summary>
    private static bool IsLocalOnly(SourceFile f) =>
        f.Path.EndsWith(".local.md", StringComparison.OrdinalIgnoreCase)
        || f.Path.StartsWith(".claude/", StringComparison.Ordinal)
        || (f.Path.StartsWith("tools/", StringComparison.Ordinal) && f.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase));

    private static List<SourceFile> RepositoryText() =>
        SourceTree.Files(SourceTree.RepositoryDir, TextExtensions).Where(f => !IsLocalOnly(f)).ToList();

    [GeneratedRegex(@"(?<![\d.])(192\.168|10\.\d{1,3}|172\.(1[6-9]|2\d|3[01]))\.\d{1,3}\.\d{1,3}(?![\d.])")]
    private static partial Regex PrivateAddress();

    /// <summary>Gli indirizzi di rete locale che compaiono come esempio nei testi per l'utente.</summary>
    private static readonly string[] ExampleAddresses = ["192.168.1.50", "192.168.1.100"];

    /// <summary>
    /// Un indirizzo di rete locale in un file è quasi sempre quello dell'impianto di chi ha
    /// scritto il file. Nei testi per l'utente si usano solo gli esempi dichiarati qui sopra; nei
    /// test gli indirizzi riservati alla documentazione (192.0.2.x).
    /// </summary>
    [Fact]
    public void Nel_repository_non_ci_sono_indirizzi_di_un_impianto_vero()
    {
        var found = new List<string>();
        foreach (var file in RepositoryText())
        {
            bool isTest = file.Path.Contains("CamelotView.Tests/", StringComparison.Ordinal)
                          && !file.Path.EndsWith("RepositoryContentTests.cs", StringComparison.Ordinal);
            foreach (Match m in PrivateAddress().Matches(file.Text))
            {
                if (!isTest && ExampleAddresses.Contains(m.Value)) continue;
                if (file.Path.EndsWith("RepositoryContentTests.cs", StringComparison.Ordinal) && ExampleAddresses.Contains(m.Value)) continue;
                found.Add($"{file.Path}:{file.Text.AsSpan(0, m.Index).Count('\n') + 1}  {m.Value}");
            }
        }

        Assert.True(found.Count == 0,
            "Indirizzi di rete locale nei file del repository (nei test usare 192.0.2.x, nei testi gli esempi dichiarati):"
            + Environment.NewLine + string.Join(Environment.NewLine, found));
    }

    [GeneratedRegex(@"(?<![0-9A-Fa-f:-])([0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}(?![0-9A-Fa-f:-])")]
    private static partial Regex MacAddress();

    /// <summary>L'indirizzo fisico identifica un dispositivo preciso: non serve a nessuno e non va pubblicato.</summary>
    [Fact]
    public void Nel_repository_non_ci_sono_indirizzi_fisici_di_dispositivi()
    {
        var found = new List<string>();
        foreach (var file in RepositoryText())
            foreach (Match m in MacAddress().Matches(file.Text))
                found.Add($"{file.Path}:{file.Text.AsSpan(0, m.Index).Count('\n') + 1}");

        Assert.True(found.Count == 0,
            "Indirizzi fisici (MAC) nei file del repository:" + Environment.NewLine + string.Join(Environment.NewLine, found));
    }
}
