using System.Globalization;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using CamelotView.Localization;
using CamelotView.Services;

namespace CamelotView;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "The single-instance mutex must live as long as the process: Windows releases it on exit")]
public partial class App : Application
{
    private static volatile bool _isShuttingDown;

    /// <summary>
    /// Set by MainWindow when the exit teardown starts: from that
    /// moment the exceptions on the UI thread are benign races of the forced
    /// shutdown and must not show the crash popup.
    /// </summary>
    public static bool IsShuttingDown
    {
        get => _isShuttingDown;
        set => _isShuttingDown = value;
    }

    /// <summary>
    /// True if the application was started with --fullscreen (or --kiosk):
    /// MainWindow enters full screen mode after the first layout.
    /// </summary>
    public static bool StartFullscreenArg { get; private set; }

    /// <summary>True if started from the start-with-Windows shortcut (--autostart).</summary>
    public static bool AutostartArg { get; private set; }

    /// <summary>
    /// True if the application was started with --no-hwdec: for this run the video
    /// decoding is done by the processor, whatever the setting says. It serves to
    /// compare the two modes without touching the configuration.
    /// </summary>
    public static bool NoHardwareDecodingArg { get; private set; }

    /// <summary>
    /// Configuration file given with "--config &lt;file&gt;", or null for the usual one in
    /// %LocalAppData%. It serves to try the program from scratch without touching the real
    /// configuration (if the file does not exist the first-run wizard starts).
    /// </summary>
    public static string? ConfigPathArg { get; private set; }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("CodeQuality", "IDE0052:Remove unread private members",
        Justification = "The single-instance mutex holds as long as the object stays alive: the field is there to keep it, not to read it")]
    private Mutex? _singleInstanceMutex;

    /// <summary>The value that follows an argument on the command line ("--name value"), or null.</summary>
    private static string? ArgumentValue(string[] args, string name)
    {
        var index = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    /// <summary>
    /// Language of the interface: "--lang &lt;it|en&gt;" before the configuration, otherwise the one
    /// of Windows. The configuration file is read without loading it: here it cannot be
    /// rewritten yet, another instance might be using it.
    /// </summary>
    private static void ApplyLanguage(string[] args)
    {
        var language = AppLanguage.Decide(ArgumentValue(args, "--lang"), new ConfigService(ConfigPathArg).ReadLanguage());
        AppLanguage.Apply(language);
        Log.Info("App", $"Interface language: {CultureInfo.CurrentUICulture.Name} ({language ?? "from Windows"})");
    }

    /// <summary>
    /// The released version with the commit it was built from ("0.1.0+3f2a…"). The assembly
    /// version cannot be used: the project does not set it (see the WPF build rule).
    /// </summary>
    private static string ReleaseVersion() =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    /// <summary>Warning to the user: another instance of the program is already open (or still closing).</summary>
    private static void ShowAlreadyRunning() =>
        MessageBox.Show(CommonText.AlreadyRunning, CommonText.AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);

    /// <summary>Warning to the user before the exit for an unexpected error, with the log to look at.</summary>
    private static void ShowUnexpectedError() =>
        MessageBox.Show(TextLookup.Format(CommonText.UnexpectedError, Log.CurrentLogFile), CommonText.ErrorCaption,
            MessageBoxButton.OK, MessageBoxImage.Error);

    protected override void OnStartup(StartupEventArgs e)
    {
        // Start the logging to file before any other operation.
        // --log-dir <folder>: the log goes there instead of the user's folder
        Log.Initialize(ArgumentValue(e.Args, "--log-dir"));
        // --verbose: the detail too in the log (clicks, internal steps), to investigate a problem
        if (e.Args.Any(a => a.Equals("--verbose", StringComparison.OrdinalIgnoreCase)))
            Log.MinimumLevel = LogLevel.Debug;
        Log.Info("App", $"=== Camelot View 101 {ReleaseVersion()} started ===");
        // Wrong data bindings in the log, as [Binding] warnings: on its own WPF stays silent
        BindingErrorListener.Register();

        // Command line arguments: start in full screen mode (kiosk)
        StartFullscreenArg = e.Args.Any(a =>
            a.Equals("--fullscreen", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--kiosk", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("/fullscreen", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("/kiosk", StringComparison.OrdinalIgnoreCase));
        if (StartFullscreenArg)
            Log.Info("App", "Argument --fullscreen/--kiosk found: starting in full screen");

        NoHardwareDecodingArg = e.Args.Any(a => a.Equals("--no-hwdec", StringComparison.OrdinalIgnoreCase));
        if (NoHardwareDecodingArg)
            Log.Info("App", "Argument --no-hwdec found: video decoding on the processor");
        Log.Info("Gpu", GpuInfo.DescribeForLog());

        if (ArgumentValue(e.Args, "--config") is string configPath)
        {
            ConfigPathArg = System.IO.Path.GetFullPath(configPath);
            Log.Info("App", $"Argument --config found: configuration in {ConfigPathArg}");
        }

        // Before any text: warning of the instance already open, first-run wizard, main window
        ApplyLanguage(e.Args);

        // --output-dir <folder>: exports and snapshots there, without "Save as" or clipboard
        OutputFolder.Use(ArgumentValue(e.Args, "--output-dir"));
        if (OutputFolder.Fixed != null)
            Log.Info("App", $"Argument --output-dir found: exports and snapshots in {OutputFolder.Fixed}");

        // Start at sign-in (shortcut in the Startup folder):
        // the app applies the configured delay before connecting
        AutostartArg = e.Args.Any(a => a.Equals(AutostartService.AutostartArgument, StringComparison.OrdinalIgnoreCase));
        if (AutostartArg)
            Log.Info("App", "Argument --autostart found: start with Windows");

        // Windows shutdown/logoff: never block the system shutdown
        // (Windows guidelines). Quick teardown of the RTSP sessions and exit.
        SessionEnding += (s, args) =>
        {
            Log.Info("App", $"Windows session ending ({args.ReasonSessionEnding}): quick exit");
            IsShuttingDown = true;
            if (MainWindow is MainWindow mw)
                mw.RequestSessionEndTeardown();
        };

        // Prevents multiple instances: a second instance would double the
        // RTSP connections, saturating the slots of NVR/cameras (max ~5 each)
        _singleInstanceMutex = new Mutex(true, @"Local\CamelotView_SingleInstance", out var isFirstInstance);
        if (!isFirstInstance)
        {
            Log.Info("App", "Instance already running: exiting");
            ShowAlreadyRunning();
            Shutdown();
            return;
        }

        base.OnStartup(e);

        // Global crash handlers
        DispatcherUnhandledException += (_, ex) =>
        {
            Log.Error("App", "Unhandled exception on the UI thread", ex.Exception);

            // During the exit teardown the LibVLC players destroy the
            // native windows of the VideoViews from a background thread: WPF
            // receives WM_DESTROY on handles already dead (Win32Exception 1400).
            // Expected and harmless race: the process is about to exit via
            // Environment.Exit, a popup would be killed halfway.
            if (IsShuttingDown)
            {
                ex.Handled = true;
                return;
            }

            ShowUnexpectedError();
            // The UI state is unreliable after a crash of the dispatcher: exit. First, though, the
            // RTSP sessions receive the TEARDOWN (with a time limit): an abrupt exit would
            // leave them hanging on the device, which supports few of them
            ex.Handled = true;
            IsShuttingDown = true;
            if (MainWindow is MainWindow mw)
                mw.EmergencyTeardownAndExit(1);
            else
                Environment.Exit(1);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            // No UI: it can be a non-UI thread; no Exit: the runtime
            // is already terminating
            Log.Error("App", "Unhandled exception (AppDomain)", ex.ExceptionObject as Exception);
        };

        TaskScheduler.UnobservedTaskException += (_, ex) =>
        {
            Log.Error("App", "Unobserved task exception", ex.Exception);
            ex.SetObserved();
        };

        // Initialize LibVLC only once at start-up
        Services.VlcEngine.Initialize();
    }
}
