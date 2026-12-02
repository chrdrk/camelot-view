using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using CamelotView.UiTests.Fakes;
using Xunit.Abstractions;

namespace CamelotView.UiTests;

/// <summary>
/// Il pilota del programma per una prova: prende il turno (un avvio alla volta sul PC), scrive la
/// configurazione di prova in una cartella temporanea, avvia l'eseguibile con
/// <c>--config … --verbose</c>, trova i controlli per identificativo e, alla fine, chiude il
/// programma come farebbe l'utente e controlla che abbia lasciato tutto in ordine: uscito da
/// solo, ogni sessione RTSP chiusa con TEARDOWN, nessun errore di collegamento ai dati né riga
/// d'errore nel registro.
/// </summary>
public sealed partial class AppSession : IDisposable
{
    public const string MainWindowTitle = "Camelot View 101";

    private static readonly TimeSpan LockTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(25);

    private readonly ITestOutputHelper _output;
    private readonly LaunchLock _lock;
    private readonly string _folder;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private bool _closed;
    private bool _verified;

    private AppSession(ITestOutputHelper output, LaunchLock launchLock, string folder, FakeRecorder? recorder)
    {
        _output = output;
        _lock = launchLock;
        _folder = folder;
        Recorder = recorder;
        ConfigPath = Path.Combine(folder, "config-prova.json");
    }

    public Process Process { get; private set; } = null!;

    public FakeRecorder? Recorder { get; }

    /// <summary>Il file di configurazione di questa prova (in una cartella temporanea, cancellata alla fine).</summary>
    public string ConfigPath { get; }

    /// <summary>Dove il programma salva esportazioni e istantanee (<c>--output-dir</c>), nella cartella della prova.</summary>
    public string OutputFolder => Path.Combine(_folder, "uscita");

    public AppLog Log { get; private set; } = null!;

    public int ProcessId => Process.Id;

