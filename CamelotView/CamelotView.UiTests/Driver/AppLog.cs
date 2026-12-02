using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CamelotView.UiTests;

/// <summary>
/// Il registro del programma, dalla riga in cui è partita la prova. Il programma scrive sempre in
/// %LocalAppData%\CamelotView\logs, un file al giorno, anche con --config: si ricorda dove finiva
/// il file all'avvio e si legge solo ciò che è stato aggiunto dopo.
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
    /// Segna il punto da cui leggere: va chiamato prima di avviare il programma.
    /// </summary>
    /// <param name="directory">La cartella del registro passata al programma con <c>--log-dir</c>:
    /// una per prova, così nel registro dell'utente non finisce niente.</param>
    public static AppLog MarkStart(string directory)
    {
        var path = Path.Combine(directory, $"camelotview-{DateTime.Now:yyyyMMdd}.log");
        return new AppLog(path, File.Exists(path) ? new FileInfo(path).Length : 0);
    }

    /// <summary>Il testo scritto dal programma dall'avvio della prova.</summary>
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

    /// <summary>Le righe che corrispondono al modello.</summary>
    public List<string> Matching(Regex pattern) => Lines().Where(l => pattern.IsMatch(l)).ToList();

    /// <summary>Quante righe ci sono adesso: serve a guardare solo quelle scritte dopo un'azione.</summary>
    public int LineCount => Lines().Length;

    /// <summary>Le righe scritte dopo la riga numero <paramref name="from"/> che corrispondono al modello.</summary>
    public List<string> MatchingSince(int from, Regex pattern) => Lines().Skip(from).Where(l => pattern.IsMatch(l)).ToList();

    /// <summary>Le ultime righe, per allegarle a un esito negativo.</summary>
    public string Tail(int lines = 60) => string.Join(Environment.NewLine, Lines().TakeLast(lines));
}
