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
/// The program's driver for one test: it takes its turn (one start at a time on the PC), writes the
/// test configuration to a temporary folder, starts the executable with
/// <c>--config … --verbose</c>, finds the controls by identifier and, at the end, closes the
/// program as the user would and checks that it left everything in order: exited by
/// itself, every RTSP session closed with TEARDOWN, no data binding error nor error line
/// in the log.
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
        ConfigPath = Path.Combine(folder, "config-test.json");
    }

    public Process Process { get; private set; } = null!;

    public FakeRecorder? Recorder { get; }

    /// <summary>The configuration file of this test (in a temporary folder, deleted at the end).</summary>
    public string ConfigPath { get; }

    /// <summary>Where the program saves exports and snapshots (<c>--output-dir</c>), in the test folder.</summary>
    public string OutputFolder => Path.Combine(_folder, "output");

    public AppLog Log { get; private set; } = null!;

    public int ProcessId => Process.Id;

    /// <summary>
    /// Starts the program. With <paramref name="config"/> null the configuration file does not exist:
    /// it is the first start, with the first-run wizard.
    /// </summary>
    public static AppSession Start(ITestOutputHelper output, FakeRecorder? recorder, JsonObject? config, params string[] extraArgs)
    {
        var exe = AppUnderTest.ExePath;
        Assert.True(File.Exists(exe), $"Executable under test not found: {exe} (build the project, or set {AppUnderTest.ExeVariable})");

        var launchLock = LaunchLock.Acquire(LockTimeout);
        var folder = Path.Combine(Path.GetTempPath(), "CamelotView.UiTests", Guid.NewGuid().ToString("N")[..12]);
        var session = new AppSession(output, launchLock, folder, recorder);
        try
        {
            Assert.False(AppUnderTest.IsRunning(), "CamelotView is already running: the tests do not close an instance they did not start");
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
        // Exports and snapshots in the test folder: no "Save as", no
        // files in the user's folders, no clipboard
        info.ArgumentList.Add("--output-dir");
        info.ArgumentList.Add(OutputFolder);
        // The tests read the texts in English: fixed language, whatever the Windows one is (a
        // test that wants another language passes its own "--lang")
        if (!extraArgs.Contains("--lang", StringComparer.OrdinalIgnoreCase))
        {
            info.ArgumentList.Add("--lang");
            info.ArgumentList.Add("en");
        }
        foreach (var arg in extraArgs) info.ArgumentList.Add(arg);
        // No extra LibVLC options inherited from whoever runs the tests
        info.Environment.Remove("CAMELOTVIEW_VLC_ARGS");

        Process = Process.Start(info) ?? throw new InvalidOperationException($"Start failed: {exe}");
        _output.WriteLine($"Started {exe} (process {Process.Id})");
        Wait.For(() => Process.HasExited || TopWindows().Count > 0, TimeSpan.FromSeconds(30),
            () => "no window of the program");
        Assert.False(Process.HasExited, $"The program exited at once (code {SafeExitCode()})");
        Note("first window on screen");
    }

    /// <summary>Writes to the test output, with the seconds since start-up.</summary>
    public void Note(string text) => _output.WriteLine($"{_clock.Elapsed.TotalSeconds,6:F1} s  {text}");

    // ------------------------------------------------------------------ windows and controls

    /// <summary>The top-level windows of the process (main window, dialogs).</summary>
    public List<AutomationElement> TopWindows()
    {
        // The visible windows of the process from Windows, then one by one to UI Automation: asking
        // UI Automation for the children of the desktop queries every window of every program, and is slow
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
                // Closed in the meantime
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

    /// <summary>The top-level windows of the process, with class and rectangle: for notes and messages.</summary>
    public string DescribeWindows() => string.Join(" | ", TopWindows().Select(w => Safe(() =>
    {
        var r = w.Current.BoundingRectangle;
        return $"«{w.Current.Name}» {w.Current.ClassName} {r.Width:0}x{r.Height:0} at {r.X:0},{r.Y:0}{(w.Current.IsOffscreen ? " off screen" : "")}";
    }, "(closed)")));

    /// <summary>Reads a property of a window that can close right at that moment.</summary>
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
    /// LibVLC video windows standing alone on the desktop instead of inside a tile: the
    /// sign that a player was left without its window (LibVLC opens one of its own).
    /// </summary>
    public List<string> StrayVideoWindows() =>
        TopWindows().Where(w => Safe(() => w.Current.ClassName.StartsWith("VLC", StringComparison.Ordinal) || w.Current.Name.StartsWith("VLC", StringComparison.Ordinal), false))
            .Select(w => Safe(() => $"«{w.Current.Name}» {w.Current.BoundingRectangle}", "(closed)")).ToList();

    /// <summary>The main window, when there is one (during the first-run wizard there is none yet).</summary>
    public AutomationElement? MainWindow => TopWindows().FirstOrDefault(w => Safe(() => w.Current.Name, "") == MainWindowTitle);

    public AutomationElement WaitForMainWindow(TimeSpan? timeout = null) =>
        Wait.ForValue(() => MainWindow, timeout ?? TimeSpan.FromSeconds(30))
        ?? throw new InvalidOperationException("The main window did not appear");

    /// <summary>
    /// A control by identifier (x:Name), in all the windows of the process. Null if it is not there.
    /// Owned windows (dialogs, bars of the video tiles) UI Automation shows sometimes
    /// as children of the main window, sometimes as windows of their own: it looks everywhere.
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
                // The window closed while it was being looked at
            }
        }
        return null;
    }

    /// <summary>A control that must be there: it waits for it up to the timeout, then the test fails.</summary>
    public AutomationElement Find(string automationId, TimeSpan? timeout = null) =>
        Wait.ForValue(() => TryFind(automationId), timeout ?? TimeSpan.FromSeconds(10))
        ?? throw new InvalidOperationException($"Control «{automationId}» not found");

    /// <summary>All the controls with that identifier (for example the tile names), without duplicates.</summary>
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
                // Window closed in the meantime
            }
        }
        return result;
    }

    /// <summary>The text of a control (static text or field), empty string if it is not there.</summary>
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

    /// <summary>A Windows message box (MessageBox) of the program, if one is open.</summary>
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

    /// <summary>Presses a button of a message box: "6" = Yes, "7" = No, "1"/"2" = OK.</summary>
    public string AnswerMessageBox(params string[] buttonIds)
    {
        var box = Wait.ForValue(MessageBox, TimeSpan.FromSeconds(10)) ?? throw new InvalidOperationException("No message box");
        var text = string.Join(" ", box.FindAllOfType(ControlType.Text).Select(t => t.Current.Name));
        // Only the buttons of the message: the title bar has its own, with other identifiers
        var buttons = box.FindAllOfType(ControlType.Button);
        var button = buttonIds.Select(id => buttons.FirstOrDefault(b => b.Current.AutomationId == id)).FirstOrDefault(b => b != null)
                     ?? throw new InvalidOperationException($"In the message box «{text}» there is no button {string.Join("/", buttonIds)}; " +
                                                            $"there are: {string.Join(", ", buttons.Select(b => $"{b.Current.AutomationId}=«{b.Current.Name}»"))}");
        // The UI Automation command on a message box that is not in the foreground is sometimes
        // refused (different errors from one run to the next): it is sent the button's
        // command directly (WM_COMMAND with its identifier), the one it would receive from a
        // click, without bringing it to the foreground
        int id = int.Parse(button.Current.AutomationId, System.Globalization.CultureInfo.InvariantCulture);
        PostMessage(new IntPtr(box.Current.NativeWindowHandle), WmCommand, id, button.Current.NativeWindowHandle);
        Wait.For(() => MessageBox() == null, TimeSpan.FromSeconds(5), () => "the message box did not close");
        return text;
    }

    // ------------------------------------------------------------------ status bar and streams

    // "n/n streams" in English ("n/1 stream" with one stream on screen), "n/n stream" in Italian (ItalianInterfaceTests)
    [GeneratedRegex(@"(\d+)/(\d+) streams?")]
    private static partial Regex StreamCounter();

    /// <summary>The stream counter in the status bar ("connected/on screen"), or null if it is not there.</summary>
    public (int Connected, int Shown)? StreamCount()
    {
        var m = StreamCounter().Match(Text("ConnectionInfo"));
        return m.Success ? (int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture),
                            int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)) : null;
    }

    /// <summary>Waits until the status bar says "n/n streams".</summary>
    public void WaitForStreams(int expected, TimeSpan? timeout = null)
    {
        Wait.For(() => StreamCount() is var (c, s) && c == expected && s == expected, timeout ?? TimeSpan.FromSeconds(20),
            () => $"the status bar says «{Text("ConnectionInfo")}», expected {expected}/{expected} streams");
        Note($"status bar: {Text("ConnectionInfo")}");
    }

    /// <summary>The camera names in the tiles on screen.</summary>
    public List<string> TileNames() =>
        FindAll("CameraNameText").Where(e => e.IsShown()).Select(e => e.Current.Name).Order(StringComparer.Ordinal).ToList();

    // ------------------------------------------------------------------ keys

    private const uint WmKeyDown = 0x0100;
    private const uint WmKeyUp = 0x0101;
    private const uint WmClose = 0x0010;
    private const uint WmCommand = 0x0111;

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// Sends a key to the main window as a Windows message, without bringing it to the
    /// foreground: it does not reach other programs even if the user is typing elsewhere.
    /// </summary>
    public void PressKey(int virtualKey)
    {
        var window = MainWindow ?? throw new InvalidOperationException("Main window missing");
        var hwnd = new IntPtr(window.Current.NativeWindowHandle);
        PostMessage(hwnd, WmKeyDown, virtualKey, 1);
        PostMessage(hwnd, WmKeyUp, virtualKey, unchecked((int)0xC0000001));
    }

    // ------------------------------------------------------------------ exit and verification

    /// <summary>
    /// Closes the program as the user does (closing the window) and checks that it left
    /// everything in order. <paramref name="tolerated"/>: error lines of the log expected by the test.
    /// </summary>
    public void CloseAndVerify(params Regex[] tolerated)
    {
        var problems = Close();
        problems.AddRange(Verify(tolerated));
        _verified = true;
        Report(problems);
    }

    /// <summary>
    /// The program exited by itself (for example the scheduled exit): waits for the exit and makes
    /// the same checks as <see cref="CloseAndVerify"/>.
    /// </summary>
    public void VerifyExitedByItself(TimeSpan timeout, params Regex[] tolerated)
    {
        var problems = new List<string>();
        if (!Process.WaitForExit(timeout))
            problems.Add($"the program did not exit by itself within {timeout.TotalSeconds:0} s");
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
            Note($"windows of the process at exit: {DescribeWindows()}");
            problems.AddRange(StrayVideoWindows().Select(w => $"LibVLC video window outside the tiles: {w}"));
            // Like the window's X: WM_CLOSE to the main window. Process.CloseMainWindow
            // picks the window by itself and can take another one of the process (a pop-up menu)
            var main = MainWindow;
            if (main != null) PostMessage(new IntPtr(main.Current.NativeWindowHandle), WmClose, 0, 0);
            else Process.CloseMainWindow();
            if (Process.WaitForExit(CloseTimeout))
            {
                Note($"program closed in {clock.Elapsed.TotalSeconds:F1} s (code {Process.ExitCode})");
            }
            else
            {
                problems.Add($"the program did not close within {CloseTimeout.TotalSeconds:0} s: killed");
                Process.Kill(entireProcessTree: true);
                Process.WaitForExit(5000);
            }
        }
        if (Process.HasExited && Process.ExitCode != 0)
            problems.Add($"exit code {Process.ExitCode}");

        if (Recorder != null && !Recorder.WaitForAllClosed(TimeSpan.FromSeconds(5)))
            problems.Add($"after the exit {Recorder.Rtsp.OpenConnections} RTSP connections and {Recorder.Rtsp.OpenSessions} sessions remain");
        return problems;
    }

    [GeneratedRegex(@"\[Binding\]")]
    private static partial Regex BindingLine();

    [GeneratedRegex(@"\] ERROR \[")]
    private static partial Regex ErrorLine();

    private List<string> Verify(Regex[] tolerated)
    {
        var problems = new List<string>();
        if (Recorder != null)
        {
            var rtsp = Recorder.Rtsp;
            if (rtsp.SessionsWithoutTeardown > 0)
                problems.Add($"{rtsp.SessionsWithoutTeardown} RTSP sessions closed without TEARDOWN");
            problems.AddRange(Recorder.Web.Violations.Select(v => $"web interface: {v}"));
            // Fast playback: after the TEARDOWN the client must read until the recorder
            // goes silent, then close. A RESET on the real one can make the TEARDOWN get lost
            problems.AddRange(rtsp.Playbacks.Where(p => p.End is FakePlaybackEnd.ResetAfterTeardown or FakePlaybackEnd.LeftOpenAfterTeardown)
                .Select(p => $"playback closed badly: {p}"));
            foreach (var playback in rtsp.Playbacks) Note($"playback: {playback}");
            Note($"fake recorder: {string.Join(", ", rtsp.Counts.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key}={k.Value}"))}; " +
                 $"web logins {Recorder.Web.Logins}");
        }

        var lines = Log.Lines();
        problems.AddRange(lines.Where(l => BindingLine().IsMatch(l)).Select(l => $"data binding: {l}"));
        problems.AddRange(lines.Where(l => ErrorLine().IsMatch(l) && !tolerated.Any(t => t.IsMatch(l))).Select(l => $"error in the log: {l}"));
        return problems;
    }

    private void Report(List<string> problems)
    {
        if (problems.Count == 0) return;
        var text = new StringBuilder("The program did not leave everything in order:").AppendLine();
        foreach (var p in problems) text.Append("  - ").AppendLine(p);
        Assert.Fail(text.Append(Diagnostics()).ToString());
    }

    /// <summary>Log of the program and of the fake recorder, to attach to a failed outcome.</summary>
    public string Diagnostics()
    {
        var text = new StringBuilder();
        text.AppendLine().AppendLine("--- program log (last lines)").AppendLine(Log?.Tail() ?? "");
        if (Recorder != null)
        {
            var fake = Recorder.Transcript().Split(Environment.NewLine);
            text.AppendLine("--- fake recorder (last lines)").AppendLine(string.Join(Environment.NewLine, fake.TakeLast(60)));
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
                // A test that failed halfway: it closes anyway, without adding further errors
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
