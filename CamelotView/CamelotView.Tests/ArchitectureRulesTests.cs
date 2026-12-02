using System.Text.RegularExpressions;

namespace CamelotView.Tests;

/// <summary>
/// Le regole di architettura scritte in CLAUDE.md, verificate sui sorgenti: chi le viola fa
/// fallire la compilazione dei test invece di scoprirlo da un guasto. Sono controlli sul testo
/// del codice (commenti esclusi), non sul suo significato: riconoscono le forme usate nel
/// progetto, non ogni modo possibile di aggirarle.
/// </summary>
public partial class ArchitectureRulesTests
{
    private const string VlcEngine = "Services/VlcEngine.cs";

    /// <summary>
    /// I file che parlano con l'interfaccia web del registratore: la sessione
    /// (<c>NvrApiService</c>), le letture della pagina Dispositivo, il rapporto di diagnostica e
    /// i tipi delle risposte.
    /// </summary>
    private static bool IsRecorderApiFile(SourceFile f) => f.Path.StartsWith("Services/Nvr", StringComparison.Ordinal);

    private static string Code(SourceFile f) => SourceTree.CodeOnly(f.Text, keepStrings: false);
    private static string CodeWithStrings(SourceFile f) => SourceTree.CodeOnly(f.Text, keepStrings: true);

    private static string Report(IEnumerable<string> places) => Environment.NewLine + string.Join(Environment.NewLine, places);

    // ------------------------------------------------------------------ LibVLC

    [GeneratedRegex(@"\bnew\s+([\w.]+\.)?(LibVLC|Media)\s*\(")]
    private static partial Regex NewLibVlcOrMedia();

    /// <summary>
    /// Istanze di LibVLC e media nascono solo in VlcEngine: è il punto dove stanno le opzioni e
    /// l'unico da riscrivere quando si passerà a LibVLC 4.
    /// </summary>
    [Fact]
    public void Solo_VlcEngine_crea_istanze_e_media_di_LibVLC()
    {
        var elsewhere = SourceTree.Occurrences(
            SourceTree.AppCode().Where(f => f.Path != VlcEngine), NewLibVlcOrMedia(), Code);

        Assert.True(elsewhere.Count == 0,
            "«new LibVLC(…)» e «new Media(…)» vanno solo in VlcEngine (metodi Create…):" + Report(elsewhere));
    }

    [GeneratedRegex(@"\b\w*[Pp]layer\w*\s*\??\s*\.\s*Stop\s*\(")]
    private static partial Regex PlayerStop();

    /// <summary>
    /// Lo Stop di un player sul thread dell'interfaccia blocca il programma per sempre se il
    /// flusso sta creando la sua uscita video: si ferma solo attraverso VlcEngine.StopAndWait,
    /// da codice in background. Riconosce le variabili il cui nome contiene «player».
    /// </summary>
    [Fact]
    public void I_player_si_fermano_solo_attraverso_VlcEngine()
    {
        var elsewhere = SourceTree.Occurrences(
            SourceTree.AppCode().Where(f => f.Path != VlcEngine), PlayerStop(), Code);

        Assert.True(elsewhere.Count == 0,
            "Stop() diretto su un player: usare VlcEngine.StopAndWait, mai dal thread dell'interfaccia:" + Report(elsewhere));
    }

    // ------------------------------------------------------------------ Registro

    [GeneratedRegex(@"\bConsole\s*\.\s*(Write|WriteLine|Error|Out)\b")]
    private static partial Regex ConsoleOutput();

    /// <summary>
    /// Tutto ciò che il programma annota passa da Log, che mette ora, livello e componente e toglie
    /// le credenziali dagli indirizzi. Una riga scritta direttamente sull'uscita del processo
    /// salterebbe quei controlli.
    /// </summary>
    [Fact]
    public void Il_registro_si_scrive_solo_attraverso_Log()
    {
        var elsewhere = SourceTree.Occurrences(
            SourceTree.AppCode().Where(f => f.Path != "Services/Log.cs"), ConsoleOutput(), Code);

        Assert.True(elsewhere.Count == 0, "Scritture dirette sull'uscita del processo: usare Log.Info/Warning/Error:" + Report(elsewhere));
    }

