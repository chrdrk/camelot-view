using System.Text.RegularExpressions;

namespace CamelotView.Tests;

/// <summary>
/// The architecture rules written in CLAUDE.md, checked on the sources: whoever breaks one
/// makes the test run fail instead of finding out from a fault. They are checks on the text
/// of the code (comments excluded), not on its meaning: they recognize the forms used in the
/// project, not every possible way of getting around them.
/// </summary>
public partial class ArchitectureRulesTests
{
    private const string VlcEngine = "Services/VlcEngine.cs";

    /// <summary>
    /// The files that talk to the recorder's web interface: the session
    /// (<c>NvrApiService</c>), the reads of the Device page, the diagnostics report and
    /// the response types.
    /// </summary>
    private static bool IsRecorderApiFile(SourceFile f) => f.Path.StartsWith("Services/Nvr", StringComparison.Ordinal);

    private static string Code(SourceFile f) => SourceTree.CodeOnly(f.Text, keepStrings: false);
    private static string CodeWithStrings(SourceFile f) => SourceTree.CodeOnly(f.Text, keepStrings: true);

    private static string Report(IEnumerable<string> places) => Environment.NewLine + string.Join(Environment.NewLine, places);

    // ------------------------------------------------------------------ LibVLC

    [GeneratedRegex(@"\bnew\s+([\w.]+\.)?(LibVLC|Media)\s*\(")]
    private static partial Regex NewLibVlcOrMedia();

    /// <summary>
    /// LibVLC instances and media are created only in VlcEngine: it is where the options live and
    /// the only place to rewrite when moving to LibVLC 4.
    /// </summary>
    [Fact]
    public void Only_VlcEngine_creates_LibVLC_instances_and_media()
    {
        var elsewhere = SourceTree.Occurrences(
            SourceTree.AppCode().Where(f => f.Path != VlcEngine), NewLibVlcOrMedia(), Code);

        Assert.True(elsewhere.Count == 0,
            "\"new LibVLC(…)\" and \"new Media(…)\" belong only in VlcEngine (Create… methods):" + Report(elsewhere));
    }

    [GeneratedRegex(@"\b\w*[Pp]layer\w*\s*\??\s*\.\s*Stop\s*\(")]
    private static partial Regex PlayerStop();

    /// <summary>
    /// Stopping a player on the UI thread freezes the program forever if the stream is creating
    /// its video output: a player is stopped only through VlcEngine.StopAndWait, from background
    /// code. It recognizes the variables whose name contains "player".
    /// </summary>
    [Fact]
    public void Players_are_stopped_only_through_VlcEngine()
    {
        var elsewhere = SourceTree.Occurrences(
            SourceTree.AppCode().Where(f => f.Path != VlcEngine), PlayerStop(), Code);

        Assert.True(elsewhere.Count == 0,
            "Direct Stop() on a player: use VlcEngine.StopAndWait, never from the UI thread:" + Report(elsewhere));
    }

    // ------------------------------------------------------------------ Log

    [GeneratedRegex(@"\bConsole\s*\.\s*(Write|WriteLine|Error|Out)\b")]
    private static partial Regex ConsoleOutput();

    /// <summary>
    /// Everything the program records goes through Log, which adds time, level and component and
    /// strips the credentials from the addresses. A line written directly to the process output
    /// would skip those checks.
    /// </summary>
    [Fact]
    public void The_log_is_written_only_through_Log()
    {
        var elsewhere = SourceTree.Occurrences(
            SourceTree.AppCode().Where(f => f.Path != "Services/Log.cs"), ConsoleOutput(), Code);

        Assert.True(elsewhere.Count == 0, "Direct writes to the process output: use Log.Info/Warning/Error:" + Report(elsewhere));
    }

    // ------------------------------------------------------------ Menus and pop-ups

    [GeneratedRegex(@"\bnew\s+([\w.]+\.)?(ContextMenu|Popup|ToolTip)\b")]
    private static partial Regex NewMenuOrPopUp();

