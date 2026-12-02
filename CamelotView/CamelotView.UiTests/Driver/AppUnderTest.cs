using System.Diagnostics;
using System.IO;

namespace CamelotView.UiTests;

/// <summary>
/// Quale eseguibile provare e se si può provare adesso. Di serie quello compilato insieme alle
/// prove (il percorso lo scrive la compilazione); la variabile CAMELOTVIEW_UI_TESTS_EXE indica
/// un altro eseguibile, per esempio una copia di riferimento, senza toccare il codice.
/// </summary>
public static class AppUnderTest
{
    public const string EnableVariable = "CAMELOTVIEW_UI_TESTS";
    public const string ExeVariable = "CAMELOTVIEW_UI_TESTS_EXE";
    public const string ProcessName = "CamelotView";

    /// <summary>Il percorso dell'eseguibile da avviare.</summary>
    public static string ExePath
    {
        get
        {
            var fromEnvironment = Environment.GetEnvironmentVariable(ExeVariable);
            if (!string.IsNullOrWhiteSpace(fromEnvironment)) return Path.GetFullPath(fromEnvironment.Trim().Trim('"'));
            return Path.ChangeExtension(AppUnderTestPath.BuiltDll, ".exe");
        }
    }

    /// <summary>Il motivo per cui le prove vanno saltate adesso, o null se si possono fare.</summary>
    public static string? SkipReason()
    {
        if (Environment.GetEnvironmentVariable(EnableVariable) != "1")
            return $"Prove dell'interfaccia: aprono finestre, si lanciano solo con {EnableVariable}=1";
        if (IsRunning())
            return "CamelotView è già in esecuzione: il programma è a istanza singola e le prove non chiudono un'istanza che non hanno avviato";
        if (IsSessionLocked())
            return "Sessione di Windows bloccata: UI Automation non vede le finestre";
        return null;
    }

    public static bool IsRunning()
    {
        var processes = Process.GetProcessesByName(ProcessName);
        foreach (var p in processes) p.Dispose();
        return processes.Length > 0;
    }

    private static bool IsSessionLocked()
    {
        var processes = Process.GetProcessesByName("LogonUI");
        foreach (var p in processes) p.Dispose();
        return processes.Length > 0;
    }
}
