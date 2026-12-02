using System.Globalization;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using CamelotView.Localization;
using CamelotView.Services;

namespace CamelotView;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "Il mutex di istanza singola deve vivere quanto il processo: lo rilascia Windows all'uscita")]
public partial class App : Application
{
    private static volatile bool _isShuttingDown;

    /// <summary>
    /// Impostato da MainWindow all'avvio del teardown di chiusura: da quel
    /// momento le eccezioni sul thread UI sono race benigne dello shutdown
    /// forzato e non devono mostrare il popup di crash.
    /// </summary>
    public static bool IsShuttingDown
    {
        get => _isShuttingDown;
        set => _isShuttingDown = value;
    }

    /// <summary>
    /// Vero se l'applicazione è stata avviata con --fullscreen (o --kiosk):
    /// MainWindow entra in modalità tutto schermo dopo il primo layout.
    /// </summary>
    public static bool StartFullscreenArg { get; private set; }

    /// <summary>Vero se avviata dal collegamento di avvio automatico (--autostart).</summary>
    public static bool AutostartArg { get; private set; }

    /// <summary>
    /// Vero se l'applicazione è stata avviata con --no-hwdec: per questa esecuzione la
    /// decodifica video la fa il processore, qualunque cosa dica l'impostazione. Serve per
    /// confrontare i due modi senza toccare la configurazione.
    /// </summary>
    public static bool NoHardwareDecodingArg { get; private set; }

