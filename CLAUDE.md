# Camelot View 101 — note per chi lavora sul codice

Regole e struttura per chi mette mano al progetto, persone o assistenti. A cosa serve il
programma e con quali dispositivi funziona sta nel `README.md`; come comunicano i dispositivi
sta in `CamelotView/docs/PROTOCOLLO.md`.

## Cos'è

Visualizzatore per Windows per registratori e telecamere IP della serie 100 Comelit (hardware
antsvision), rimasti senza un client che funzioni sui sistemi attuali. Applicazione desktop
**WPF .NET 10** (`net10.0-windows`), video con **LibVLCSharp** (LibVLC 3), eventi di movimento
presi dalla traccia metadata ONVIF dei dispositivi. Obiettivo: Windows 11.

Il programma parla con dispositivi che hanno poche risorse e nessuna documentazione: molte delle
regole qui sotto vengono da guasti osservati davvero, non da prudenza generica.

## Struttura del codice

- `CamelotView/CamelotView.sln` — soluzione: l'applicazione (`CamelotView/`), i test
  (`CamelotView.Tests/`, xUnit) e le prove dell'interfaccia (`CamelotView.UiTests/`, xUnit:
  il programma vero guidato con UI Automation contro un finto registratore che gira nel
  processo delle prove, solo su 127.0.0.1: `Fakes/` ha l'RTSP con video H.264 sintetico
  generato dal codice e l'interfaccia web con accesso Digest, `Driver/` il pilota del programma)