    // ------------------------------------------------------- Interfaccia web del registratore

    [GeneratedRegex(@"""[^""\n]*(/digest/|/goform/|\bfrm[A-Z]\w+)[^""\n]*""")]
    private static partial Regex WebInterfaceLiteral();

    /// <summary>
    /// Ogni accesso al registratore aggiunge una voce fra gli utenti collegati e non esiste un
    /// logout: tutte le chiamate passano dalla sessione di NvrApiService, che fa un solo accesso e
    /// lo riusa. Gli indirizzi dell'interfaccia compaiono solo nei file Services/Nvr*.cs.
    /// </summary>
    [Fact]
    public void L_interfaccia_web_del_registratore_si_usa_solo_dai_file_del_registratore()
    {
        var elsewhere = SourceTree.Occurrences(
            SourceTree.AppCode().Where(f => !IsRecorderApiFile(f)), WebInterfaceLiteral(), CodeWithStrings);

        Assert.True(elsewhere.Count == 0,
            "Indirizzi dell'interfaccia web («/digest/…», «frm…») fuori dai file Services/Nvr*.cs:" + Report(elsewhere));
    }

    [GeneratedRegex(@"\bnew\s+HttpClient\b|\bLoginAsync\s*\(")]
    private static partial Regex OwnSession();

    /// <summary>Una sola classe apre la sessione con il registratore: le altre gliela chiedono.</summary>
    [Fact]
    public void La_sessione_con_il_registratore_la_apre_solo_NvrApiService()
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

    /// <summary>Le chiamate fatte scrivendo l'indirizzo per intero: l'accesso e lo stato degli allarmi (lettura).</summary>
    private static readonly string[] DirectCalls = ["formGetAlarmInfo", "frmUserLogin"];

    /// <summary>
    /// Le chiamate all'interfaccia web che il programma fa, tutte in lettura (tipo 0; il tipo 2
    /// è il salvataggio). Aggiungerne una vuol dire aggiungerla qui: una scrittura sul
    /// dispositivo non entra per sbaglio, va decisa e documentata in PROTOCOLLO.md.
    /// </summary>
    private static readonly string[] ReadOnlyCalls =
    [
        "frmDDSTPara", "frmDevicePara", "frmDeviceTimeCtrl", "frmEmailSetting", "frmFlashVideoQuery",
        "frmGetHDInfo", "frmGetPreviewInfo", "frmGetTimeZoneCap", "frmMotionDetPara", "frmNetDDNSPara",
        "frmNetDevCFG", "frmNetNtpPara", "frmNetSetting_multi", "frmNetWorkCap", "frmUserManage",
        "frmUserOnline", "frmVideoPlanPara",
    ];

