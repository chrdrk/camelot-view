using System.Text.RegularExpressions;

namespace CamelotView.Tests;

/// <summary>
/// What must not enter the repository, checked on the files: addresses of a real installation
/// and physical addresses of devices. It does not replace the secret scan (gitleaks): it covers
/// what a password scanner does not look at.
/// </summary>
public partial class RepositoryContentTests
{
    private static readonly string[] TextExtensions =
        [".cs", ".xaml", ".resx", ".md", ".py", ".json", ".csproj", ".sln", ".props", ".targets", ".manifest", ".yml", ".yaml", ".txt"];

    /// <summary>Local files, excluded from the repository, that can be in the developer's folder.</summary>
    private static bool IsLocalOnly(SourceFile f) =>
        f.Path.EndsWith(".local.md", StringComparison.OrdinalIgnoreCase)
        || f.Path.StartsWith(".claude/", StringComparison.Ordinal)
        || (f.Path.StartsWith("tools/", StringComparison.Ordinal) && f.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase));

    private static List<SourceFile> RepositoryText() =>
        SourceTree.Files(SourceTree.RepositoryDir, TextExtensions).Where(f => !IsLocalOnly(f)).ToList();

    [GeneratedRegex(@"(?<![\d.])(192\.168|10\.\d{1,3}|172\.(1[6-9]|2\d|3[01]))\.\d{1,3}\.\d{1,3}(?![\d.])")]
    private static partial Regex PrivateAddress();

    /// <summary>The local network addresses that appear as examples in the texts for the user.</summary>
    private static readonly string[] ExampleAddresses = ["192.168.1.50", "192.168.1.100"];

    /// <summary>
    /// A local network address in a file is almost always the one of the installation of whoever
    /// wrote the file. The texts for the user use only the examples declared above; the tests
    /// use the addresses reserved for documentation (192.0.2.x).
    /// </summary>
    [Fact]
    public void The_repository_has_no_addresses_of_a_real_installation()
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
            "Local network addresses in the repository files (in tests use 192.0.2.x, in texts the declared examples):"
            + Environment.NewLine + string.Join(Environment.NewLine, found));
    }

    [GeneratedRegex(@"(?<![0-9A-Fa-f:-])([0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}(?![0-9A-Fa-f:-])")]
    private static partial Regex MacAddress();

    /// <summary>The physical address identifies one specific device: it is of no use to anyone and must not be published.</summary>
    [Fact]
    public void The_repository_has_no_physical_addresses_of_devices()
    {
        var found = new List<string>();
        foreach (var file in RepositoryText())
            foreach (Match m in MacAddress().Matches(file.Text))
                found.Add($"{file.Path}:{file.Text.AsSpan(0, m.Index).Count('\n') + 1}");

        Assert.True(found.Count == 0,
            "Physical (MAC) addresses in the repository files:" + Environment.NewLine + string.Join(Environment.NewLine, found));
    }
}