    /// <summary>
    /// A menu, a pop-up or a tooltip created in code has a target: without one WPF draws it at
    /// the scale of the main monitor, whatever the monitor it opens on (one and a half times too
    /// large on a monitor at 100% next to one at 150%).
    /// </summary>
    [Fact]
    public void Menus_and_pop_ups_created_in_code_have_a_target()
    {
        var without = SourceTree.AppCode()
            .Where(f => NewMenuOrPopUp().IsMatch(Code(f)) && !Code(f).Contains("PlacementTarget", StringComparison.Ordinal))
            .Select(f => f.Path).ToList();

        Assert.True(without.Count == 0,
            "A menu or pop-up is created without PlacementTarget (it would take the scale of the main monitor):" + Report(without));
    }

    // ------------------------------------------------------- Recorder web interface

    [GeneratedRegex(@"""[^""\n]*(/digest/|/goform/|\bfrm[A-Z]\w+)[^""\n]*""")]
    private static partial Regex WebInterfaceLiteral();

    /// <summary>
    /// Every login to the recorder adds an entry to the online users and there is no working
    /// logout: all calls go through the NvrApiService session, which logs in once and reuses
    /// it. The interface addresses appear only in the Services/Nvr*.cs files.
    /// </summary>
    [Fact]
    public void The_recorder_web_interface_is_used_only_from_the_recorder_files()
    {
        var elsewhere = SourceTree.Occurrences(
            SourceTree.AppCode().Where(f => !IsRecorderApiFile(f)), WebInterfaceLiteral(), CodeWithStrings);

        Assert.True(elsewhere.Count == 0,
            "Web interface addresses (\"/digest/…\", \"frm…\") outside the Services/Nvr*.cs files:" + Report(elsewhere));
    }

    [GeneratedRegex(@"\bnew\s+HttpClient\b|\bLoginAsync\s*\(")]
    private static partial Regex OwnSession();

    /// <summary>A single class opens the session with the recorder: the others ask it for one.</summary>
    [Fact]
    public void Only_NvrApiService_opens_the_session_with_the_recorder()
    {
        var files = SourceTree.AppCode().Where(f => IsRecorderApiFile(f) && f.Path != "Services/NvrApiService.cs" && f.Path != "Services/NvrDiagnostics.cs");

        Assert.Empty(SourceTree.Occurrences(files, OwnSession(), Code));
    }

    [GeneratedRegex(@"PostJsonAsync\(\s*""(frm\w+)""\s*(?:,\s*(\d+))?")]
    private static partial Regex WebCall();

    [GeneratedRegex(@"\bType\s*=\s*([1-9]\d*)\b")]
    private static partial Regex NonZeroType();

    [GeneratedRegex(@"HttpMethod\.(Put|Delete|Patch)\b")]
    private static partial Regex WritingHttpMethod();

    [GeneratedRegex(@"""/digest/(\w+)""")]
    private static partial Regex DirectWebCall();

    [GeneratedRegex(@"\\""Type\\""\s*:\s*([1-9])")]
    private static partial Regex NonZeroTypeInJson();

    /// <summary>The calls made by writing the full address: the login and the alarm state (read).</summary>
    private static readonly string[] DirectCalls = ["formGetAlarmInfo", "frmUserLogin"];

    /// <summary>
    /// The web interface calls the program makes, all of them reads (type 0; type 2 is the
    /// save). Adding one means adding it here: a write to the device does not slip in by
    /// mistake, it has to be decided and documented in PROTOCOL.md.
    /// </summary>
    private static readonly string[] ReadOnlyCalls =
    [
        "frmDDSTPara", "frmDevicePara", "frmDeviceTimeCtrl", "frmEmailSetting", "frmFlashVideoQuery",
        "frmGetHDInfo", "frmGetPreviewInfo", "frmGetTimeZoneCap", "frmMotionDetPara", "frmNetDDNSPara",
        "frmNetDevCFG", "frmNetNtpPara", "frmNetSetting_multi", "frmNetWorkCap", "frmUserManage",
        "frmUserOnline", "frmVideoPlanPara",
    ];

