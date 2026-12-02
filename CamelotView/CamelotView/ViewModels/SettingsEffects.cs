using CamelotView.Models;
using CamelotView.Services;

namespace CamelotView.ViewModels;

/// <summary>
/// What the Settings do outside the program: network, files, shortcut in the Windows Startup
/// folder, sounds, other programs. The view code passes the real functions, the tests
/// fake ones: so a test creates no shortcuts, plays nothing and opens no windows.
/// </summary>
/// <param name="OpenRecorder">The session with the recorder of the given configuration, initialized and not logged in.</param>
/// <param name="CheckVideo">The video check (RTSP DESCRIBE, no session) of a channel: the sentence for the user.</param>
/// <param name="SaveDiagnosticsReport">Writes the diagnostics report in the log folder and returns its path.</param>
/// <param name="OpenWithShell">Opens a file or a folder with the associated program. It can throw the errors of <see cref="ExpectedFailures.IsProcessStart"/>.</param>
/// <param name="IsAutostartEnabled">True if the shortcut in the Startup folder exists.</param>
/// <param name="SetAutostart">Creates (true) or removes (false) the shortcut; null if it succeeded, otherwise the reason.</param>
/// <param name="PlaySoundPreview">Plays the file (empty = default sound) at the given volume; null if it succeeded, otherwise the reason.</param>
public sealed record SettingsEffects(
    Func<AppConfig, NvrApiService> OpenRecorder,
    Func<AppConfig, int, CancellationToken, Task<string>> CheckVideo,
    Func<string, Task<string>> SaveDiagnosticsReport,
    Action<string> OpenWithShell,
    Func<bool> IsAutostartEnabled,
    Func<bool, string?> SetAutostart,
    Func<string, int, string?> PlaySoundPreview);
