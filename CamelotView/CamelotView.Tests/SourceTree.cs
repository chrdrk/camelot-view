using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace CamelotView.Tests;

/// <summary>A source file: relative path with "/" and content.</summary>
internal sealed record SourceFile(string Path, string Text);

/// <summary>
/// Access to the sources for the tests that check the project rules (architecture, what must
/// not enter the repository). The solution folder is written into the assembly at build time
/// (<c>AssemblyMetadata</c> in the project file), so the tests find it wherever the build
/// output ends up.
/// </summary>
internal static partial class SourceTree
{
    public static string SolutionDir { get; } = Path.GetFullPath(
        typeof(SourceTree).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .First(a => a.Key == "SolutionDir").Value!);

    /// <summary>The repository root: the folder above the solution folder.</summary>
    public static string RepositoryDir { get; } = Path.GetFullPath(Path.Combine(SolutionDir, ".."));

    private static readonly string[] BuildFolders = ["bin", "obj", ".vs", ".git", "publish", "artifacts", "__pycache__", ".venv"];

    /// <summary>The files with one of the given extensions under a folder, excluding build outputs.</summary>
    public static List<SourceFile> Files(string root, params string[] extensions)
    {
        var files = new List<SourceFile>();
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (relative.Split('/').Any(part => BuildFolders.Contains(part, StringComparer.OrdinalIgnoreCase))) continue;
            if (!extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) continue;
            files.Add(new SourceFile(relative, File.ReadAllText(path)));
        }
        return files;
    }

    /// <summary>The C# sources of the application (not of the tests).</summary>
    public static List<SourceFile> AppCode() => Files(Path.Combine(SolutionDir, "CamelotView"), ".cs");

    /// <summary>The XAML views of the application.</summary>
    public static List<SourceFile> AppXaml() => Files(Path.Combine(SolutionDir, "CamelotView"), ".xaml");

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex XamlComment();

    public static string XamlWithoutComments(string xaml) => XamlComment().Replace(xaml, string.Empty);

    /// <summary>
    /// The C# code without comments. Strings stay (<paramref name="keepStrings"/>) or are
    /// emptied, so a name quoted in a comment or in a message does not count as a use.
    /// It recognizes regular, verbatim (@"…") and raw ("""…""") strings and chars; it does not
    /// understand quotes nested in interpolated strings, which in practice close by themselves.
    /// </summary>
    public static string CodeOnly(string code, bool keepStrings)
    {
        var sb = new StringBuilder(code.Length);
        int i = 0;
        while (i < code.Length)
        {
            char c = code[i];
            char next = i + 1 < code.Length ? code[i + 1] : '\0';

            if (c == '/' && next == '/') i = SkipLineComment(code, i);
            else if (c == '/' && next == '*') i = SkipBlockComment(code, i, sb);
            else if (c == '\'') i = CopyCharLiteral(code, i, sb);
            else if (c == '"') i = CopyString(code, i, sb, keepStrings);
            else
            {
                sb.Append(c);
                i++;
            }
        }
        return sb.ToString();
    }

    private static int SkipLineComment(string code, int i)
    {
        while (i < code.Length && code[i] != '\n') i++;
        return i;
    }

    private static int SkipBlockComment(string code, int i, StringBuilder sb)
    {
        int close = code.IndexOf("*/", i + 2, StringComparison.Ordinal);
        int end = close < 0 ? code.Length : close + 2;
        AppendNewLines(code, i, end, sb);
        return end;
    }

    /// <summary>Keeps the line breaks of what is removed, so the line numbers stay those of the file.</summary>
    private static void AppendNewLines(string code, int from, int to, StringBuilder sb)
    {
        for (int k = from; k < to; k++)
            if (code[k] == '\n') sb.Append('\n');
    }

    /// <summary>Char: 'x', '\n', '\''.</summary>
    private static int CopyCharLiteral(string code, int i, StringBuilder sb)
    {
        int n = code.Length;
        int end = i + 1;
        if (end < n && code[end] == '\\') end++;
        end = Math.Min(n - 1, end + 1);
        while (end < n && code[end] != '\'' && code[end] != '\n') end++;

        int stop = Math.Min(n, end + 1);
        sb.Append(code, i, stop - i);
        return stop;
    }

    private static int CopyString(string code, int i, StringBuilder sb, bool keepStrings)
    {
        int end = StringEnd(code, i);
        if (keepStrings)
        {
            sb.Append(code, i, end - i);
        }
        else
        {
            sb.Append("\"\"");
            AppendNewLines(code, i, end, sb);
        }
        return end;
    }

    /// <summary>The position after the closing quote of the string that starts at <paramref name="i"/>.</summary>
    private static int StringEnd(string code, int i)
    {
        int n = code.Length;
        int quotes = 1;
        while (i + quotes < n && code[i + quotes] == '"') quotes++;
        bool verbatim = i > 0 && (code[i - 1] == '@' || (code[i - 1] == '$' && i > 1 && code[i - 2] == '@'));

        if (quotes >= 3)
        {
            // raw: ends with the same number of quotes
            int close = code.IndexOf(new string('"', quotes), i + quotes, StringComparison.Ordinal);
            return close < 0 ? n : close + quotes;
        }
        if (quotes == 2 && !verbatim) return i + 2;   // empty string
        return verbatim ? VerbatimEnd(code, i + 1) : RegularEnd(code, i + 1);
    }

    /// <summary>Verbatim string: the quote is written doubled, line breaks are allowed.</summary>
    private static int VerbatimEnd(string code, int end)
    {
        while (end < code.Length)
        {
            if (code[end] != '"')
            {
                end++;
            }
            else if (end + 1 < code.Length && code[end + 1] == '"')
            {
                end += 2;
            }
            else
            {
                return end + 1;
            }
        }
        return code.Length;
    }

    /// <summary>Regular string: the backslash protects the following character, it ends within the line.</summary>
    private static int RegularEnd(string code, int end)
    {
        while (end < code.Length)
        {
            char c = code[end];
            if (c == '"') return end + 1;
            if (c == '\n') return end;
            end += c == '\\' ? 2 : 1;
        }
        return code.Length;
    }

    /// <summary>The lines (numbered from 1) where the pattern appears, as "file:line".</summary>
    public static List<string> Occurrences(IEnumerable<SourceFile> files, Regex pattern, Func<SourceFile, string> view)
    {
        var found = new List<string>();
        foreach (var file in files)
        {
            var text = view(file);
            foreach (Match m in pattern.Matches(text))
                found.Add($"{file.Path}:{text.AsSpan(0, m.Index).Count('\n') + 1}");
        }
        return found;
    }
}
