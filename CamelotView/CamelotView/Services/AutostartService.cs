using System.IO;
using CamelotView.Localization;

namespace CamelotView.Services;

/// <summary>
/// Avvio automatico all'accesso a Windows tramite collegamento nella cartella
/// Esecuzione automatica dell'utente (shell:startup), come da linee guida Windows:
/// nessuna scrittura nel registro, nessun privilegio amministrativo, l'utente lo
/// vede e lo può rimuovere anche a mano.
///
/// Il collegamento avvia l'app con l'argomento <c>--autostart</c>: l'app riconosce
/// l'avvio automatico e applica il ritardo configurato prima di connettersi
/// (il PC appena acceso può non avere ancora la rete). Il tutto schermo è una
/// impostazione separata (<c>startFullscreen</c>), non un argomento del collegamento.
/// </summary>
public static class AutostartService
{
    public const string AutostartArgument = "--autostart";
    private const string ShortcutName = "CamelotView.lnk";

    private static string ShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), ShortcutName);

    /// <summary>Vero se il collegamento in Esecuzione automatica esiste.</summary>
    public static bool IsEnabled
    {
        get
        {
            try { return File.Exists(ShortcutPath); }
            catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex)) { return false; }
        }
    }

    /// <summary>Crea (o aggiorna) il collegamento. Ritorna null se riuscito, altrimenti il messaggio d'errore.</summary>
    public static string? Enable()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                return SettingsText.AutostartNoExecutablePath;

            // WScript.Shell via COM late-binding: evita dipendenze aggiuntive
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
            Log.Info("Autostart", $"Collegamento creato: {ShortcutPath} → {exe} {AutostartArgument}");
            return null;
        }
        catch (Exception ex) when (ExpectedFailures.IsInterop(ex) || ExpectedFailures.IsFileSystem(ex))
        {
            Log.Warning("Autostart", $"Creazione collegamento fallita: {ex.Message}");
            return ex.Message;
        }
    }

    /// <summary>Rimuove il collegamento. Ritorna null se riuscito (o già assente), altrimenti l'errore.</summary>
    public static string? Disable()
    {
        try
        {
            if (File.Exists(ShortcutPath))
            {
                File.Delete(ShortcutPath);
                Log.Info("Autostart", $"Collegamento rimosso: {ShortcutPath}");
            }
            return null;
        }
        catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex))
        {
            Log.Warning("Autostart", $"Rimozione collegamento fallita: {ex.Message}");
            return ex.Message;
        }
    }
}
