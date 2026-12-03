<p align="center">
  <img src="CamelotView/docs/icon.png" width="128" alt="L'icona di Camelot View 101: un castello con le telecamere al posto dei cannoni">
</p>

# Camelot View 101

*[Read in English](README.md)*

Un visualizzatore per Windows per gli impianti di videosorveglianza IP Comelit
basati su hardware antsvision (provato sull'NVR **Comelit IPNVR116D**). Mostra
il video dal vivo di più telecamere (qui delle **IPCAM162B**), reagisce agli eventi di movimento calcolati
dalle telecamere stesse, e cerca, riproduce ed esporta le registrazioni
conservate sull'NVR. Funziona su Windows 11.

> **Progetto indipendente.** Non è collegato a Comelit Group S.p.A. né ad altri
> produttori, e non è da loro approvato o supportato. I marchi appartengono ai
> rispettivi titolari e sono citati solo per indicare i dispositivi compatibili.

## Perché esiste

Il programma per Windows che Comelit fornisce per questi dispositivi è
**Comelit View 100**. Sull'impianto per cui è nato questo progetto funziona con
Windows 10 ma non con Windows 11. L'interfaccia web dei
dispositivi si apre ancora in un browser attuale per la configurazione, ma
visione dal vivo e riproduzione richiedono un plug-in (ActiveX o Flash) che
nessun browser attuale esegue. NVR e telecamere funzionano ancora benissimo: manca solo un modo
per usarli da un PC di oggi. Il software attuale di Comelit, CCTV Manager Pro, è
fatto per le serie più recenti e non è stato possibile collegarlo a questo NVR.

Questo progetto colma quel vuoto usando standard aperti (RTSP, RTP, ONVIF) e
ciò che si è potuto capire osservando come i dispositivi comunicano sulla rete
locale. Se hai lo stesso hardware, magari venduto con un altro marchio, può
funzionare anche per te.

## Cosa fa

- **Dal vivo**: più telecamere insieme, disposizioni selezionabili e salvabili
  con un nome, disposizioni personalizzate costruite da un catalogo di forme
  (griglie uniformi, oppure uno o due riquadri grandi con gli altri attorno)
  scegliendo la telecamera di ogni riquadro, riconnessione automatica, modalità
  a tutto schermo. Ogni canale
  può prendere video ed eventi di movimento direttamente dalla telecamera
  invece che dall'NVR, così il dal vivo funziona anche a NVR spento.
- **Rilevamento del movimento** dagli eventi che le telecamere calcolano da
  sole (traccia metadata ONVIF inoltrata dall'NVR): il PC non analizza le
  immagini. Per i dispositivi che non pubblicano eventi c'è un ripiego che
  confronta i fotogrammi.
- **Avviso sonoro** all'inizio di un movimento: un suono incorporato oppure un
  proprio file WAV, con volume regolabile e intervallo minimo tra due avvisi.
- **Registrazioni**: ricerca per giorno e canale con linea del tempo,
  riproduzione con spostamento libero, anche a velocità x2, x4 e x8,
  istantanee ed esportazione di uno spezzone in MP4 senza ricodifica.
- **Pagina del dispositivo**: stato e configurazione dell'NVR in sola lettura
  (rete, ora, dischi, canali, piani di registrazione, impostazioni del
  movimento, utenti).
- **Contorno**: interfaccia in inglese e in italiano, procedura guidata al primo
  avvio, impostazioni dall'interfaccia, avvio con Windows, chiusura giornaliera
  programmata con spegnimento del PC facoltativo, file di log, password dell'NVR
  salvata cifrata per l'utente Windows corrente (DPAPI).

## Hardware provato

| Ruolo | Dispositivo | Firmware |
|---|---|---|
| NVR | Comelit **IPNVR116D** (16 canali, OEM antsvision) | `V1.2.2_170928` |
| Telecamere IP | Comelit **IPCAM162B** (OEM antsvision) | `V3.1.20170907` |
| Telecamere IP | Comelit **IPCAM168A** (OEM antsvision) | `V3.0.20170209` |

Tutto ciò che sta in questo repository è stato sviluppato e verificato su
questo solo impianto. Appartiene alla **serie 100** di Comelit, quella gestita
dal programma *Comelit View 100* (ultima versione 2.0, maggio 2019), che
secondo Comelit non è garantito sui sistemi successivi a Windows 7. Per quel
programma Comelit elenca 67 modelli (registratori IPNVR1xx e AHDVR1xx, telecamere
IPCAM1xx e IPPTZ1xx): è l'hardware a cui questo progetto si rivolge.

Quanto ci si può aspettare che funzioni, in tre livelli:

- **Provato**: i tre dispositivi qui sopra.
- **Stessa interfaccia nel firmware**: i registratori della linea 2017-2018
  (sigle che finiscono in D, E o F, e gli AHDVR1xx). I loro pacchetti firmware
  contengono la stessa interfaccia web e gli stessi indirizzi del video;
  l'IPNVR125D ha lo stesso identico file dell'IPNVR116D. Confronto fatto sui
  file, non sugli apparecchi.
- **Solo dal vivo**: i registratori del 2015-2016 (IPNVR104B, 108B, 116B, 116C,
  125A). Stessi indirizzi del video, ma un'interfaccia web diversa:
  registrazioni e pagina Dispositivo non dovrebbero funzionare.

Con un registratore il modello delle telecamere non conta. Dettagli ed elenco
completo in [COMPATIBILITY.md](CamelotView/COMPATIBILITY.md).

La visione dal vivo dovrebbe funzionare anche con qualunque NVR o telecamera
che trasmetta H.264 via RTSP: l'app include i preset degli URL per Hikvision,
Dahua, Reolink, Uniview, TP-Link, Foscam, Axis e Vivotek, presi dalla
documentazione dei produttori e **non provati su hardware reale**.
Registrazioni, pagina del dispositivo e rilevamento automatico dei canali
funzionano solo con l'NVR Comelit/antsvision. Vedi
[COMPATIBILITY.md](CamelotView/COMPATIBILITY.md).

## Come parla con i dispositivi

| Per fare cosa | Con che cosa | Di chi è |
|---|---|---|
| Video dal vivo | RTSP e RTP, video H.264 | Standard aperti; solo la forma degli indirizzi è del produttore |
| Eventi di movimento | Traccia di metadata ONVIF dentro il flusso RTSP | Standard ONVIF |
| Ricerca delle registrazioni, pagina Dispositivo, elenco dei canali | Interfaccia HTTP/JSON del registratore, la stessa che usa la sua pagina web | Del produttore, non documentata |
| Riproduzione ed esportazione delle registrazioni | RTSP | Standard; solo la forma degli indirizzi è del produttore |
| Riproduzione ed esportazione veloci | RTSP con il video in un contenitore proprio del produttore (`AntsComb`) | Del produttore, non documentato |

Le parti del produttore sono state ricostruite osservando il traffico fra i
dispositivi e i loro client, e sono descritte in
[docs/PROTOCOL.md](CamelotView/docs/PROTOCOL.md) perché chiunque possa
verificarle o riusarle. Il programma **non usa** il protocollo con cui il
registratore prende il video dalle telecamere né il collegamento cloud del
produttore, e **non contatta servizi su Internet**: parla solo con gli
indirizzi che gli indichi, sulla rete locale.

## Requisiti

- Windows 11 a 64 bit, dove è sviluppato e provato. Dovrebbe funzionare anche su
  Windows 10, ma non è stato provato, e Microsoft non supporta più .NET su Windows 10.
- L'NVR raggiungibile sulla rete locale, con nome utente e password.

## Scaricare e avviare

Scarica `CamelotView-<versione>-win-x64.zip` dalla pagina
[Releases](https://github.com/chrdrk/camelot-view/releases), estrailo dove vuoi e
avvia `CamelotView.exe` nella cartella `CamelotView`. Non si installa niente e non
serve altro: il pacchetto contiene il runtime .NET e le librerie video.

Al primo avvio una procedura guidata chiede indirizzo e credenziali dell'NVR.
Le impostazioni stanno in `%LocalAppData%\CamelotView\config.json`, i log in
`%LocalAppData%\CamelotView\logs`: sono fuori dalla cartella del programma, quindi
una versione nuova estratta in qualunque posto le ritrova.

- **Il programma non è firmato.** La prima volta Windows può mostrare «PC protetto
  da Windows»: scegli «Ulteriori informazioni», poi «Esegui comunque». Per
  controllare che il file sia quello pubblicato qui, confronta il risultato di
  `certutil -hashfile CamelotView-<versione>-win-x64.zip SHA256` con il file
  `.sha256` che sta accanto allo zip.
- **Per toglierlo**: se hai attivato «Avvia Camelot View 101 all'accesso a Windows»,
  disattivalo prima dalle Impostazioni (è un collegamento che punta alla cartella
  del programma); poi cancella la cartella. Impostazioni e log spariscono
  cancellando `%LocalAppData%\CamelotView`; istantanee e clip sono tue e restano in
  `Immagini\CamelotView` e `Video\CamelotView`.
- **Se sposti la cartella**, disattiva e riattiva quella stessa impostazione, così il
  collegamento punta al posto nuovo.

Le licenze delle librerie contenute nel pacchetto sono in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Compilare dai sorgenti

Serve il [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) e
nient'altro.

```
git clone https://github.com/chrdrk/camelot-view.git
cd camelot-view
dotnet build CamelotView/CamelotView.sln -c Release
CamelotView\CamelotView\bin\Release\net10.0-windows\CamelotView.exe
```

Il pacchetto della pagina Releases si produce con
`dotnet publish CamelotView/CamelotView/CamelotView.csproj -p:PublishProfile=win-x64`,
che scrive lo zip e il suo SHA-256 in `artifacts/release`.

| Tasto | Azione |
|---|---|
| F1 / F2 / F3 / F4 / F5 | Live / Registrazioni / Impostazioni / Dispositivo / Disposizioni |
| Ctrl+1 … Ctrl+9 | Nel dal vivo, le disposizioni della barra, nel loro ordine |
| F11 | Attiva e disattiva il tutto schermo |
| Esc | Esce dal tutto schermo |

Per partire direttamente a tutto schermo: `--fullscreen` (oppure `--kiosk`). Con `--verbose` il
file di log riporta anche il dettaglio che serve a indagare un problema. Con
`--config <file>` il programma usa un altro file di configurazione al posto del solito; se
il file non esiste parte la configurazione iniziale. Con `--log-dir <cartella>` i file di
log vanno in quella cartella invece che in quella solita. Con `--output-dir <cartella>`
esportazioni (elenco delle registrazioni, clip) e istantanee vanno in quella cartella con il
nome di serie, senza la finestra «Salva con nome» e senza copia negli appunti. Con
`--lang <en|it>` l'interfaccia usa quella lingua per quell'avvio, qualunque cosa dicano le
Impostazioni (`--lang auto` segue Windows).

## Da sapere

- **L'interfaccia è in inglese e in italiano.** Segue la lingua di visualizzazione di
  Windows; Impostazioni → «Avvio e chiusura» → «Lingua dell'interfaccia» ne sceglie una, dal
  prossimo avvio. La documentazione tecnica è in inglese.
- **Poche connessioni contemporanee.** Questi dispositivi accettano solo una
  manciata di sessioni RTSP alla volta (circa cinque). L'app gira in una sola
  istanza e chiude sempre le sue sessioni all'uscita; gli altri client
  collegati nello stesso momento consumano lo stesso limite.
- **Va usata su una rete di cui ti fidi.** I dispositivi autenticano l'RTSP con
  il metodo Basic, quindi le credenziali viaggiano in chiaro sulla rete.
- **L'app legge soltanto dall'NVR.** Non modifica mai la configurazione del
  dispositivo.
- **Non c'è ancora**: più di un NVR, telecamere con credenziali diverse da
  quelle dell'NVR, audio nelle registrazioni.

## Documentazione

- [docs/PROTOCOL.md](CamelotView/docs/PROTOCOL.md): come comunicano i
  dispositivi (RTSP, traccia metadata ONVIF usata per il movimento, interfaccia
  HTTP/JSON dell'NVR, porte, particolarità del firmware) e cosa è standard e
  cosa è specifico del produttore.
- [COMPATIBILITY.md](CamelotView/COMPATIBILITY.md): preset degli URL RTSP per
  produttore.
- [tools/](tools/): due script Python di diagnostica in sola lettura, uno che
  stampa gli eventi di movimento della traccia metadata di un canale e uno che
  interroga l'interfaccia HTTP dell'NVR.

## Contribuire

Il contributo più utile sono le segnalazioni da altri dispositivi: marca,
modello, versione del firmware, percorsi RTSP e cosa funziona o no. L'elenco di
ciò che serve è in fondo a [docs/PROTOCOL.md](CamelotView/docs/PROTOCOL.md).
Prima di pubblicare log o catture di rete, togli password, numeri di serie e
indirizzi IP pubblici.

Chi mette mano al codice trova in [CLAUDE.md](CLAUDE.md) la struttura del
progetto e le regole tecniche da non rompere (limite di sessioni dei
dispositivi, arresto dei flussi video, test e avvisi di compilazione). Lo stesso
file fa da istruzioni per gli assistenti di programmazione.

## Note legali

- Le note sul protocollo derivano dall'osservazione del traffico e
  dall'interrogazione di dispositivi sulla rete dell'autore, ai fini di
  interoperabilità. Il repository non contiene firmware né altro materiale del
  produttore, e non ne vanno aggiunti.
- Comelit, antsvision, ONVIF e gli altri nomi citati sono marchi dei rispettivi
  titolari, usati solo per indicare i dispositivi.
- La riproduzione video usa [LibVLC](https://www.videolan.org/vlc/libvlc.html) e
  [LibVLCSharp](https://github.com/videolan/libvlcsharp), entrambi con licenza
  LGPL 2.1 o successiva.
- I modelli delle viste usano il
  [.NET Community Toolkit](https://github.com/CommunityToolkit/dotnet) (MVVM), con licenza
  MIT.

## Licenza

[MIT](LICENSE). Vale per il codice e per la documentazione di questo repository.
LibVLC e LibVLCSharp si scaricano come pacchetti NuGet alla compilazione e
conservano la loro licenza (vedi le note legali qui sopra).