    [Fact]
    public void The_recorder_is_only_read_from()
    {
        var code = string.Join("\n", SourceTree.AppCode().Where(IsRecorderApiFile).OrderBy(f => f.Path, StringComparer.Ordinal).Select(CodeWithStrings));

        var calls = WebCall().Matches(code);
        var used = calls.Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.Equal(ReadOnlyCalls.Order(StringComparer.Ordinal), used);

        var writes = calls.Where(m => m.Groups[2].Success && m.Groups[2].Value != "0").Select(m => m.Value).ToList();
        Assert.True(writes.Count == 0, "Calls with a type other than 0 (read):" + Report(writes));

        Assert.Empty(NonZeroType().Matches(code).Select(m => m.Value));
        Assert.Empty(NonZeroTypeInJson().Matches(code).Select(m => m.Value));
        Assert.Equal(DirectCalls, DirectWebCall().Matches(code).Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal));
        Assert.Empty(SourceTree.Occurrences(SourceTree.AppCode(), WritingHttpMethod(), Code));
    }

    // ------------------------------------------------------------------ View models

    [GeneratedRegex(@"\bSystem\s*\.\s*Windows\s*\.\s*Controls\b|\bMessageBox\b|\bDispatcher\w*|\bFindResource\b|\b\w*Brush\w*\b")]
    private static partial Regex UserInterfaceType();

    /// <summary>
    /// The view models (ViewModels folder) hold state and commands, not the interface: no
    /// controls, message boxes, dispatcher, theme resources or brushes. A color is a piece of data
    /// (for example "error") and the XAML turns it into a theme style. This way a model is tested
    /// without a window. No debt: the rule was born with the first model.
    /// </summary>
    [Fact]
    public void View_models_do_not_name_interface_types()
    {
        var models = SourceTree.AppCode().Where(f => f.Path.StartsWith("ViewModels/", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(models);

        var found = SourceTree.Occurrences(models, UserInterfaceType(), Code);
        Assert.True(found.Count == 0,
            "Interface types in a view model (controls, MessageBox, Dispatcher, FindResource, brushes):" + Report(found));
    }

    // ------------------------------------------------------------------ Colors from the theme

    [GeneratedRegex(@"\b([\w.:]+)=""([^""]*)""")]
    private static partial Regex XamlAttribute();

    [GeneratedRegex(@"^#[0-9A-Fa-f]{3,8}$")]
    private static partial Regex HexColor();

    private static readonly string[] ColorAttributes =
        ["Foreground", "Background", "BorderBrush", "Fill", "Stroke", "Color", "CaretBrush", "SelectionBrush"];

    private static int HandWrittenColors(string xaml) =>
        XamlAttribute().Matches(SourceTree.XamlWithoutComments(xaml)).Count(m =>
        {
            var value = m.Groups[2].Value;
            if (HexColor().IsMatch(value)) return true;
            var name = m.Groups[1].Value.Split('.')[^1];
            return ColorAttributes.Contains(name) && value.Length > 0 && !value.StartsWith('{') && value != "Transparent";
        });

    [GeneratedRegex(@"\bColor\s*\.\s*From(Rgb|Argb)\s*\(|\b(Brushes|Colors)\s*\.\s*(?!Transparent\b)\w+|\bColorConverter\b|""#[0-9A-Fa-f]{6,8}""")]
    private static partial Regex ColorInCode();

    /// <summary>
    /// Hand-written colors outside the theme. The two numbers can only
    /// go down: whoever removes some lowers the number, whoever adds some makes the test fail.
    /// </summary>
    private const int HandWrittenColorsInViews = 0;
    private const int HandWrittenColorsInCode = 0;

    /// <summary>The views take colors and styles from Themes/DarkTheme.xaml (Brush.* resources).</summary>
    [Fact]
    public void Hand_written_colors_in_the_views_do_not_increase()
    {
        var perFile = SourceTree.AppXaml().Where(f => !f.Path.StartsWith("Themes/", StringComparison.Ordinal))
            .Select(f => (f.Path, Count: HandWrittenColors(f.Text))).Where(x => x.Count > 0).ToList();

        AssertDebt(HandWrittenColorsInViews, perFile, nameof(HandWrittenColorsInViews), "Hand-written colors in the XAML views");
    }

    [Fact]
    public void Hand_written_colors_in_the_code_do_not_increase()
    {
        var perFile = SourceTree.AppCode()
            .Select(f => (f.Path, ColorInCode().Matches(CodeWithStrings(f)).Count)).Where(x => x.Count > 0).ToList();

        AssertDebt(HandWrittenColorsInCode, perFile, nameof(HandWrittenColorsInCode), "Hand-written colors in the code");
    }

    // ------------------------------------------------------------------ Swallowed errors

    [GeneratedRegex(@"\bcatch\s*(\(\s*(System\s*\.\s*)?Exception(\s+\w+)?\s*\))?\s*\{")]
    private static partial Regex CatchAll();

    /// <summary>The block that starts at the brace at <paramref name="open"/>, braces included.</summary>
    private static string Block(string code, int open)
    {
        int depth = 0;
        for (int i = open; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}' && --depth == 0) return code[open..(i + 1)];
        }
        return code[open..];
    }

    /// <summary>
    /// The "catch" blocks that take any error, without a type or with "Exception" and no "when"
    /// filter. They are allowed only at the boundaries: a UI event handler, a loop that must stay
    /// alive, a call that comes from native code. Elsewhere one catches what one expects
    /// (<c>ExpectedFailures</c>). Counted debt: it can only go down.
    /// </summary>
    private const int CatchAllBlocks = 9;

    [Fact]
    public void Generic_catch_blocks_do_not_increase()
    {
        var perFile = SourceTree.AppCode()
            .Select(f => (f.Path, CatchAll().Matches(Code(f)).Count)).Where(x => x.Count > 0).ToList();

        AssertDebt(CatchAllBlocks, perFile, nameof(CatchAllBlocks), "Generic catch blocks");
    }

    /// <summary>
    /// An error taken by a generic "catch" cannot vanish: the block writes it to the log
    /// or rethrows it.
    /// </summary>
    [Fact]
    public void A_generic_catch_logs_the_error_or_rethrows_it()
    {
        var silent = new List<string>();
        foreach (var file in SourceTree.AppCode())
        {
            var code = Code(file);
            foreach (Match m in CatchAll().Matches(code))
            {
                var body = Block(code, m.Index + m.Length - 1);
                if (!body.Contains("Log.", StringComparison.Ordinal) && !body.Contains("throw", StringComparison.Ordinal))
                    silent.Add($"{file.Path}:{code.AsSpan(0, m.Index).Count('\n') + 1}");
            }
        }

        Assert.True(silent.Count == 0, "Generic catch blocks that do not log the error:" + Report(silent));
    }

    // ------------------------------------------------------------------ async void

    [GeneratedRegex(@"\basync\s+void\s+(\w+)\s*\(([^)]*)\)")]
    private static partial Regex AsyncVoidMethod();

    [GeneratedRegex(@"^\s*object\s*\??\s+\w+\s*,\s*[\w.]*EventArgs\s+\w+\s*$")]
    private static partial Regex EventHandlerParameters();

    /// <summary>
    /// <c>async void</c> methods that are not event handlers. An exception from an <c>async void</c>
    /// does not return to the caller: on the UI thread it reaches the general handler, which closes
    /// the program; on a pool thread it kills the process. And the caller cannot wait for it to end.
    /// It is used only where the signature is imposed by an event, <c>(object sender, …EventArgs e)</c>;
    /// elsewhere <c>async Task</c>. Counted debt (<c>MainWindow.ShowView</c>): it can only go down.
    /// </summary>
    private const int AsyncVoidOutsideEventHandlers = 1;

    [Fact]
    public void Async_void_only_in_event_handlers()
    {
        var perFile = SourceTree.AppCode()
            .Select(f => (f.Path, Count: AsyncVoidMethod().Matches(Code(f)).Count(m => !EventHandlerParameters().IsMatch(m.Groups[2].Value))))
            .Where(x => x.Count > 0).ToList();

        AssertDebt(AsyncVoidOutsideEventHandlers, perFile, nameof(AsyncVoidOutsideEventHandlers), "async void methods that are not event handlers");
    }

    // ------------------------------------------------------------------ Blocking waits

    [GeneratedRegex(@"(?<!Monitor)\.Wait\(|\bTask\s*\.\s*Wait(All|Any)\(|GetAwaiter\(\)\s*\.\s*GetResult\(\)")]
    private static partial Regex BlockingWait();

    /// <summary>
    /// Blocking waits on an asynchronous task (<c>.Wait()</c>, <c>Task.WaitAll</c>,
    /// <c>GetAwaiter().GetResult()</c>): on the UI thread they freeze the window, elsewhere
    /// they hold a thread still. The remaining ones are intended and explained where they are: opening
    /// the connection in the synchronous sessions (<c>TcpConnect</c>), stopping a player run
    /// elsewhere while the caller waits (<c>VlcEngine.StopAndWait</c>), and two waits with a time
    /// limit at shutdown. They must not increase.
    /// </summary>
    private const int BlockingWaits = 4;

    [Fact]
    public void Blocking_waits_on_asynchronous_tasks_do_not_increase()
    {
        var perFile = SourceTree.AppCode()
            .Select(f => (f.Path, BlockingWait().Matches(Code(f)).Count)).Where(x => x.Count > 0).ToList();

        AssertDebt(BlockingWaits, perFile, nameof(BlockingWaits), "Blocking waits on asynchronous tasks");
    }

    // ------------------------------------------------------------------ Files too large

    /// <summary>Beyond this many lines a file does too many things: it must be split before it grows further.</summary>
    private const int MaxLinesPerFile = 600;

    /// <summary>
    /// Counted debt: the files over the limit, each with its own line ceiling. They can
    /// only shrink: to add code to one of these, some other code has to be moved out of it first
    /// (usually logic that sits in a view and should sit in a service, where it can be tested).
    /// </summary>
    private static readonly Dictionary<string, int> LargeFiles = new()
    {
        ["MainWindow.xaml.cs"] = 1252,
        ["Services/NvrApiService.cs"] = 692,
        ["Services/CameraService.cs"] = 693,
    };

    [Fact]
    public void Large_files_do_not_grow_and_no_new_ones_appear()
    {
        var problems = new List<string>();
        var sizes = SourceTree.AppCode().ToDictionary(f => f.Path, f => f.Text.Count(c => c == '\n'));

        foreach (var (path, lines) in sizes)
        {
            if (LargeFiles.TryGetValue(path, out var ceiling))
            {
                if (lines > ceiling)
                    problems.Add($"{path}: {lines} lines, the ceiling is {ceiling}. Move some code out before adding more.");
                else if (lines <= MaxLinesPerFile)
                    problems.Add($"{path}: down to {lines} lines, under the limit. Remove it from {nameof(LargeFiles)}.");
                else if (ceiling - lines >= 50)
                    problems.Add($"{path}: down to {lines} lines. Lower its ceiling in {nameof(LargeFiles)}.");
            }
            else if (lines > MaxLinesPerFile)
            {
                problems.Add($"{path}: {lines} lines, the limit for a file is {MaxLinesPerFile}. It must be split.");
            }
        }
        problems.AddRange(LargeFiles.Keys.Where(p => !sizes.ContainsKey(p)).Select(p => $"{p}: no longer exists. Remove it from {nameof(LargeFiles)}."));

        Assert.True(problems.Count == 0, Report(problems));
    }

    // ------------------------------------------------------------------ Methods too complex

    [GeneratedRegex(@"SuppressMessage\(\s*""Maintainability""\s*,\s*""CA150\d")]
    private static partial Regex ComplexitySuppression();

    /// <summary>
    /// Counted debt. The compiler blocks methods with a cyclomatic complexity over
    /// 15 and classes that depend on too many types (rules CA1502 and CA1506, thresholds in
    /// CodeMetricsConfig.txt); the ones that already existed are marked one by one with a
    /// SuppressMessage and counted here. The number can only go down: a new method that is too
    /// complex gets split, not marked.
    /// </summary>
    private const int ComplexityDebts = 5;

    [Fact]
    public void Methods_that_are_too_complex_do_not_increase()
    {
        var perFile = SourceTree.AppCode()
            .Select(f => (f.Path, ComplexitySuppression().Matches(CodeWithStrings(f)).Count)).Where(x => x.Count > 0).ToList();

        AssertDebt(ComplexityDebts, perFile, nameof(ComplexityDebts), "Methods and classes marked as too complex");
    }

    /// <summary>A debt can only go down: more than expected is an error, fewer requires lowering the number.</summary>
    private static void AssertDebt(int expected, List<(string Path, int Count)> perFile, string constant, string what)
    {
        int actual = perFile.Sum(x => x.Count);
        var detail = Report(perFile.OrderByDescending(x => x.Count).Select(x => $"{x.Count,4}  {x.Path}"));

        Assert.True(actual <= expected, $"{what}: {actual}, there were {expected}. The new ones must be removed.{detail}");
        Assert.True(actual >= expected, $"{what}: down to {actual}. Lower {constant} to {actual} in this file.{detail}");
    }
}
