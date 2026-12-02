using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CamelotView.Models;

namespace CamelotView.Services;

/// <summary>Com'è andata l'ultima lettura della configurazione.</summary>
public enum ConfigLoadOutcome
{
    /// <summary>File letto (o primo avvio): niente da segnalare.</summary>
    Normal,

    /// <summary>Il file non si leggeva: la configurazione viene dalla copia di riserva, più vecchia di un salvataggio.</summary>
    RestoredFromBackup,

    /// <summary>Né il file né la copia di riserva si leggevano: si riparte da quella di serie.</summary>
    ResetToDefaults
}

/// <summary>
/// Servizio per caricamento e salvataggio della configurazione.
/// Il file non viene mai lasciato a metà: si scrive su un file temporaneo accanto e poi lo si
/// sostituisce, tenendo il precedente come copia di riserva (<c>.bak</c>). Un file che non si
/// legge non viene mai sovrascritto: si ripiega sulla copia di riserva e lo si mette da parte.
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
    /// True se un file letto conteneva la password in chiaro (configurazioni di prima della
    /// cifratura): il prossimo salvataggio non ne tiene la copia di riserva.
    /// </summary>
    private bool _clearPasswordOnDisk;

    /// <summary>
    /// True se al momento del Load() non esistevano né il file di config utente né la sua copia
    /// di riserva (primo avvio assoluto).
    /// </summary>
    public bool IsFirstRun { get; private set; }

    /// <summary>Com'è andata la lettura: una vista può usarlo per avvisare l'utente.</summary>
    public ConfigLoadOutcome LoadOutcome { get; private set; }

    /// <summary>
    /// Versione del formato scritta nel file letto (<see cref="AppConfig.Version"/>): 0 per i file di
    /// prima del campo e per la configurazione di serie creata in memoria.
    /// </summary>
    public int LoadedVersion { get; private set; }

    /// <summary>
    /// True se il file letto è stato scritto da una versione del programma più recente: i campi
    /// che questa non conosce vanno persi al prossimo salvataggio.
    /// </summary>
    public bool IsFromNewerVersion => LoadedVersion > AppConfig.CurrentVersion;

    /// <summary>File illeggibili spostati da parte durante la lettura (percorsi completi).</summary>
    public IReadOnlyList<string> SetAsideFiles => _setAsideFiles;

    /// <param name="configPath">File di configurazione dell'utente. Null = quello dell'applicazione,
    /// in %LocalAppData%\CamelotView. I test ne passano uno temporaneo: non devono mai toccare
    /// la configurazione vera.</param>
    /// <param name="defaultConfigPath">Modello copiato al primo avvio. Null = quello accanto all'eseguibile.</param>
    public ConfigService(string? configPath = null, string? defaultConfigPath = null)
    {
        // Config utente in AppData/Local (persistente tra rebuild)
        var appDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CamelotView");
        _configPath = configPath ?? Path.Combine(appDataDir, "config.json");
        _backupPath = _configPath + ".bak";

        // Config di default nella cartella dell'applicazione
        var appDir = AppDomain.CurrentDomain.BaseDirectory;
        _defaultConfigPath = defaultConfigPath ?? Path.Combine(appDir, "Resources", "config.json");
    }

    /// <summary>
    /// Carica la configurazione dal file JSON. Non lancia eccezioni per un file assente o rotto:
    /// com'è andata lo dicono <see cref="LoadOutcome"/> e il registro.
    /// </summary>
    public AppConfig Load()
    {
        if (_config != null)
            return _config;

        if (!File.Exists(_configPath) && !File.Exists(_backupPath))
            StartFirstRun();

        var (config, mustSave) = ReadOrRecover();
        UpgradeFormat(config);

        // Correggi posizioni duplicate se presenti (da config vecchie)
        mustSave |= FixDuplicatePositions(config);

        _config = config;
        if (mustSave)
            Save(config); // passa da Save() così la password viene cifrata
        return config;
    }

    /// <summary>
    /// La lingua scelta (<see cref="AppConfig.Language"/>), letta dal file senza caricare la
    /// configurazione e senza scrivere niente: serve all'avvio, prima di qualunque testo e prima
    /// del controllo dell'istanza unica, quando <see cref="Load"/> non si può ancora chiamare (può
    /// riscrivere il file, mentre un'altra istanza lo usa). Se il file non si legge prova la copia
    /// di riserva, come <see cref="Load"/>; null se nessuno dei due la dice. Il valore non è
    /// controllato: lo normalizza <c>AppLanguage</c>.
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
                // File illeggibile: lo dirà Load, che lo mette da parte; qui si prova la copia di riserva
            }
        }
        return null;
    }

    /// <summary>
    /// Salva la configurazione su file. La password viene cifrata con DPAPI prima
    /// della serializzazione; in memoria resta sempre in chiaro.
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
            // Sul log dell'applicazione (Console è rediretta su file), non solo nel debugger:
            // una configurazione che non si salva deve lasciare traccia
            Log.Warning("ConfigService", $"Salvataggio della configurazione fallito: {ex.Message}");
        }
        finally
        {
            // In memoria la password resta sempre in chiaro
            config.Nvr.Password = clearPassword;
        }
    }

    /// <summary>Primo avvio: copia il modello distribuito con il programma, se c'è.</summary>
    private void StartFirstRun()
    {
        IsFirstRun = true;
        Log.Info("ConfigService", "Configurazione non ancora presente: parto da quella di serie");
        if (!File.Exists(_defaultConfigPath))
            return;
        try
        {
            var dir = Path.GetDirectoryName(_configPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.Copy(_defaultConfigPath, _configPath);
            Log.Info("ConfigService", $"Config copiata in {_configPath}");
        }
        catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex))
        {
            Log.Warning("ConfigService", $"Copia del modello di configurazione fallita: {ex.Message}");
        }
    }

    /// <summary>
    /// Legge il file; se non si legge, la copia di riserva; se nemmeno quella, la configurazione di
    /// serie. I file illeggibili vengono messi da parte, così il salvataggio che segue non li cancella.
    /// </summary>
    /// <returns>La configurazione e se va riscritta subito (ripresa o ricreata).</returns>
    private (AppConfig Config, bool MustSave) ReadOrRecover()
    {
        LoadOutcome = ConfigLoadOutcome.Normal;
        var config = TryRead(_configPath, out var problem);
        if (config != null)
            return (config, false);

        if (problem == null && !File.Exists(_backupPath))
            return (CreateDefault(), true); // primo avvio senza modello: si scrive quella di serie

        Log.Warning("ConfigService", problem == null
            ? "File di configurazione assente ma c'è la copia di riserva: provo quella"
            : $"File di configurazione non leggibile ({problem}): provo la copia di riserva");

        var backup = TryRead(_backupPath, out var backupProblem);
        SetAside(_configPath);
        if (backup != null)
        {
            Log.Warning("ConfigService", "Configurazione ripresa dalla copia di riserva: le modifiche dell'ultimo salvataggio sono perse");
            LoadOutcome = ConfigLoadOutcome.RestoredFromBackup;
            return (backup, true);
        }

        Log.Warning("ConfigService", $"Copia di riserva non leggibile ({backupProblem ?? "assente"}): riparto dalla configurazione di serie");
        SetAside(_backupPath);
        LoadOutcome = ConfigLoadOutcome.ResetToDefaults;
        return (CreateDefault(), true);
    }

    /// <summary>
    /// Legge e decifra un file di configurazione. Null se il file non c'è (<paramref name="problem"/>
    /// null) o non si legge (<paramref name="problem"/> dice perché: vuoto, troncato, JSON non valido).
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
                problem = "il file non contiene una configurazione completa";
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
    /// Un JSON valido può avere una sezione scritta come <c>null</c> (file ritoccato a mano o
    /// scritto a metà da un altro programma): il resto del codice le dà per presenti, quindi un
    /// file così vale come rotto e si ripiega sulla copia di riserva.
    /// </summary>
    private static bool HasAllSections(AppConfig config) =>
        config.Nvr != null && config.Layout != null && config.MotionSound != null
        && config.LayoutPresets != null && config.Cameras != null && config.Cameras.TrueForAll(c => c != null)
        && config.CustomLayouts != null && config.CustomLayouts.TrueForAll(l => l?.Channels != null);

    /// <summary>
    /// Sposta un file illeggibile accanto, con la data nel nome: resta a disposizione di chi vuole
    /// recuperarne qualcosa e il salvataggio successivo non lo tocca.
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
            Log.Warning("ConfigService", $"File non leggibile messo da parte: {target}");
        }
        catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex))
        {
            Log.Warning("ConfigService", $"Impossibile mettere da parte {path}: {ex.Message}");
        }
    }

    /// <summary>
    /// Porta al formato corrente una configurazione appena letta. È l'unico punto delle conversioni:
    /// quando il formato cambia si alza <see cref="AppConfig.CurrentVersion"/> e qui si aggiunge un
    /// blocco <c>if (config.Version &lt; N) { … }</c> per ogni versione, in ordine. Una conversione
    /// che deve leggere un campo rinominato o tolto ha bisogno del JSON grezzo: in quel caso la
    /// lettura in <see cref="TryRead"/> va fatta passare da qui. Fra il formato 0 (file di prima del
    /// campo) e l'1 non cambia niente.
    /// </summary>
    private void UpgradeFormat(AppConfig config)
    {
        LoadedVersion = config.Version;
        if (config.Version > AppConfig.CurrentVersion)
        {
            Log.Warning("ConfigService",
                $"Configurazione scritta da una versione più recente del programma (formato {config.Version}, conosciuto fino al {AppConfig.CurrentVersion}): " +
                "la leggo, ma i campi nuovi andranno persi al prossimo salvataggio");
        }
    }

    /// <summary>
    /// Scrive il file senza mai lasciarlo a metà: testo completo su un file temporaneo, forzato su
    /// disco, poi sostituzione del file vero. Il file precedente diventa la copia di riserva.
    /// </summary>
    private void WriteAtomically(string json)
    {
        var dir = Path.GetDirectoryName(_configPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tempPath = _configPath + ".tmp";
        using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(Encoding.UTF8.GetBytes(json)); // UTF-8 senza BOM, come File.WriteAllText
            stream.Flush(flushToDisk: true);           // a PC spento di colpo i dati devono esserci già
        }

        // Un file con la password in chiaro non diventa la copia di riserva: deve sparire
        var backupPath = _clearPasswordOnDisk ? null : _backupPath;
        if (File.Exists(_configPath))
            File.Replace(tempPath, _configPath, backupPath, ignoreMetadataErrors: true);
        else
            File.Move(tempPath, _configPath);

        if (_clearPasswordOnDisk)
        {
            File.Delete(_backupPath); // anche una copia di riserva letta con la password in chiaro
            _clearPasswordOnDisk = false;
        }
    }

    /// <summary>
    /// Cifra la password prima di scrivere su disco. Se la cifratura non è disponibile la password
    /// NON viene scritta: una password in chiaro su disco è peggio che doverla reinserire al
    /// prossimo avvio. Il resto della configurazione si salva comunque.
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
            Log.Warning("ConfigService", $"Cifratura della password fallita: non viene salvata, andrà reinserita ({ex.Message})");
            config.Nvr.PasswordProtected = null;
        }
        config.Nvr.Password = string.Empty; // non scrivere il chiaro su disco
    }

    /// <summary>
    /// Decifra la password con DPAPI se presente nel campo "passwordProtected".
    /// Migrazione trasparente: se manca il campo cifrato usa il chiaro già presente.
    /// </summary>
    private static void DecryptPassword(AppConfig config)
    {
        if (string.IsNullOrEmpty(config.Nvr.PasswordProtected)) return; // config in chiaro (vecchio formato) o password vuota
        try
        {
            var encrypted = Convert.FromBase64String(config.Nvr.PasswordProtected);
            var clear = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            config.Nvr.Password = Encoding.UTF8.GetString(clear);
        }
        catch (Exception ex) when (ExpectedFailures.IsCrypto(ex))
        {
            // DPAPI fallisce se il file arriva da un altro utente/macchina: l'utente dovrà reinserire la password
            Log.Warning("ConfigService", $"Impossibile decifrare la password: {ex.Message}");
            config.Nvr.Password = string.Empty;
        }
    }

    /// <summary>
    /// Crea configurazione di default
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
    /// Corregge le posizioni duplicate nelle telecamere
    /// </summary>
    /// <returns>True se sono state apportate modifiche</returns>
    private static bool FixDuplicatePositions(AppConfig config)
    {
        var positions = config.Cameras.Select(c => c.Position).ToList();
        var uniquePositions = positions.Distinct().Count();

        // Se ci sono posizioni duplicate, riassegna in base all'ordine corrente
        if (uniquePositions < config.Cameras.Count)
        {
            Log.Info("ConfigService", "Rilevate posizioni duplicate, riassegno...");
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
