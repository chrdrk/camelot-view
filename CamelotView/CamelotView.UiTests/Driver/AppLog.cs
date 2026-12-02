using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CamelotView.UiTests;

/// <summary>
/// The program's log, from the line where the test started. The driver starts the program with
/// <c>--log-dir</c> on a folder of the test; the program writes one file a day there: where the
/// file ended at start-up is remembered and only what was added afterwards is read.
/// </summary>
public sealed class AppLog
{
    private readonly string _path;
    private readonly long _start;

    private AppLog(string path, long start)
    {
        _path = path;
        _start = start;
    }

    /// <summary>
    /// Marks the point to read from: it must be called before starting the program.
    /// </summary>
    /// <param name="directory">The log folder passed to the program with <c>--log-dir</c>:
    /// one per test, so nothing ends up in the user's log.</param>
    public static AppLog MarkStart(string directory)
    {
        var path = Path.Combine(directory, $"camelotview-{DateTime.Now:yyyyMMdd}.log");
        return new AppLog(path, File.Exists(path) ? new FileInfo(path).Length : 0);
    }

    /// <summary>The text written by the program since the test started.</summary>
    public string Text()
    {
        if (!File.Exists(_path)) return string.Empty;
        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length <= _start) return string.Empty;
        stream.Seek(_start, SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public string[] Lines() => Text().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The lines that match the pattern.</summary>
    public List<string> Matching(Regex pattern) => Lines().Where(l => pattern.IsMatch(l)).ToList();

    /// <summary>How many lines there are now: it serves to look only at those written after an action.</summary>
    public int LineCount => Lines().Length;

    /// <summary>The lines written after line number <paramref name="from"/> that match the pattern.</summary>
    public List<string> MatchingSince(int from, Regex pattern) => Lines().Skip(from).Where(l => pattern.IsMatch(l)).ToList();

    /// <summary>The last lines, to attach to a failed outcome.</summary>
    public string Tail(int lines = 60) => string.Join(Environment.NewLine, Lines().TakeLast(lines));
}