    /// <summary>
    /// Avvia il programma. Con <paramref name="config"/> null il file di configurazione non esiste:
    /// è il primo avvio, con la configurazione iniziale.
    /// </summary>
    public static AppSession Start(ITestOutputHelper output, FakeRecorder? recorder, JsonObject? config, params string[] extraArgs)
    {
        var exe = AppUnderTest.ExePath;
        Assert.True(File.Exists(exe), $"Eseguibile da provare non trovato: {exe} (compila il progetto, o indica {AppUnderTest.ExeVariable})");

        var launchLock = LaunchLock.Acquire(LockTimeout);
        var folder = Path.Combine(Path.GetTempPath(), "CamelotView.UiTests", Guid.NewGuid().ToString("N")[..12]);
        var session = new AppSession(output, launchLock, folder, recorder);
        try
        {
            Assert.False(AppUnderTest.IsRunning(), "CamelotView è già in esecuzione: le prove non chiudono un'istanza che non hanno avviato");
            Directory.CreateDirectory(folder);
            if (config != null) TestConfig.Write(session.ConfigPath, config);
            session.Launch(exe, extraArgs);
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    private void Launch(string exe, string[] extraArgs)
    {
        var logFolder = Path.Combine(Path.GetDirectoryName(ConfigPath)!, "logs");
        Log = AppLog.MarkStart(logFolder);
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };
        info.ArgumentList.Add("--config");
        info.ArgumentList.Add(ConfigPath);
        info.ArgumentList.Add("--verbose");
        info.ArgumentList.Add("--log-dir");
        info.ArgumentList.Add(logFolder);
        // Esportazioni e istantanee nella cartella della prova: niente «Salva con nome», niente
        // file nelle cartelle dell'utente, niente appunti
        info.ArgumentList.Add("--output-dir");
        info.ArgumentList.Add(OutputFolder);
        // Le prove leggono i testi in italiano: lingua fissa, qualunque sia quella di Windows (una
        // prova che vuole un'altra lingua passa il suo «--lang»)
        if (!extraArgs.Contains("--lang", StringComparer.OrdinalIgnoreCase))
        {
            info.ArgumentList.Add("--lang");
            info.ArgumentList.Add("it");
        }
        foreach (var arg in extraArgs) info.ArgumentList.Add(arg);
        // Nessuna opzione LibVLC in più ereditata da chi lancia le prove
        info.Environment.Remove("CAMELOTVIEW_VLC_ARGS");

        Process = Process.Start(info) ?? throw new InvalidOperationException($"Avvio non riuscito: {exe}");
        _output.WriteLine($"Avviato {exe} (processo {Process.Id})");
        Wait.For(() => Process.HasExited || TopWindows().Count > 0, TimeSpan.FromSeconds(30),
            () => "nessuna finestra del programma");
        Assert.False(Process.HasExited, $"Il programma è uscito subito (codice {SafeExitCode()})");
        Note("prima finestra a video");
    }

    /// <summary>Scrive nell'uscita della prova, con i secondi dall'avvio.</summary>
    public void Note(string text) => _output.WriteLine($"{_clock.Elapsed.TotalSeconds,6:F1} s  {text}");

    // ------------------------------------------------------------------ finestre e controlli

    /// <summary>Le finestre di primo livello del processo (finestra principale, finestre di dialogo).</summary>
    public List<AutomationElement> TopWindows()
    {
        // Le finestre visibili del processo da Windows, poi una per una a UI Automation: chiedere
        // a UI Automation i figli del desktop interroga ogni finestra di ogni programma, ed è lento
        var handles = new List<IntPtr>();
        uint pid = (uint)Process.Id;
        EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd) && GetWindowThreadProcessId(hwnd, out var owner) != 0 && owner == pid) handles.Add(hwnd);
            return true;
        }, IntPtr.Zero);

        var windows = new List<AutomationElement>();
        foreach (var hwnd in handles)
        {
            try
            {
                windows.Add(AutomationElement.FromHandle(hwnd));
            }
            catch (ElementNotAvailableException)
            {
                // Chiusa nel frattempo
            }
        }
        return windows;
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    /// <summary>Le finestre di primo livello del processo, con classe e rettangolo: per le note e i messaggi.</summary>
    public string DescribeWindows() => string.Join(" | ", TopWindows().Select(w => Safe(() =>
    {
        var r = w.Current.BoundingRectangle;
        return $"«{w.Current.Name}» {w.Current.ClassName} {r.Width:0}x{r.Height:0} a {r.X:0},{r.Y:0}{(w.Current.IsOffscreen ? " fuori schermo" : "")}";
    }, "(chiusa)")));

    /// <summary>Legge una proprietà di una finestra che può chiudersi proprio in quel momento.</summary>
    private static T Safe<T>(Func<T> read, T whenGone)
    {
        try
        {
            return read();
        }
        catch (ElementNotAvailableException)
        {
            return whenGone;
        }
    }

    /// <summary>
    /// Finestre video di LibVLC che stanno da sole sul desktop invece che dentro un riquadro: il
    /// segno che un player è rimasto senza la sua finestra (LibVLC ne apre una sua).
    /// </summary>
    public List<string> StrayVideoWindows() =>
        TopWindows().Where(w => Safe(() => w.Current.ClassName.StartsWith("VLC", StringComparison.Ordinal) || w.Current.Name.StartsWith("VLC", StringComparison.Ordinal), false))
            .Select(w => Safe(() => $"«{w.Current.Name}» {w.Current.BoundingRectangle}", "(chiusa)")).ToList();

    /// <summary>La finestra principale, quando c'è (durante la configurazione iniziale non c'è ancora).</summary>
    public AutomationElement? MainWindow => TopWindows().FirstOrDefault(w => Safe(() => w.Current.Name, "") == MainWindowTitle);

    public AutomationElement WaitForMainWindow(TimeSpan? timeout = null) =>
        Wait.ForValue(() => MainWindow, timeout ?? TimeSpan.FromSeconds(30))
        ?? throw new InvalidOperationException("La finestra principale non è comparsa");

    /// <summary>
    /// Un controllo per identificativo (x:Name), in tutte le finestre del processo. Null se non c'è.
    /// Le finestre possedute (dialoghi, barre dei riquadri video) UI Automation le mostra a volte
    /// come figlie della finestra principale, a volte come finestre a sé: si guarda ovunque.
    /// </summary>
    public AutomationElement? TryFind(string automationId)
    {
        foreach (var window in TopWindows())
        {
            try
            {
                if (window.Current.AutomationId == automationId) return window;
                var found = window.FindById(automationId);
                if (found != null) return found;
            }
            catch (ElementNotAvailableException)
            {
                // La finestra si è chiusa mentre la si guardava
            }
        }
        return null;
    }

    /// <summary>Un controllo che deve esserci: lo aspetta fino alla scadenza, poi la prova fallisce.</summary>
    public AutomationElement Find(string automationId, TimeSpan? timeout = null) =>
        Wait.ForValue(() => TryFind(automationId), timeout ?? TimeSpan.FromSeconds(10))
        ?? throw new InvalidOperationException($"Controllo «{automationId}» non trovato");

    /// <summary>Tutti i controlli con quell'identificativo (per esempio i nomi dei riquadri), senza doppioni.</summary>
    public List<AutomationElement> FindAll(string automationId)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<AutomationElement>();
        var condition = new PropertyCondition(AutomationElement.AutomationIdProperty, automationId);
        foreach (var window in TopWindows())
        {
            try
            {
                foreach (AutomationElement e in window.FindAll(TreeScope.Descendants, condition))
                    if (seen.Add(string.Join(",", e.GetRuntimeId()))) result.Add(e);
            }
            catch (ElementNotAvailableException)
            {
                // Finestra chiusa nel frattempo
            }
        }
        return result;
    }

    /// <summary>Il testo di un controllo (testo fisso o campo), stringa vuota se non c'è.</summary>
    public string Text(string automationId)
    {
        try
        {
            return TryFind(automationId)?.Value() ?? string.Empty;
        }
        catch (ElementNotAvailableException)
        {
            return string.Empty;
        }
    }

    public bool IsShown(string automationId) => TryFind(automationId).IsShown();

    /// <summary>Una finestra di messaggio di Windows (MessageBox) del programma, se ce n'è una aperta.</summary>
    public AutomationElement? MessageBox()
    {
        var dialog = new AndCondition(
            new PropertyCondition(AutomationElement.ClassNameProperty, "#32770"),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window));
        foreach (var window in TopWindows())
        {
            var found = Safe(() => window.Current.ClassName == "#32770" ? window : window.FindFirst(TreeScope.Descendants, dialog), null);
            if (found != null) return found;
        }
        return null;
    }

    /// <summary>Preme un pulsante di una finestra di messaggio: «6» = Sì, «7» = No, «1»/«2» = OK.</summary>
    public string AnswerMessageBox(params string[] buttonIds)
    {
        var box = Wait.ForValue(MessageBox, TimeSpan.FromSeconds(10)) ?? throw new InvalidOperationException("Nessuna finestra di messaggio");
        var text = string.Join(" ", box.FindAllOfType(ControlType.Text).Select(t => t.Current.Name));
        // Solo i pulsanti del messaggio: la barra del titolo ha i suoi, con altri identificativi
        var buttons = box.FindAllOfType(ControlType.Button);
        var button = buttonIds.Select(id => buttons.FirstOrDefault(b => b.Current.AutomationId == id)).FirstOrDefault(b => b != null)
                     ?? throw new InvalidOperationException($"Nella finestra di messaggio «{text}» non c'è il pulsante {string.Join("/", buttonIds)}; " +
                                                            $"ci sono: {string.Join(", ", buttons.Select(b => $"{b.Current.AutomationId}=«{b.Current.Name}»"))}");
        // Il comando di UI Automation su una finestra di messaggio che non è in primo piano a volte
        // viene rifiutato (errori diversi da una corsa all'altra): le si manda direttamente il
        // comando del pulsante (WM_COMMAND con il suo identificativo), quello che riceverebbe da un
        // clic, senza portarla in primo piano
        int id = int.Parse(button.Current.AutomationId, System.Globalization.CultureInfo.InvariantCulture);
        PostMessage(new IntPtr(box.Current.NativeWindowHandle), WmCommand, id, button.Current.NativeWindowHandle);
        Wait.For(() => MessageBox() == null, TimeSpan.FromSeconds(5), () => "la finestra di messaggio non si è chiusa");
        return text;
    }

    // ------------------------------------------------------------------ barra di stato e flussi

    [GeneratedRegex(@"(\d+)/(\d+) stream")]
    private static partial Regex StreamCounter();

    /// <summary>Il contatore dei flussi nella barra di stato («connessi/a video»), o null se non c'è.</summary>
    public (int Connected, int Shown)? StreamCount()
    {
        var m = StreamCounter().Match(Text("ConnectionInfo"));
        return m.Success ? (int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture),
                            int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)) : null;
    }

    /// <summary>Aspetta che la barra di stato dica «n/n stream».</summary>
    public void WaitForStreams(int expected, TimeSpan? timeout = null)
    {
        Wait.For(() => StreamCount() is var (c, s) && c == expected && s == expected, timeout ?? TimeSpan.FromSeconds(20),
            () => $"la barra di stato dice «{Text("ConnectionInfo")}», attesi {expected}/{expected} flussi");
        Note($"barra di stato: {Text("ConnectionInfo")}");
    }

    /// <summary>I nomi delle telecamere nei riquadri a video.</summary>
    public List<string> TileNames() =>
        FindAll("CameraNameText").Where(e => e.IsShown()).Select(e => e.Current.Name).Order(StringComparer.Ordinal).ToList();

    // ------------------------------------------------------------------ tasti

    private const uint WmKeyDown = 0x0100;
    private const uint WmKeyUp = 0x0101;
    private const uint WmClose = 0x0010;
    private const uint WmCommand = 0x0111;

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// Manda un tasto alla finestra principale come messaggio di Windows, senza portarla in primo
    /// piano: non arriva ad altri programmi anche se l'utente sta scrivendo altrove.
    /// </summary>
    public void PressKey(int virtualKey)
    {
        var window = MainWindow ?? throw new InvalidOperationException("Finestra principale assente");
        var hwnd = new IntPtr(window.Current.NativeWindowHandle);
        PostMessage(hwnd, WmKeyDown, virtualKey, 1);
        PostMessage(hwnd, WmKeyUp, virtualKey, unchecked((int)0xC0000001));
    }

    // ------------------------------------------------------------------ chiusura e verifica

    /// <summary>
    /// Chiude il programma come l'utente (chiusura della finestra) e controlla che abbia lasciato
    /// tutto in ordine. <paramref name="tolerated"/>: righe d'errore del registro attese dalla prova.
    /// </summary>
    public void CloseAndVerify(params Regex[] tolerated)
    {
        var problems = Close();
        problems.AddRange(Verify(tolerated));
        _verified = true;
        Report(problems);
    }

    /// <summary>
    /// Il programma si è chiuso da solo (per esempio la chiusura programmata): aspetta l'uscita e fa
    /// gli stessi controlli di <see cref="CloseAndVerify"/>.
    /// </summary>
    public void VerifyExitedByItself(TimeSpan timeout, params Regex[] tolerated)
    {
        var problems = new List<string>();
        if (!Process.WaitForExit(timeout))
            problems.Add($"il programma non si è chiuso da solo entro {timeout.TotalSeconds:0} s");
        problems.AddRange(Close());
        problems.AddRange(Verify(tolerated));
        _verified = true;
        Report(problems);
    }

    private List<string> Close()
    {
        var problems = new List<string>();
        if (_closed) return problems;
        _closed = true;

        if (!Process.HasExited)
        {
            var clock = Stopwatch.StartNew();
            Note($"finestre del processo alla chiusura: {DescribeWindows()}");
            problems.AddRange(StrayVideoWindows().Select(w => $"finestra video di LibVLC fuori dai riquadri: {w}"));
            // Come la X della finestra: WM_CLOSE alla finestra principale. Process.CloseMainWindow
            // sceglie da sé la finestra e può prenderne un'altra del processo (un menu a comparsa)
            var main = MainWindow;
            if (main != null) PostMessage(new IntPtr(main.Current.NativeWindowHandle), WmClose, 0, 0);
            else Process.CloseMainWindow();
            if (Process.WaitForExit(CloseTimeout))
            {
                Note($"programma chiuso in {clock.Elapsed.TotalSeconds:F1} s (codice {Process.ExitCode})");
            }
            else
            {
                problems.Add($"il programma non si è chiuso entro {CloseTimeout.TotalSeconds:0} s: terminato a forza");
                Process.Kill(entireProcessTree: true);
                Process.WaitForExit(5000);
            }
        }
        if (Process.HasExited && Process.ExitCode != 0)
            problems.Add($"codice di uscita {Process.ExitCode}");

        if (Recorder != null && !Recorder.WaitForAllClosed(TimeSpan.FromSeconds(5)))
            problems.Add($"dopo la chiusura restano {Recorder.Rtsp.OpenConnections} collegamenti RTSP e {Recorder.Rtsp.OpenSessions} sessioni");
        return problems;
    }

    [GeneratedRegex(@"\[Binding\]")]
    private static partial Regex BindingLine();

    [GeneratedRegex(@"\] (ERRORE|ERROR) \[")]
    private static partial Regex ErrorLine();

    private List<string> Verify(Regex[] tolerated)
    {
        var problems = new List<string>();
        if (Recorder != null)
        {
            var rtsp = Recorder.Rtsp;
            if (rtsp.SessionsWithoutTeardown > 0)
                problems.Add($"{rtsp.SessionsWithoutTeardown} sessioni RTSP chiuse senza TEARDOWN");
            problems.AddRange(Recorder.Web.Violations.Select(v => $"interfaccia web: {v}"));
            // Riproduzione veloce: dopo il TEARDOWN il client deve leggere finché il registratore
            // tace, poi chiudere. Un RESET su quello vero può far perdere il TEARDOWN
            problems.AddRange(rtsp.Playbacks.Where(p => p.End is FakePlaybackEnd.ResetAfterTeardown or FakePlaybackEnd.LeftOpenAfterTeardown)
                .Select(p => $"riproduzione chiusa male: {p}"));
            foreach (var playback in rtsp.Playbacks) Note($"riproduzione: {playback}");
            Note($"finto registratore: {string.Join(", ", rtsp.Counts.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key}={k.Value}"))}; " +
                 $"accessi web {Recorder.Web.Logins}");
        }

        var lines = Log.Lines();
        problems.AddRange(lines.Where(l => BindingLine().IsMatch(l)).Select(l => $"collegamento ai dati: {l}"));
        problems.AddRange(lines.Where(l => ErrorLine().IsMatch(l) && !tolerated.Any(t => t.IsMatch(l))).Select(l => $"errore nel registro: {l}"));
        return problems;
    }

    private void Report(List<string> problems)
    {
        if (problems.Count == 0) return;
        var text = new StringBuilder("Il programma non ha lasciato tutto in ordine:").AppendLine();
        foreach (var p in problems) text.Append("  - ").AppendLine(p);
        Assert.Fail(text.Append(Diagnostics()).ToString());
    }

    /// <summary>Registro del programma e del finto registratore, da allegare a un esito negativo.</summary>
    public string Diagnostics()
    {
        var text = new StringBuilder();
        text.AppendLine().AppendLine("--- registro del programma (ultime righe)").AppendLine(Log?.Tail() ?? "");
        if (Recorder != null)
        {
            var fake = Recorder.Transcript().Split(Environment.NewLine);
            text.AppendLine("--- finto registratore (ultime righe)").AppendLine(string.Join(Environment.NewLine, fake.TakeLast(60)));
        }
        return text.ToString();
    }

    private int? SafeExitCode()
    {
        try { return Process.HasExited ? Process.ExitCode : null; }
        catch (InvalidOperationException) { return null; }
    }

    public void Dispose()
    {
        try
        {
            if (Process != null)
            {
                // Una prova fallita a metà: si chiude comunque, senza aggiungere altri errori
                if (!_closed) Close();
                if (!Process.HasExited)
                {
                    Process.Kill(entireProcessTree: true);
                    Process.WaitForExit(5000);
                }
                if (!_verified) _output.WriteLine(Diagnostics());
                Process.Dispose();
            }
        }
        finally
        {
            _lock.Dispose();
            DeleteFolder();
        }
    }

    private void DeleteFolder()
    {
        for (int attempt = 0; attempt < 5 && Directory.Exists(_folder); attempt++)
        {
            try
            {
                Directory.Delete(_folder, recursive: true);
            }
            catch (IOException)
            {
                Thread.Sleep(300);
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(300);
            }
        }
    }
}
