using System.IO;
using CamelotView.Localization;

namespace CamelotView.Services;

/// <summary>
/// Start with Windows at sign-in through a shortcut in the user's Startup
/// folder (shell:startup), as the Windows guidelines recommend: no writes to the
/// registry, no administrative privileges, the user sees it and can also remove
/// it by hand.
///
/// The shortcut starts the app with the <c>--autostart</c> argument: the app recognizes
/// the automatic start and applies the configured delay before connecting
/// (a PC that has just been switched on may not have the network yet). Full screen is a
/// separate setting (<c>startFullscreen</c>), not an argument of the shortcut.
/// </summary>
public static class AutostartService
{
    public const string AutostartArgument = "--autostart";
    private const string ShortcutName = "CamelotView.lnk";

    private static string ShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), ShortcutName);

    /// <summary>True if the shortcut in the Startup folder exists.</summary>
    public static bool IsEnabled
    {
        get
        {
            try { return File.Exists(ShortcutPath); }
            catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex)) { return false; }
        }
    }

    /// <summary>Creates (or updates) the shortcut. Returns null on success, otherwise the error message.</summary>
    public static string? Enable()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                return SettingsText.AutostartNoExecutablePath;

            // WScript.Shell via COM late binding: avoids extra dependencies
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return SettingsText.AutostartNoWScript;
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic shortcut = shell.CreateShortcut(ShortcutPath);
            shortcut.TargetPath = exe;
            shortcut.Arguments = AutostartArgument;
            shortcut.WorkingDirectory = Path.GetDirectoryName(exe);
            shortcut.Description = SettingsText.AutostartShortcutDescription;
            shortcut.IconLocation = exe + ",0";
            shortcut.Save();
            Log.Info("Autostart", $"Shortcut created: {ShortcutPath} → {exe} {AutostartArgument}");
            return null;
        }
        catch (Exception ex) when (ExpectedFailures.IsInterop(ex) || ExpectedFailures.IsFileSystem(ex))
        {
            Log.Warning("Autostart", $"Shortcut creation failed: {ex.Message}");
            return ex.Message;
        }
    }

    /// <summary>Removes the shortcut. Returns null on success (or if already absent), otherwise the error.</summary>
    public static string? Disable()
    {
        try
        {
            if (File.Exists(ShortcutPath))
            {
                File.Delete(ShortcutPath);
                Log.Info("Autostart", $"Shortcut removed: {ShortcutPath}");
            }
            return null;
        }
        catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex))
        {
            Log.Warning("Autostart", $"Shortcut removal failed: {ex.Message}");
            return ex.Message;
        }
    }
}