- `Services/`
  - video dal vivo: `CameraService`; unico punto che crea istanze e media di LibVLC: `VlcEngine`
  - movimento, dietro `IMotionSource`: `MetadataMotionSource` (eventi dei dispositivi, di serie;
    la sessione di rete) con `MotionMetadataParser` (la lettura dei byte, senza rete),
    `MotionDetectionService` + `FrameCaptureService` (confronto dei fotogrammi, ripiego; i
    fotogrammi arrivano da `IFrameSource`, così si prova senza LibVLC);
    `MotionSoundService` (avviso sonoro)
  - registratore, interfaccia HTTP/JSON in sola lettura (file `Nvr*.cs`): `NvrApiService` (la
    sessione: accesso, richieste, letture di base), `HttpDigest` (autenticazione), `NvrJson` con
    `NvrChannels` e `NvrRecordings` (traduzione delle risposte, senza rete), `NvrDeviceReader`
    (letture della pagina Dispositivo), `NvrDiagnostics` (rapporto), `NvrModels` (i tipi)
  - attorno al registratore: `FirmwareCompatibility`, `CameraListSync` (riallineamento
    dell'elenco delle telecamere), `VideoConnectionCheck`, `DeviceDiscoveryService`
  - registrazioni: `PlaybackService`, `MultiPlaybackService`, `FastPlaybackSession` +
    `AntsCombDemuxer` + `H264TsMuxer` (riproduzione veloce), `ClipExportService`, `SnapshotStore`,
    `OutputFolder` (la cartella fissa di `--output-dir` per esportazioni e istantanee)
  - sessioni RTSP aperte a mano: `RtspInterleavedReader` (risposte e pacchetti mescolati sullo
    stesso collegamento), `RtspText` e `TcpConnect`, usati da riproduzione veloce, controllo dei
    flussi e movimento
  - diagnostica: `PerformanceTest`, `StreamContinuity`, `SystemLoad`, `GpuInfo`
  - contorno: `ConfigService`, `AutostartService`, `WindowPlacement`, `RecordingsCsv`
  - logica delle viste tenuta fuori dalle viste, per poterla provare: `CameraArrangement`
    (scambio di due riquadri), `TileGeometry` (larghezza del video in un riquadro, per la
    qualità «Auto»), `ScheduledExitClock` (quando scatta la chiusura programmata),
    `LayoutPresets` (disposizioni con nome), `LayoutCatalog` (tutte le disposizioni sotto una
    chiave e quali stanno nella barra del dal vivo), `CameraListEditor` (salvataggio dell'elenco delle
    telecamere dalle Impostazioni), `DeviceSummary` (le righe della pagina Dispositivo),
    `StreamEnumeration` (rilevazione delle risoluzioni dei flussi), `SettingsInput` (lettura
    tollerante dei campi delle Impostazioni)
  - trasversali: `Log` (il registro: livelli, componente, credenziali tolte dagli indirizzi) ed
    `ExpectedFailures` (gli errori attesi per tipo di operazione, per i filtri dei `catch`),
    `BindingErrorListener` (gli errori dei collegamenti ai dati dello XAML finiscono nel
    registro come avvisi `[Binding]`)
- `ViewModels/` — i modelli delle viste (MVVM con CommunityToolkit.Mvvm), senza tipi
  dell'interfaccia: `DeviceViewModel` (pagina Dispositivo) con `DeviceRows` (le righe delle
  schede); `SettingsViewModel` (Impostazioni) con `CameraListViewModel` (elenco delle
  telecamere, IP diretti, riallineamento), `RecorderCommandsViewModel` (prova, diagnostica,
  aggiorna dal registratore: uno alla volta, un accesso ciascuno), `CameraSettingsViewModel`
  (una riga dell'elenco) e `SettingsEffects` (le dipendenze con effetti fuori dal programma,
  passate dalla vista); `FirstRunViewModel` (configurazione iniziale: quali telecamere si
  salvano, prova con un accesso, ricerca in rete) con `FirstRunEffects`;
  `PerformanceTestViewModel` (prova prestazioni: fasi, controllo dei flussi, esito) con
  `PerformanceTestEffects`; `LayoutsViewModel` (pagina Disposizioni: elenco, barra del dal vivo
  e suo ordine) con `LayoutEntryViewModel` (una riga), `CustomLayoutEditorViewModel` (forma e
  telecamera di ogni posto, su una copia che vale da «Salva») e `LayoutsEffects`; per le
  Registrazioni `RecordingSearchViewModel` (ricerca, righe della giornata, spunte per
  riprodurre insieme), `RecordingPlaybackViewModel` (stato della riproduzione; i comandi
  lunghi uno alla volta, con esito, in `RunCommandAsync`), `RecordingRanges` (gli intervalli
  da chiedere) e `RecordingExportText` (nomi e testi delle esportazioni); per la finestra
  principale `LiveLayoutViewModel` (disposizione,
  telecamera principale, vista singola e ritorno, blocco, disposizioni con nome: un metodo per
  chi chiede, esito in `LayoutOutcome`), `NavigationViewModel` (vista attiva e sue regole) e
  `StatusBarViewModel` (barra di stato); `StatusLine`, `OutcomeLine` e `TonedText` (stati a
  video: il colore lo mettono gli stili `Text.Status`, `Text.Outcome`, `Text.Error`,
  `Text.Tone` del tema)
- `Controls/` — `CameraPanel` (riquadro video), `SettingsPanel`, `RecordingsView` (le
  esportazioni in `RecordingsView.Export.cs`) con `DayTimelineBar` e `PlaybackBar`, che
  UI Automation vede come cursori (`TimeBarAutomationPeers`), `DeviceView`, `LayoutsView`
  (pagina Disposizioni) con `LayoutThumbnail` (miniatura di una disposizione) e `SlotPanel`
  (lo schema dei posti dell'editor); `LayoutBar` (i pulsanti delle disposizioni nel dal vivo
  e «Altre ▾»); `TileGrid` (posto dei riquadri nella griglia)
  e `TileLifetime` (cosa succede a un riquadro che esce dalla disposizione); convertitori per
  lo XAML (`StarLengthConverter`)
- `Windows/` — `FirstRunDialog` (configurazione iniziale), `PerformanceTestWindow`, `PromptDialog`
- `Models/` — `AppConfig`/`CameraConfig`, `LayoutDefinition`, `LayoutShape` (il catalogo delle
  forme di disposizione: griglie uniformi e griglie con riquadri in evidenza, per schermi
  normali e larghi; solo geometria), `CustomLayout` (una disposizione personalizzata: una
  forma e la telecamera di ogni posto), `LayoutPreview` (i dati di una miniatura),
  `RtspTemplatePresets`, `DeviceInfo`