    /// <summary>
    /// File di configurazione indicato con «--config &lt;file&gt;», o null per quello solito in
    /// %LocalAppData%. Serve a provare il programma da zero senza toccare la configurazione
    /// vera (se il file non esiste parte la configurazione iniziale).
    /// </summary>
    public static string? ConfigPathArg { get; private set; }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("CodeQuality", "IDE0052:Remove unread private members",
        Justification = "Il mutex dell'istanza unica vale finché l'oggetto resta in vita: il campo serve a tenerlo, non a leggerlo")]
    private Mutex? _singleInstanceMutex;

    /// <summary>Il valore che segue un argomento sulla riga di comando («--nome valore»), o null.</summary>
    private static string? ArgumentValue(string[] args, string name)
    {
        var index = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    /// <summary>
    /// Lingua dell'interfaccia: «--lang &lt;it|en&gt;» prima della configurazione, altrimenti quella
    /// di Windows. Il file di configurazione si legge senza caricarlo: qui non si può ancora
    /// riscrivere, un'altra istanza potrebbe usarlo.
    /// </summary>
    private static void ApplyLanguage(string[] args)
    {
        var language = AppLanguage.Decide(ArgumentValue(args, "--lang"), new ConfigService(ConfigPathArg).ReadLanguage());
        AppLanguage.Apply(language);
        Log.Info("App", $"Lingua dell'interfaccia: {CultureInfo.CurrentUICulture.Name} ({language ?? "da Windows"})");
    }

    /// <summary>Avviso all'utente: un'altra istanza del programma è già aperta (o ancora in chiusura).</summary>
    private static void ShowAlreadyRunning() =>
        MessageBox.Show(CommonText.AlreadyRunning, CommonText.AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);

    /// <summary>Avviso all'utente prima della chiusura per un errore non previsto, con il registro da guardare.</summary>
    private static void ShowUnexpectedError() =>
        MessageBox.Show(TextLookup.Format(CommonText.UnexpectedError, Log.CurrentLogFile), CommonText.ErrorCaption,
            MessageBoxButton.OK, MessageBoxImage.Error);

    protected override void OnStartup(StartupEventArgs e)
    {
        // Avvia il logging su file prima di qualsiasi altra operazione.
        // --log-dir <cartella>: il registro va lì invece che nella cartella dell'utente
        Log.Initialize(ArgumentValue(e.Args, "--log-dir"));
        // --verbose: nel registro anche il dettaglio (clic, passi interni), per indagare un problema
        if (e.Args.Any(a => a.Equals("--verbose", StringComparison.OrdinalIgnoreCase)))
            Log.MinimumLevel = LogLevel.Debug;
        var versione = Assembly.GetExecutingAssembly().GetName().Version;
        Log.Info("App", $"=== Camelot View 101 {versione} avviato ===");
        // I collegamenti ai dati sbagliati nel registro, come avvisi [Binding]: di suo WPF tace
        BindingErrorListener.Register();

        // Argomenti da riga di comando: avvio in modalità tutto schermo (kiosk)
        StartFullscreenArg = e.Args.Any(a =>
            a.Equals("--fullscreen", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--kiosk", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("/fullscreen", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("/kiosk", StringComparison.OrdinalIgnoreCase));
        if (StartFullscreenArg)
            Log.Info("App", "Argomento --fullscreen/--kiosk rilevato: avvio a tutto schermo");

        NoHardwareDecodingArg = e.Args.Any(a => a.Equals("--no-hwdec", StringComparison.OrdinalIgnoreCase));
        if (NoHardwareDecodingArg)
            Log.Info("App", "Argomento --no-hwdec rilevato: decodifica video con il processore");
        Log.Info("Gpu", GpuInfo.DescribeForLog());

        if (ArgumentValue(e.Args, "--config") is string configPath)
        {
            ConfigPathArg = System.IO.Path.GetFullPath(configPath);
            Log.Info("App", $"Argomento --config rilevato: configurazione in {ConfigPathArg}");
        }

        // Prima di qualunque testo: avviso dell'istanza già aperta, configurazione iniziale, finestra principale
        ApplyLanguage(e.Args);

        // --output-dir <cartella>: esportazioni e istantanee lì, senza «Salva con nome» né appunti
        OutputFolder.Use(ArgumentValue(e.Args, "--output-dir"));
        if (OutputFolder.Fixed != null)
            Log.Info("App", $"Argomento --output-dir rilevato: esportazioni e istantanee in {OutputFolder.Fixed}");

        // Avvio automatico all'accesso (collegamento in Esecuzione automatica):
        // l'app applica il ritardo configurato prima di connettersi
        AutostartArg = e.Args.Any(a => a.Equals(AutostartService.AutostartArgument, StringComparison.OrdinalIgnoreCase));
        if (AutostartArg)
            Log.Info("App", "Argomento --autostart rilevato: avvio automatico di Windows");

        // Spegnimento/logoff di Windows: non bloccare mai la chiusura del sistema
        // (linee guida Windows). Teardown rapido delle sessioni RTSP e uscita.
        SessionEnding += (s, args) =>
        {
            Log.Info("App", $"Fine sessione Windows ({args.ReasonSessionEnding}): chiusura rapida");
            IsShuttingDown = true;
            if (MainWindow is MainWindow mw)
                mw.RequestSessionEndTeardown();
        };

        // Impedisce istanze multiple: una seconda istanza raddoppierebbe le
        // connessioni RTSP saturando gli slot di NVR/telecamere (max ~5 ciascuna)
        _singleInstanceMutex = new Mutex(true, @"Local\CamelotView_SingleInstance", out var isFirstInstance);
        if (!isFirstInstance)
        {
            Log.Info("App", "Istanza già in esecuzione: chiusura");
            ShowAlreadyRunning();
            Shutdown();
            return;
        }

        base.OnStartup(e);

        // Gestori di crash globali
        DispatcherUnhandledException += (_, ex) =>
        {
            Log.Error("App", "Eccezione non gestita sul thread UI", ex.Exception);

            // Durante il teardown di chiusura i player LibVLC distruggono le
            // finestre native dei VideoView da un thread in background: WPF
            // riceve WM_DESTROY su handle già morti (Win32Exception 1400).
            // Race attesa e innocua: il processo sta per uscire via
            // Environment.Exit, un popup verrebbe ucciso a metà.
            if (IsShuttingDown)
            {
                ex.Handled = true;
                return;
            }

            ShowUnexpectedError();
            // Lo stato UI è inaffidabile dopo un crash del dispatcher: si esce. Prima però le
            // sessioni RTSP ricevono il TEARDOWN (con un limite di tempo): un'uscita secca le
            // lascerebbe appese sul dispositivo, che ne regge poche
            ex.Handled = true;
            IsShuttingDown = true;
            if (MainWindow is MainWindow mw)
                mw.EmergencyTeardownAndExit(1);
            else
                Environment.Exit(1);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            // Niente UI: può essere un thread non-UI; nessun Exit: il runtime
            // sta già terminando
            Log.Error("App", "Eccezione non gestita (AppDomain)", ex.ExceptionObject as Exception);
        };

        TaskScheduler.UnobservedTaskException += (_, ex) =>
        {
            Log.Error("App", "Task exception non osservata", ex.Exception);
            ex.SetObserved();
        };

        // Inizializza LibVLC una sola volta all'avvio
        Services.VlcEngine.Initialize();
    }
}
