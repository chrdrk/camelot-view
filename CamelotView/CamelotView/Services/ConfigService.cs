using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>How the last read of the configuration went.</summary>
public enum ConfigLoadOutcome
{
    /// <summary>File read (or first run): nothing to report.</summary>
    Normal,

    /// <summary>The file could not be read: the configuration comes from the backup copy, one save older.</summary>
    RestoredFromBackup,

    /// <summary>Neither the file nor the backup copy could be read: it starts over from the default one.</summary>
    ResetToDefaults
}

/// <summary>
/// Service that loads and saves the configuration.
/// The file is never left half-written: it is written to a temporary file next to it and then
/// replaced, keeping the previous one as the backup copy (<c>.bak</c>). A file that cannot be
/// read is never overwritten: it falls back to the backup copy and the file is set aside.
/// </summary>
public class ConfigService
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly string _configPath;
    private readonly string _backupPath;
    private readonly string _defaultConfigPath;
    private readonly List<string> _setAsideFiles = new();
    private AppConfig? _config;

    /// <summary>
    /// True if a file read contained the password in clear text (configurations from before
    /// encryption): the next save does not keep a backup copy of it.
    /// </summary>
    private bool _clearPasswordOnDisk;

    /// <summary>
    /// True if at the time of Load() neither the user config file nor its backup copy
    /// existed (very first run).
    /// </summary>
    public bool IsFirstRun { get; private set; }

    /// <summary>How the read went: a view can use it to warn the user.</summary>
    public ConfigLoadOutcome LoadOutcome { get; private set; }

    /// <summary>
    /// Format version written in the file read (<see cref="AppConfig.Version"/>): 0 for files from
    /// before the field and for the default configuration created in memory.
    /// </summary>
    public int LoadedVersion { get; private set; }

    /// <summary>
    /// True if the file read was written by a newer version of the program: the fields
    /// this one does not know are lost at the next save.
    /// </summary>
    public bool IsFromNewerVersion => LoadedVersion > AppConfig.CurrentVersion;

    /// <summary>Unreadable files moved aside during the read (full paths).</summary>
    public IReadOnlyList<string> SetAsideFiles => _setAsideFiles;

    /// <param name="configPath">The user's configuration file. Null = the application's one,
    /// in %LocalAppData%\CamelotView. The tests pass a temporary one: they must never touch
    /// the real configuration.</param>
    /// <param name="defaultConfigPath">Template copied at first run. Null = the one next to the executable.</param>
    public ConfigService(string? configPath = null, string? defaultConfigPath = null)
    {
        // User config in AppData/Local (persists across rebuilds)
        var appDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CamelotView");
        _configPath = configPath ?? Path.Combine(appDataDir, "config.json");
        _backupPath = _configPath + ".bak";

        // Default config in the application folder
        var appDir = AppDomain.CurrentDomain.BaseDirectory;
        _defaultConfigPath = defaultConfigPath ?? Path.Combine(appDir, "Resources", "config.json");
    }

    /// <summary>
    /// Loads the configuration from the JSON file. It throws no exceptions for a missing or broken
    /// file: how it went is told by <see cref="LoadOutcome"/> and the log.
    /// </summary>
    public AppConfig Load()
    {
        if (_config != null)
            return _config;

        if (!File.Exists(_configPath) && !File.Exists(_backupPath))
            StartFirstRun();

        var (config, mustSave) = ReadOrRecover();
        UpgradeFormat(config);

        // Fix duplicate positions if present (from old configs)
        mustSave |= FixDuplicatePositions(config);

        _config = config;
        if (mustSave)
            Save(config); // goes through Save() so the password is encrypted
        return config;
    }

    /// <summary>
    /// The chosen language (<see cref="AppConfig.Language"/>), read from the file without loading the
    /// configuration and without writing anything: it is needed at start-up, before any text and before
    /// the single-instance check, when <see cref="Load"/> cannot be called yet (it can
    /// rewrite the file while another instance is using it). If the file cannot be read it tries the
    /// backup copy, like <see cref="Load"/>; null if neither of them states it. The value is not
    /// checked: <c>AppLanguage</c> normalizes it.
    /// </summary>
    public string? ReadLanguage()
    {
        foreach (var path in new[] { _configPath, _backupPath })
        {
            try
            {
                if (!File.Exists(path))
                    continue;
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    continue;
                return document.RootElement.TryGetProperty("language", out var language) && language.ValueKind == JsonValueKind.String
                    ? language.GetString()
                    : null;
            }
            catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex) || ex is JsonException)
            {
                // Unreadable file: Load will report it and set it aside; here the backup copy is tried
            }
        }
        return null;
    }

    /// <summary>
    /// Saves the configuration to file. The password is encrypted with DPAPI before
    /// serialization; in memory it always stays in clear text.
    /// </summary>
    public void Save(AppConfig config)
    {
        var clearPassword = config.Nvr.Password;
        try
        {
            ProtectPassword(config);
            config.Version = AppConfig.CurrentVersion;
            WriteAtomically(JsonSerializer.Serialize(config, WriteOptions));
            _config = config;
        }
        catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex) || ex is System.Text.Json.JsonException)
        {
            // In the application log (Console is redirected to a file), not only in the debugger:
            // a configuration that does not get saved must leave a trace
            Log.Warning("ConfigService", $"Saving the configuration failed: {ex.Message}");
        }
        finally
        {
            // In memory the password always stays in clear text
            config.Nvr.Password = clearPassword;
        }
    }

    /// <summary>First run: copies the template shipped with the program, if there is one.</summary>
    private void StartFirstRun()
    {
        IsFirstRun = true;
        Log.Info("ConfigService", "No configuration yet: starting from the default one");
        if (!File.Exists(_defaultConfigPath))
            return;
        try
        {
            var dir = Path.GetDirectoryName(_configPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.Copy(_defaultConfigPath, _configPath);
            Log.Info("ConfigService", $"Config copied to {_configPath}");
        }
        catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex))
        {
            Log.Warning("ConfigService", $"Copying the configuration template failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Reads the file; if it cannot be read, the backup copy; if not even that, the default
    /// configuration. Unreadable files are set aside, so the save that follows does not delete them.
    /// </summary>
    /// <returns>The configuration and whether it must be rewritten right away (recovered or recreated).</returns>
    private (AppConfig Config, bool MustSave) ReadOrRecover()
    {
        LoadOutcome = ConfigLoadOutcome.Normal;
        var config = TryRead(_configPath, out var problem);
        if (config != null)
            return (config, false);

        if (problem == null && !File.Exists(_backupPath))
            return (CreateDefault(), true); // first run without a template: the default one is written

        Log.Warning("ConfigService", problem == null
            ? "Configuration file missing but the backup copy exists: trying that"
            : $"Configuration file not readable ({problem}): trying the backup copy");

        var backup = TryRead(_backupPath, out var backupProblem);
        SetAside(_configPath);
        if (backup != null)
        {
            Log.Warning("ConfigService", "Configuration recovered from the backup copy: the changes of the last save are lost");
            LoadOutcome = ConfigLoadOutcome.RestoredFromBackup;
            return (backup, true);
        }

        Log.Warning("ConfigService", $"Backup copy not readable ({backupProblem ?? "missing"}): starting over from the default configuration");
        SetAside(_backupPath);
        LoadOutcome = ConfigLoadOutcome.ResetToDefaults;
        return (CreateDefault(), true);
    }

    /// <summary>
    /// Reads and decrypts a configuration file. Null if the file is not there (<paramref name="problem"/>
    /// null) or cannot be read (<paramref name="problem"/> says why: empty, truncated, invalid JSON).
    /// </summary>
    private AppConfig? TryRead(string path, out string? problem)
    {
        problem = null;
        if (!File.Exists(path))
            return null;
        try
        {
            var config = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path));
            if (config == null || !HasAllSections(config))
            {
                problem = "the file does not contain a complete configuration";
                return null;
            }
            if (!string.IsNullOrEmpty(config.Nvr.Password))
                _clearPasswordOnDisk = true;
            DecryptPassword(config);
            return config;
        }
        catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex) || ex is System.Text.Json.JsonException)
        {
            problem = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// A valid JSON can have a section written as <c>null</c> (file edited by hand or
    /// half-written by another program): the rest of the code assumes they are present, so such a
    /// file counts as broken and it falls back to the backup copy.
    /// </summary>
    private static bool HasAllSections(AppConfig config) =>
        config.Nvr != null && config.Layout != null && config.MotionSound != null
        && config.LayoutPresets != null && config.Cameras != null && config.Cameras.TrueForAll(c => c != null)
        && config.CustomLayouts != null && config.CustomLayouts.TrueForAll(l => l?.Channels != null);

    /// <summary>
    /// Moves an unreadable file aside, with the date in the name: it stays available to whoever wants
    /// to recover something from it and the next save does not touch it.
    /// </summary>
    private void SetAside(string path)
    {
        if (!File.Exists(path))
            return;
        var target = path + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        try
        {
            File.Move(path, target);
            _setAsideFiles.Add(target);
            Log.Warning("ConfigService", $"Unreadable file set aside: {target}");
        }
        catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex))
        {
            Log.Warning("ConfigService", $"Cannot set aside {path}: {ex.Message}");
        }
    }

    /// <summary>
    /// Brings a configuration just read to the current format. It is the only place of the conversions:
    /// when the format changes, <see cref="AppConfig.CurrentVersion"/> is raised and a block
    /// <c>if (config.Version &lt; N) { … }</c> is added here for each version, in order. A conversion
    /// that must read a renamed or removed field needs the raw JSON: in that case the
    /// read in <see cref="TryRead"/> must be routed through here. Between format 0 (files from before
    /// the field) and 1 nothing changes.
    /// </summary>
    private void UpgradeFormat(AppConfig config)
    {
        LoadedVersion = config.Version;
        if (config.Version > AppConfig.CurrentVersion)
        {
            Log.Warning("ConfigService",
                $"Configuration written by a newer version of the program (format {config.Version}, known up to {AppConfig.CurrentVersion}): " +
                "reading it, but the new fields will be lost at the next save");
        }
    }

    /// <summary>
    /// Writes the file without ever leaving it half-written: full text to a temporary file, flushed to
    /// disk, then replacement of the real file. The previous file becomes the backup copy.
    /// </summary>
    private void WriteAtomically(string json)
    {
        var dir = Path.GetDirectoryName(_configPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tempPath = _configPath + ".tmp";
        using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(Encoding.UTF8.GetBytes(json)); // UTF-8 without BOM, like File.WriteAllText
            stream.Flush(flushToDisk: true);           // if the PC loses power the data must already be there
        }

        // A file with the password in clear text does not become the backup copy: it must disappear
        var backupPath = _clearPasswordOnDisk ? null : _backupPath;
        if (File.Exists(_configPath))
            File.Replace(tempPath, _configPath, backupPath, ignoreMetadataErrors: true);
        else
            File.Move(tempPath, _configPath);

        if (_clearPasswordOnDisk)
        {
            File.Delete(_backupPath); // also a backup copy read with the password in clear text
            _clearPasswordOnDisk = false;
        }
    }

    /// <summary>
    /// Encrypts the password before writing to disk. If encryption is not available the password
    /// is NOT written: a clear-text password on disk is worse than having to enter it again at the
    /// next start. The rest of the configuration is saved anyway.
    /// </summary>
    private static void ProtectPassword(AppConfig config)
    {
        var clearPassword = config.Nvr.Password;
        if (string.IsNullOrEmpty(clearPassword))
        {
            config.Nvr.PasswordProtected = null;
            return;
        }
        try
        {
            var protectedBytes = ProtectedData.Protect(
                Encoding.UTF8.GetBytes(clearPassword), null, DataProtectionScope.CurrentUser);
            config.Nvr.PasswordProtected = Convert.ToBase64String(protectedBytes);
        }
        catch (Exception ex) when (ExpectedFailures.IsCrypto(ex))
        {
            Log.Warning("ConfigService", $"Password encryption failed: it is not saved and must be entered again ({ex.Message})");
            config.Nvr.PasswordProtected = null;
        }
        config.Nvr.Password = string.Empty; // do not write the clear text to disk
    }

    /// <summary>
    /// Decrypts the password with DPAPI if present in the "passwordProtected" field.
    /// Transparent migration: if the encrypted field is missing it uses the clear text already there.
    /// </summary>
    private static void DecryptPassword(AppConfig config)
    {
        if (string.IsNullOrEmpty(config.Nvr.PasswordProtected)) return; // clear-text config (old format) or empty password
        try
        {
            var encrypted = Convert.FromBase64String(config.Nvr.PasswordProtected);
            var clear = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            config.Nvr.Password = Encoding.UTF8.GetString(clear);
        }
        catch (Exception ex) when (ExpectedFailures.IsCrypto(ex))
        {
            // DPAPI fails if the file comes from another user/machine: the user will have to enter the password again
            Log.Warning("ConfigService", $"Cannot decrypt the password: {ex.Message}");
            config.Nvr.Password = string.Empty;
        }
    }

    /// <summary>
    /// Creates the default configuration
    /// </summary>
    private static AppConfig CreateDefault()
    {
        return new AppConfig
        {
            Nvr = new NvrConfig
            {
                Ip = "",
                Port = 554,
                HttpPort = 80,
                Username = "admin",
                Password = ""
            },
            Cameras = new List<CameraConfig>
            {
                new() { Channel = 1, Name = "Camera 1", Enabled = true, Position = 0 },
                new() { Channel = 2, Name = "Camera 2", Enabled = true, Position = 1 },
                new() { Channel = 3, Name = "Camera 3", Enabled = true, Position = 2 },
                new() { Channel = 4, Name = "Camera 4", Enabled = true, Position = 3 }
            },
            Layout = new LayoutConfig
            {
                Current = "3x3",
                FocusCamera = 1
            }
        };
    }

    /// <summary>
    /// Fixes duplicate positions among the cameras
    /// </summary>
    /// <returns>True if changes were made</returns>
    private static bool FixDuplicatePositions(AppConfig config)
    {
        var positions = config.Cameras.Select(c => c.Position).ToList();
        var uniquePositions = positions.Distinct().Count();

        // If there are duplicate positions, reassign them by the current order
        if (uniquePositions < config.Cameras.Count)
        {
            Log.Info("ConfigService", "Duplicate positions detected, reassigning...");
            for (int i = 0; i < config.Cameras.Count; i++)
            {
                config.Cameras[i].Position = i;
                Log.Debug("ConfigService", $"Camera CH{config.Cameras[i].Channel} -> Position {i}");
            }
            return true;
        }
        return false;
    }
}