- `Themes/DarkTheme.xaml` — colori e stili condivisi: nelle viste niente colori scritti a mano,
  sempre le risorse `Brush.*`, `Button.*`, `Input.*`, `Text.*`, `Card`, `Nav.Item`, `Tabs*`. Il
  codice che colora o disegna prende i pennelli da `Themes/ThemeBrushes.cs`
- `CamelotView/docs/` — `PROTOCOLLO.md`, `MIGRAZIONE-LIBVLC4.md`; `CamelotView/COMPATIBILITA.md`
- `tools/` — script Python: diagnostica in sola lettura dei dispositivi, riassunto della copertura,
  disegno dell'icona (`make_icon.py`: l'icona è generata dal codice, non è un file disegnato a mano)
- alla radice: `README.md` / `README.it.md`, `CHANGELOG.md` (va aggiornato quando una modifica si
  nota usando il programma), `SECURITY.md`, `LICENSE` (MIT), `.github/` (modelli per
  segnalazioni e modifiche)

## Regole tecniche da non rompere

- **Limite connessioni**: NVR e telecamere reggono poche sessioni RTSP simultanee
  (~5). Ogni sessione DEVE ricevere il TEARDOWN alla chiusura; mai sessioni
  doppie/zombie. Il processo non deve mai restare zombie (teardown con timeout +
  `Environment.Exit`).
