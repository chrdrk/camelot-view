using System.Diagnostics;
using System.IO;

namespace CamelotView.UiTests;

/// <summary>
/// Which executable to test and whether it can be tested now. By default the one built together
/// with the tests (the build writes its path); the variable CAMELOTVIEW_UI_TESTS_EXE names
/// another executable, for example a reference copy, without touching the code.
/// </summary>
public static class AppUnderTest
{
    public const string EnableVariable = "CAMELOTVIEW_UI_TESTS";
    public const string ExeVariable = "CAMELOTVIEW_UI_TESTS_EXE";
    public const string ProcessName = "CamelotView";

    /// <summary>The path of the executable to start.</summary>
    public static string ExePath
    {
        get
        {
            var fromEnvironment = Environment.GetEnvironmentVariable(ExeVariable);
            if (!string.IsNullOrWhiteSpace(fromEnvironment)) return Path.GetFullPath(fromEnvironment.Trim().Trim('"'));
            return Path.ChangeExtension(AppUnderTestPath.BuiltDll, ".exe");
        }
    }

    /// <summary>The reason why the tests must be skipped now, or null if they can run.</summary>
    public static string? SkipReason()
    {
        if (Environment.GetEnvironmentVariable(EnableVariable) != "1")
            return $"UI tests: they open windows, run them only with {EnableVariable}=1";
        if (IsRunning())
            return "CamelotView is already running: the program is single-instance and the tests do not close an instance they did not start";
        if (IsSessionLocked())
            return "Windows session locked: UI Automation does not see the windows";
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