    [Fact]
    public void Dal_registratore_si_legge_soltanto()
    {
        var code = string.Join("\n", SourceTree.AppCode().Where(IsRecorderApiFile).OrderBy(f => f.Path, StringComparer.Ordinal).Select(CodeWithStrings));

        var calls = WebCall().Matches(code);
        var used = calls.Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.Equal(ReadOnlyCalls.Order(StringComparer.Ordinal), used);

        var writes = calls.Where(m => m.Groups[2].Success && m.Groups[2].Value != "0").Select(m => m.Value).ToList();
        Assert.True(writes.Count == 0, "Chiamate con un tipo diverso da 0 (lettura):" + Report(writes));

        Assert.Empty(NonZeroType().Matches(code).Select(m => m.Value));
        Assert.Empty(NonZeroTypeInJson().Matches(code).Select(m => m.Value));
        Assert.Equal(DirectCalls, DirectWebCall().Matches(code).Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal));
        Assert.Empty(SourceTree.Occurrences(SourceTree.AppCode(), WritingHttpMethod(), Code));
    }

    // ------------------------------------------------------------------ Modelli delle viste

    [GeneratedRegex(@"\bSystem\s*\.\s*Windows\s*\.\s*Controls\b|\bMessageBox\b|\bDispatcher\w*|\bFindResource\b|\b\w*Brush\w*\b")]
    private static partial Regex UserInterfaceType();

    /// <summary>
    /// I modelli delle viste (cartella ViewModels) tengono stato e comandi, non l'interfaccia: niente
    /// controlli, finestre di messaggio, dispatcher, risorse del tema o pennelli. Un colore è un dato
    /// (per esempio «errore») e lo traduce lo XAML con uno stile del tema. Così un modello si prova
    /// senza finestra. Nessun debito: la regola è nata con il primo modello.
    /// </summary>
    [Fact]
    public void I_modelli_delle_viste_non_nominano_tipi_dell_interfaccia()
    {
        var models = SourceTree.AppCode().Where(f => f.Path.StartsWith("ViewModels/", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(models);

        var found = SourceTree.Occurrences(models, UserInterfaceType(), Code);
        Assert.True(found.Count == 0,
            "Tipi dell'interfaccia in un modello di vista (controlli, MessageBox, Dispatcher, FindResource, pennelli):" + Report(found));
    }

    // ------------------------------------------------------------------ Colori dal tema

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
    /// Colori scritti a mano fuori dal tema. I due numeri possono solo
    /// scendere: chi ne toglie abbassa il numero, chi ne aggiunge fa fallire il test.
    /// </summary>
    private const int HandWrittenColorsInViews = 0;
    private const int HandWrittenColorsInCode = 0;

    /// <summary>Le viste prendono colori e stili da Themes/DarkTheme.xaml (risorse Brush.*).</summary>
    [Fact]
    public void I_colori_scritti_a_mano_nelle_viste_non_aumentano()
    {
        var perFile = SourceTree.AppXaml().Where(f => !f.Path.StartsWith("Themes/", StringComparison.Ordinal))
            .Select(f => (f.Path, Count: HandWrittenColors(f.Text))).Where(x => x.Count > 0).ToList();

        AssertDebt(HandWrittenColorsInViews, perFile, nameof(HandWrittenColorsInViews), "Colori scritti a mano nelle viste XAML");
    }

    [Fact]
    public void I_colori_scritti_a_mano_nel_codice_non_aumentano()
    {
        var perFile = SourceTree.AppCode()
            .Select(f => (f.Path, ColorInCode().Matches(CodeWithStrings(f)).Count)).Where(x => x.Count > 0).ToList();

        AssertDebt(HandWrittenColorsInCode, perFile, nameof(HandWrittenColorsInCode), "Colori scritti a mano nel codice");
    }

    // ------------------------------------------------------------------ Errori ingoiati

    [GeneratedRegex(@"\bcatch\s*(\(\s*(System\s*\.\s*)?Exception(\s+\w+)?\s*\))?\s*\{")]
    private static partial Regex CatchAll();

    /// <summary>Il blocco che comincia alla graffa in <paramref name="open"/>, graffe comprese.</summary>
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
    /// I «catch» che prendono qualunque errore, senza tipo o con «Exception» senza filtro «when».
    /// Sono ammessi solo ai confini: un gestore di evento dell'interfaccia, un ciclo che deve
    /// restare vivo, una chiamata che arriva da codice nativo. Altrove si cattura ciò che ci si
    /// aspetta (<c>ExpectedFailures</c>). Debito contato: può solo scendere.
    /// </summary>
    private const int CatchAllBlocks = 9;

    [Fact]
    public void I_catch_generici_non_aumentano()
    {
        var perFile = SourceTree.AppCode()
            .Select(f => (f.Path, CatchAll().Matches(Code(f)).Count)).Where(x => x.Count > 0).ToList();

        AssertDebt(CatchAllBlocks, perFile, nameof(CatchAllBlocks), "Blocchi catch generici");
    }

    /// <summary>
    /// Un errore preso da un «catch» generico non può sparire: il blocco lo scrive nel registro
    /// oppure lo rilancia.
    /// </summary>
    [Fact]
    public void Un_catch_generico_registra_l_errore_o_lo_rilancia()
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

        Assert.True(silent.Count == 0, "Catch generici che non registrano l'errore:" + Report(silent));
    }

    // ------------------------------------------------------------------ async void

    [GeneratedRegex(@"\basync\s+void\s+(\w+)\s*\(([^)]*)\)")]
    private static partial Regex AsyncVoidMethod();

    [GeneratedRegex(@"^\s*object\s*\??\s+\w+\s*,\s*[\w.]*EventArgs\s+\w+\s*$")]
    private static partial Regex EventHandlerParameters();

    /// <summary>
    /// Metodi <c>async void</c> che non sono gestori di evento. Un'eccezione di un <c>async void</c>
    /// non torna a chi chiama: sul thread dell'interfaccia arriva al gestore generale, che chiude il
    /// programma, su un thread del pool chiude il processo. E chi chiama non può aspettarne la fine.
    /// Si usa solo dove la firma è imposta da un evento, <c>(object sender, …EventArgs e)</c>; altrove
    /// <c>async Task</c>. Debito contato (<c>MainWindow.ShowView</c>): può solo scendere.
    /// </summary>
    private const int AsyncVoidOutsideEventHandlers = 1;

    [Fact]
    public void Async_void_solo_nei_gestori_di_evento()
    {
        var perFile = SourceTree.AppCode()
            .Select(f => (f.Path, Count: AsyncVoidMethod().Matches(Code(f)).Count(m => !EventHandlerParameters().IsMatch(m.Groups[2].Value))))
            .Where(x => x.Count > 0).ToList();

        AssertDebt(AsyncVoidOutsideEventHandlers, perFile, nameof(AsyncVoidOutsideEventHandlers), "Metodi async void che non sono gestori di evento");
    }

    // ------------------------------------------------------------------ Attese bloccanti

    [GeneratedRegex(@"(?<!Monitor)\.Wait\(|\bTask\s*\.\s*Wait(All|Any)\(|GetAwaiter\(\)\s*\.\s*GetResult\(\)")]
    private static partial Regex BlockingWait();

    /// <summary>
    /// Attese bloccanti su un compito asincrono (<c>.Wait()</c>, <c>Task.WaitAll</c>,
    /// <c>GetAwaiter().GetResult()</c>): sul thread dell'interfaccia bloccano la finestra, altrove
    /// tengono fermo un thread. Quelle rimaste sono volute e spiegate dove stanno: l'apertura del
    /// collegamento nelle sessioni sincrone (<c>TcpConnect</c>), l'arresto di un player eseguito
    /// altrove mentre chi chiama aspetta (<c>VlcEngine.StopAndWait</c>), e due attese con un tempo
    /// massimo alla chiusura. Non devono aumentare.
    /// </summary>
    private const int BlockingWaits = 4;

    [Fact]
    public void Le_attese_bloccanti_su_compiti_asincroni_non_aumentano()
    {
        var perFile = SourceTree.AppCode()
            .Select(f => (f.Path, BlockingWait().Matches(Code(f)).Count)).Where(x => x.Count > 0).ToList();

        AssertDebt(BlockingWaits, perFile, nameof(BlockingWaits), "Attese bloccanti su compiti asincroni");
    }

    // ------------------------------------------------------------------ File troppo grandi

    /// <summary>Oltre queste righe un file fa troppe cose: va diviso prima di crescere ancora.</summary>
    private const int MaxLinesPerFile = 600;

    /// <summary>
    /// Debito contato: i file oltre il limite, ognuno con il suo tetto di righe. Possono
    /// solo ridursi: per aggiungere codice a uno di questi bisogna prima portarne fuori dell'altro
    /// (di solito logica che sta in una vista e dovrebbe stare in un servizio, dove si può provare).
    /// </summary>
    private static readonly Dictionary<string, int> LargeFiles = new()
    {
        ["MainWindow.xaml.cs"] = 1252,
        ["Services/NvrApiService.cs"] = 695,
        ["Services/CameraService.cs"] = 693,
    };

    [Fact]
    public void I_file_grandi_non_crescono_e_non_ne_nascono_di_nuovi()
    {
        var problems = new List<string>();
        var sizes = SourceTree.AppCode().ToDictionary(f => f.Path, f => f.Text.Count(c => c == '\n'));

        foreach (var (path, lines) in sizes)
        {
            if (LargeFiles.TryGetValue(path, out var ceiling))
            {
                if (lines > ceiling)
                    problems.Add($"{path}: {lines} righe, il tetto è {ceiling}. Porta fuori del codice prima di aggiungerne.");
                else if (lines <= MaxLinesPerFile)
                    problems.Add($"{path}: sceso a {lines} righe, sotto il limite. Toglilo da {nameof(LargeFiles)}.");
                else if (ceiling - lines >= 50)
                    problems.Add($"{path}: sceso a {lines} righe. Abbassa il suo tetto in {nameof(LargeFiles)}.");
            }
            else if (lines > MaxLinesPerFile)
            {
                problems.Add($"{path}: {lines} righe, il limite per un file è {MaxLinesPerFile}. Va diviso.");
            }
        }
        problems.AddRange(LargeFiles.Keys.Where(p => !sizes.ContainsKey(p)).Select(p => $"{p}: non esiste più. Toglilo da {nameof(LargeFiles)}."));

        Assert.True(problems.Count == 0, Report(problems));
    }

    // ------------------------------------------------------------------ Metodi troppo complessi

    [GeneratedRegex(@"SuppressMessage\(\s*""Maintainability""\s*,\s*""CA150\d")]
    private static partial Regex ComplexitySuppression();

    /// <summary>
    /// Debito contato. Il compilatore blocca i metodi con complessità ciclomatica oltre
    /// 15 e le classi che dipendono da troppi tipi (regole CA1502 e CA1506, soglie in
    /// CodeMetricsConfig.txt); quelli che c'erano già sono marcati uno per uno con un
    /// SuppressMessage e contati qui. Il numero può solo scendere: un metodo nuovo troppo
    /// complesso va spezzato, non marcato.
    /// </summary>
    private const int ComplexityDebts = 5;

    [Fact]
    public void I_metodi_troppo_complessi_non_aumentano()
    {
        var perFile = SourceTree.AppCode()
            .Select(f => (f.Path, ComplexitySuppression().Matches(CodeWithStrings(f)).Count)).Where(x => x.Count > 0).ToList();

        AssertDebt(ComplexityDebts, perFile, nameof(ComplexityDebts), "Metodi e classi marcati come troppo complessi");
    }

    /// <summary>Un debito può solo scendere: più del previsto è un errore, meno obbliga ad abbassare il numero.</summary>
    private static void AssertDebt(int expected, List<(string Path, int Count)> perFile, string constant, string what)
    {
        int actual = perFile.Sum(x => x.Count);
        var detail = Report(perFile.OrderByDescending(x => x.Count).Select(x => $"{x.Count,4}  {x.Path}"));

        Assert.True(actual <= expected, $"{what}: {actual}, erano {expected}. Quelli nuovi vanno tolti.{detail}");
        Assert.True(actual >= expected, $"{what}: scesi a {actual}. Abbassa {constant} a {actual} in questo file.{detail}");
    }
}