- **Mai `Stop()` di LibVLC sul thread dell'interfaccia**: se il flusso sta
  creando la sua uscita video, lo Stop aspetta l'uscita video e l'uscita video aspetta la
  finestra, cioè il thread dell'interfaccia: l'app si blocca per sempre (riprodotto
  passando a «Dispositivo» 1-2 s dopo l'avvio dei flussi). Dal vivo si usa
  `CameraService.StopStreamAsync` (annulla subito l'avvio pendente, Stop in background;
  `StartStream` aspetta l'arresto in corso dello stesso canale); `StopStream` sincrono solo da codice già in background. Nella riproduzione (`PlaybackService.StopSessions`) l'ordine dei comandi va mantenuto, quindi lo Stop resta sincrono ma, se chi chiama è il thread dell'interfaccia, lo esegue un thread del pool e l'interfaccia aspetta: quell'attesa lascia passare i messaggi fra finestre e il blocco non si presenta. Export e cattura dei fotogrammi non hanno una finestra video e non sono soggetti al problema
- **Mai staccare un player dal suo riquadro mentre è attivo**: un flusso che sta ancora
  partendo, rimasto senza finestra, fa aprire a LibVLC una finestra sua sul desktop. Un
  riquadro che esce dalla disposizione viene nascosto subito e il player si stacca solo quando
  il flusso è fermo (`TileLifetime.Retire`: `CameraPanel.StopAsync`, poi `Detach`). Entrando
  nella vista singola i riquadri che escono restano invece nascosti con il flusso aperto per
  un minuto (`TileLifetime.Park`), così il ritorno è immediato; uscire dal dal vivo,
  «Riconnetti tutto» e la chiusura li chiudono subito. Il player di un canale è uno
  solo (`CameraService`): un riquadro nuovo per lo stesso canale lo prende soltanto dopo che
  quello vecchio l'ha lasciato (`CameraPanel.Initialize(…, previousOwner)`).
- **Un player senza finestra ha sempre un'uscita in memoria**: un player che
  legge un flusso senza mostrarlo (misura della risoluzione, cattura dei fotogrammi) riceve
  `VlcDiscardOutput` o i suoi richiami video prima del Play; lasciato senza, LibVLC apre una
  finestra sua sul desktop.
- **Le Impostazioni valgono da «Salva»**: il modello lavora su una copia (`Load` / `SaveTo`),
  con «Annulla» la configurazione non cambia; lo provano i test di andata e ritorno e campo
  per campo. Un comando verso il registratore che finisce dopo che il pannello è stato
  ricaricato non scrive più niente.
- **Viste e modelli (MVVM)**. Le viste senza video (pagina Dispositivo, Impostazioni,
  Disposizioni, configurazione iniziale, prova prestazioni) hanno lo XAML collegato ai dati del loro
  modello. La finestra principale tiene stato e decisioni nei suoi modelli e li applica dal
  codice a controlli e riquadri: riquadri e player, qualità «Auto» dalle misure della griglia,
  cambio di schermo, tutto schermo, chiusura con i TEARDOWN e la sequenza ordinata del cambio
  di vista sono codice della finestra, perché dipendono dall'ordine delle operazioni su
  LibVLC e sulle finestre. Le Registrazioni fanno lo stesso: stato e decisioni nei loro
  modelli, applicati dal codice; nella vista restano i riquadri video, i temporizzatori, le
  finestre di dialogo e l'ordine dei comandi ai servizi. Il riquadro video (`CameraPanel`) è
  code-behind, con il calcolo nei servizi. Per tutte:
  stato e comandi in `ViewModels/<Vista>ViewModel` (`ObservableObject`, `[ObservableProperty]`
  su proprietà `partial`, `[RelayCommand]`). Il modello riceve dal costruttore ciò che crea
  effetti (una funzione che dà il servizio, un `TimeProvider`) e non conosce controlli,
  `MessageBox`, `Dispatcher`, risorse o pennelli: un colore è un dato (`StatusLine.IsError`)
  e lo applica uno stile del tema. Si crea e si usa sul thread dell'interfaccia. Il code-behind
  crea il modello e tiene solo le manovre dei controlli; gli `x:Name` restano, perché le prove
  dell'interfaccia trovano i controlli per nome. Si prova senza finestra con `UiThread.Run` e
  il servizio vero su un gestore HTTP finto (`FakeNvrWeb`); i collegamenti dello XAML si
  provano caricando la vista vera su un thread STA (`BindingErrorTests`): un collegamento
  sbagliato compila e fallisce in silenzio, quindi ogni vista collegata ai dati ha la sua prova.
  Le prove che creano l'`Application` di WPF stanno nella stessa raccolta xUnit («Applicazione
  WPF»): ce n'è una sola per processo. Con `CAMELOTVIEW_RENDER_DIR=<cartella>`,
  `RenderedPagesTests` disegna su PNG le pagine senza video con dati inventati, per guardarne
  l'aspetto senza aprire finestre.
  Una vista che allinea i controlli dal codice non usa interruttori contro il rientro: il
  modello risponde «niente da fare» (`Unchanged`) a una richiesta per lo stato già in vigore,
  e gli eventi dei controlli appena allineati arrivano lì senza effetti.
  Le notizie che arrivano dai thread del pool (la ricerca in rete) entrano nel modello
  attraverso `Progress<T>` creati dal modello sul thread dell'interfaccia. Un temporizzatore
  che legge LibVLC resta nella finestra e passa il campione al modello. Una finestra di
  dialogo si chiude su un evento del modello; l'avviso modale lo mostra la finestra. Ciò che
  serve solo ai test resta `internal` (`InternalsVisibleTo` nel progetto dell'applicazione).
- **Disposizioni**: ogni disposizione ha una chiave, la stessa nella barra del dal vivo
  (`layoutBar`) e nella disposizione a video: il nome per le quattro automatiche (`grid`,
  `wide`, `focus`, `fullscreen`), `custom:<id>` per le personalizzate, `preset:<nome>` per
  quelle con nome. Chiavi, elenco e barra si leggono e si cambiano solo attraverso
  `LayoutCatalog`. Ciò che arriva dal file non si dà per buono: una chiave che non esiste più
  si salta, una forma sconosciuta vale 2×2, un canale ripetuto resta solo nel primo posto
  (un canale ha un solo riquadro), e se la disposizione a video è stata eliminata il dal vivo
  torna alla griglia. Senza `layoutBar` la barra ha le quattro automatiche.
- **Motion detection**: i dispositivi inviano solo eventi `State="true"` ripetuti,
  MAI un `false` esplicito → il client spegne per timeout (cooldown). Topic/campo
  non uniformi tra firmware (`MotionAlarm`/`State` vs `CellMotionDetector`/`IsMotion`).
- **Auth**: RTSP usa **Basic** (non Digest); ONVIF SOAP usa WS-UsernameToken digest.
- **Risposte dei dispositivi**: la traduzione del JSON sta in funzioni senza rete (`NvrChannels`,
  `NvrRecordings`, i metodi statici di `NvrDeviceReader`) e non si fida della forma: un campo
  assente o di tipo diverso dà un valore di ripiego, mai un errore. Una lettura nuova si aggiunge
  così, con il suo test su JSON scritto a mano.
- **Configurazione su disco**: si scrive solo attraverso `ConfigService.Save`, che scrive un
  file temporaneo forzato su disco e lo sostituisce al vero (il precedente diventa `.bak`).
  Un file che non si legge, o con una sezione mancante, non si sovrascrive mai: si ripiega
  sul `.bak` e lo si sposta da parte (`.broken-…`). La password non va in chiaro in nessun
  file, `.bak` compreso. Il campo `version` dice il formato: quando cambia si alza
  `AppConfig.CurrentVersion` e la conversione va in `ConfigService.UpgradeFormat`, l'unico
  punto in cui stanno.
- **API HTTP NVR**: ogni `frmUserLogin` aggiunge una voce alla lista utenti online
  e **non esiste logout funzionante** → un solo login per operazione, riuso della
  sessione, `Dispose` sempre. Test **solo in lettura** salvo accordo esplicito.
- **Build WPF**: non usare `<Version>`/`<AssemblyVersion>` nel csproj (race del
  markup compiler → CS2001 intermittente); usare `<FileVersion>`. Se la build dà
  `CS2001 _Content.g.cs` o `BG1002 .baml`, pulire `obj/` e ricompilare.
- **Test**: `CamelotView.Tests` (xUnit) copre le parti senza interfaccia né rete
  (`AntsCombDemuxer`, `H264TsMuxer`, URL di riproduzione, `ConfigService` su un file
  temporaneo; calcolo della posizione della finestra; valutazione della prova prestazioni e della continuità dei flussi; configurazione neutra; motivi dell'accesso fallito al registratore; giudizio sul firmware; verifica del video; riallineamento dell'elenco al registratore; lettura degli eventi di movimento; lettura delle sessioni RTSP; rilevamento per confronto dei fotogrammi; recupero di una configurazione rotta; modelli delle viste e della finestra principale, e collegamenti ai dati delle viste che li hanno; registro; regole del progetto) e,
  contro un finto registratore RTSP in ascolto solo su questo PC (`FakeRtspRecorder`), le sessioni
  aperte a mano: riproduzione veloce, controllo dei flussi, eventi di movimento, verifica del video
  (705 test in tutto, circa 4 secondi) con dati sintetici: nel repo
  non entrano registrazioni vere. Si lanciano con `dotnet test` dalla cartella della
  soluzione; se il programma è aperto (blocca `bin\Debug`) aggiungere `-o <cartella>`.
  Chi tocca quei componenti aggiunge o aggiorna i test. I dispositivi veri non hanno test
  automatici: si provano a mano o con un programma di prova fuori dal repo
- **Prove dell'interfaccia**: `CamelotView.UiTests` avvia il programma compilato con una
  configurazione di prova (`--config`, `--log-dir`, `--output-dir`, `--verbose`) e lo guida. Sono a richiesta:
  senza `CAMELOTVIEW_UI_TESTS=1` risultano «ignorate» e non aprono finestre; si saltano anche
  se il programma è già aperto (non chiudono mai un'istanza che non hanno avviato). Un
  avvio alla volta su tutto il PC (mutex di sistema). `CAMELOTVIEW_UI_TESTS_EXE` indica un
  eseguibile diverso da quello compilato. Trovano i controlli per `x:Name`: un controllo che
  serve a provare una vista ha un `x:Name`, e negli elenchi un
  `AutomationProperties.AutomationId` con il canale (`CameraName{n}`, `DirectIp{n}`). A ogni
  chiusura il pilota controlla da sé: uscita spontanea con codice 0, TEARDOWN per ogni
  sessione RTSP, dal registratore solo letture, nessuna riga `[Binding]` né di errore nel
  registro, nessuna finestra video di LibVLC fuori dai riquadri. «n/n stream» nella barra di
  stato non prova che il video arrivi (resta così per circa 12 s anche senza video): le prove
  aspettano 13 s. Il finto registratore serve anche le registrazioni: ricerca, `/recording` a
  tempo reale con salto e pausa, `/recording_comb` al ritmo di chi legge, che ignora
  `Scale`/`Speed` e dopo il TEARDOWN continua a mandare finché il client legge: una
  riproduzione veloce chiusa senza leggere fino al silenzio fa fallire la prova. Le due barre
  disegnate a mano (riproduzione e giornata) sono cursori di UI Automation con il valore in
  secondi: impostarlo fa ciò che fa il clic. Con `--output-dir` esportazioni e istantanee
  vanno nella cartella della prova, senza «Salva con nome» né appunti. Aprono finestre e prendono il primo piano: si lanciano quando il PC non
  serve ad altro, mirate alle viste toccate (filtro sul nome), e tutte insieme solo prima di
  un rilascio.
- **Analizzatori**: `AnalysisMode=Recommended` nel csproj, la build va tenuta a **zero
  avvisi** e lo garantisce il compilatore (`TreatWarningsAsErrors`; restano
  avvisi solo le segnalazioni sulle dipendenze, NU190x). `.editorconfig` nella cartella
  della soluzione attiva in compilazione le regole sul codice morto (IDE0051, IDE0052,
  IDE0059, IDE0060, IDE0044, IDE0035). Stringhe che finiscono in URL, protocollo, config o file: sempre
  `CultureInfo.InvariantCulture` / `StringComparison.Ordinal`. Un avviso si sopprime
  solo con `[SuppressMessage]` e motivazione scritta; in `NoWarn` stanno solo le
  regole che non riguardano un'applicazione (CA1716, CA1720).

## Controlli automatici: cosa gira e quando

| Quando | Cosa controlla | Blocca |
|---|---|---|
| A ogni compilazione (`dotnet build`) | Riferimenti nulli (`Nullable`), analizzatori .NET (`AnalysisMode=Recommended`), codice morto e sviste (regole IDE di `CamelotView/.editorconfig`, attive in compilazione con `EnforceCodeStyleInBuild`) | Sì: ogni avviso è un errore (`TreatWarningsAsErrors`) |
| A ogni compilazione | Complessità: un metodo con complessità ciclomatica oltre 15 (CA1502, soglia in `CamelotView/CamelotView/CodeMetricsConfig.txt`), codice poco mantenibile (CA1505), classi che dipendono da troppi tipi (CA1506) | Sì. Un metodo nuovo troppo complesso va spezzato, non marcato |
| A ogni compilazione | Dipendenze con falle note (NU1901-NU1904) | No: restano avvisi, da guardare |
| Al commit, con l'hook attivato | Segreti nei file in consegna, con [gitleaks](https://github.com/gitleaks/gitleaks) se è installato | Sì |
| Al commit, con l'hook attivato | Formattazione dei file C# in consegna (`dotnet format --verify-no-changes`: spazi, fine riga, codifica, ordine degli `using`) | Sì; si corregge con `dotnet format CamelotView/CamelotView.sln` |
| Al commit, con l'hook attivato | Compilazione e test xUnit, se il commit tocca il codice | Sì |
| A mano (`dotnet test` dalla cartella della soluzione) | Gli stessi test, durante il lavoro | — |
| A mano, con `CAMELOTVIEW_UI_TESTS=1` (`dotnet test CamelotView.UiTests`) | L'interfaccia nel programma vero: avvio, misura delle risoluzioni, disposizioni, navigazione, riconnessione, disposizioni con nome, pagina Disposizioni, movimento, Impostazioni, Dispositivo, Registrazioni (ricerca, riproduzione, salti, esportazioni, istantanea), configurazione iniziale, tutto schermo, chiusura programmata | — (40 prove, da 7 a 15 minuti; apre finestre) |

L'hook è `.githooks/pre-commit`. Git non attiva da solo gli hook di un repository: una volta,
dopo aver clonato, si lancia `git config core.hooksPath .githooks`. Compila in una cartella a
parte (`.git/precommit-build`), quindi funziona anche con il programma aperto.

Fine riga e codifica: `.gitattributes` (LF nel repository, CRLF nella copia di lavoro; LF per
gli script) e `.editorconfig` (UTF-8 senza BOM). La versione del .NET SDK è fissata in
`global.json`.

**Le regole del progetto sono test.** `ArchitectureRulesTests` e `RepositoryContentTests`
leggono i sorgenti e falliscono se qualcuno viola una regola scritta in questo file:

| Regola | Cosa guarda il test |
|---|---|
| Istanze e media di LibVLC nascono solo in `VlcEngine` | `new LibVLC(` e `new Media(` altrove |
| I player si fermano solo attraverso `VlcEngine` | `.Stop()` su una variabile il cui nome contiene «player» |
| L'interfaccia web del registratore si usa solo dai file `Services/Nvr*.cs`, e la sessione la apre solo `NvrApiService` | indirizzi `/digest/…` e `frm…` in altri file; `new HttpClient` o `LoginAsync` negli altri file `Nvr*` |
| Dal registratore si legge soltanto | elenco chiuso delle chiamate, tutte di tipo 0; nessun metodo HTTP di scrittura |
| Colori solo dal tema | colori scritti a mano nelle viste e nel codice: nessuno |
| Metodi e classi non troppo complessi | i punti oltre soglia sono marcati con `SuppressMessage`. **Debito contato**: 5, può solo scendere |
| Il registro si scrive solo attraverso `Log` | `Console.Write…` fuori da `Log.cs` |
| Si cattura ciò che ci si aspetta | `catch` generici (senza tipo, o `Exception` senza filtro `when`): ammessi solo ai confini (gestore di evento, ciclo che deve restare vivo, chiamata dal codice nativo); altrove `catch (Exception ex) when (ExpectedFailures.Is…(ex))`. **Debito contato**: 9, può solo scendere |
| Un errore non sparisce | ogni `catch` generico scrive nel registro o rilancia |
| Un file non fa troppe cose | più di 600 righe: vietato per i file nuovi; i tre già oltre hanno ciascuno un tetto (**debito contato**) e possono solo ridursi |
| Niente attese bloccanti su compiti asincroni | `.Wait()`, `Task.WaitAll`, `GetAwaiter().GetResult()`: restano le quattro volute, spiegate dove stanno (**debito contato**) |
| I modelli delle viste non conoscono l'interfaccia | nei file di `ViewModels/`: `System.Windows.Controls`, `MessageBox`, `Dispatcher`, `FindResource`, pennelli. Nessun debito |
| `async void` solo nei gestori di evento | metodi `async void` con una firma diversa da `(object sender, …EventArgs e)`: un'eccezione non torna a chi chiama e chiude il programma; altrove `async Task`. **Debito contato**: 1, può solo scendere |
| Niente indirizzi di un impianto vero | indirizzi di rete locale nei file, salvo gli esempi dichiarati; nei test solo `192.0.2.x` |
| Niente indirizzi fisici di dispositivi | indirizzi MAC in qualunque file di testo |

Sono controlli sul testo del codice (commenti esclusi), non sul significato: riconoscono le
forme usate nel progetto, non ogni modo di aggirarle. I debiti hanno il numero attuale
scritto nel test: chi ne toglie abbassa il numero, chi ne aggiunge fa fallire il test. Una
regola nuova in questo file va accompagnata, se si può, dal suo test.

**Copertura dei test.** Si misura senza installare altro, dalla cartella della soluzione:

```
dotnet test --collect "Code Coverage;Format=cobertura" --results-directory <cartella>
python tools/coverage_report.py <cartella>
```

Ultima misura: 53,8% delle righe eseguibili in tutto, 56,3% nei servizi, 97,9% nei modelli
delle viste, 0% nel codice delle tre viste con il video (finestra principale, riquadro,
Registrazioni). La misura conta solo i test senza interfaccia: le prove dell'interfaccia
girano su un altro processo e non vi entrano. Il numero complessivo dice poco: conta che la
logica senza interfaccia stia in classi a sé e sia coperta (`H264TsMuxer`,
`MotionMetadataParser`, `CameraListSync`, `FirmwareCompatibility`, `SettingsViewModel`,
`LiveLayoutViewModel`, `LayoutsViewModel` al 100%;
con il finto registratore `StreamContinuity` al 93%, `FastPlaybackSession` al 77%,
`MetadataMotionSource` al 75%). Restano scoperti i servizi che hanno bisogno di LibVLC
(`CameraService`, `PlaybackService`, `ClipExportService`). Quando si tocca una vista, la
logica che non è disegno va portata in un modello o in un servizio e provata lì.

Non ci sono, oggi: la compilazione con i test a ogni caricamento (integrazione continua), un
controllo del codice duplicato, una soglia minima di copertura.

Lo stack è tutto nei file di progetto (`CamelotView.csproj` e i due dei test): .NET 10, WPF,
LibVLCSharp e LibVLC dai pacchetti NuGet, CommunityToolkit.Mvvm per i modelli delle viste, xUnit
per i test. Non c'è altro da installare oltre al .NET SDK.

## Registro ed errori

- Si scrive con `Log.Debug/Info/Warning/Error("Componente", messaggio[, eccezione])`. `Debug` è
  il dettaglio che serve solo a chi indaga (clic, passi interni): finisce nel file solo avviando
  il programma con `--verbose`. Un'operazione fallita è `Warning` se il programma prosegue,
  `Error` con l'eccezione se l'utente resta senza ciò che ha chiesto.
- `Log` toglie da ogni riga le credenziali che compaiono negli indirizzi: non serve mascherarle
  a mano, e non c'è modo di scriverle per sbaglio.
- Un `catch` dice cosa sa gestire: `catch (Exception ex) when (ExpectedFailures.IsNetwork(ex))`.
  Ciò che non è atteso è un difetto e deve arrivare al gestore generale, che lo registra e
  avvisa l'utente. Se manca una categoria si aggiunge a `ExpectedFailures`, non si allarga il
  `catch`.

## Cosa non deve entrare nel repository

- Firmware, catture di rete, registrazioni vere, suoni o altro materiale del produttore.
- Password, numeri di serie, indirizzi MAC, indirizzi IP pubblici, nomi di impianti o di persone:
  nei test e negli esempi si usano dati inventati (indirizzi `192.0.2.x`).
- I risultati degli strumenti di diagnostica (`tools/*.json` è escluso apposta: contengono il
  numero di serie del dispositivo).
- Le note di chi sviluppa sul proprio impianto: stanno in `CLAUDE.local.md`, escluso dal repository.

## Verso i dispositivi

- Il programma **legge soltanto**: nessuna scrittura di configurazione sui dispositivi senza che
  sia stata decisa e documentata.
- Standard (RTSP, ONVIF) dove danno lo stesso risultato; le parti del produttore solo dove danno
  qualcosa in più, e allora descritte in `PROTOCOLLO.md`.
- Ciò che è stato visto solo nei file di un firmware o su un solo apparecchio va dichiarato come
  tale: i livelli sono «provato», «stessa interfaccia nel firmware», «solo dal vivo»
  (`COMPATIBILITA.md`, `FirmwareCompatibility`).
