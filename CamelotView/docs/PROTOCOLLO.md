# Protocollo NVR / telecamere — note tecniche

Documentazione del funzionamento di rete dell'NVR e delle telecamere usati da
Camelot View 101, ricavata per **osservazione del traffico** e interrogazione dei
dispositivi sulla rete locale. Serve a chi vuole capire come l'app comunica con
l'hardware, adattarla ad altri dispositivi, o contribuire con specifiche di
modelli diversi.

> **Natura delle specifiche.** Il livello di trasporto è interamente basato su
> **standard aperti** — RTSP (RFC 2326), RTP (RFC 3550), SDP (RFC 4566) e
> **ONVIF** (specifiche pubbliche su [onvif.org](https://www.onvif.org)). Le
> uniche parti proprietarie sono alcune convenzioni del firmware (path degli URL
> RTSP, porte, una quirk negli eventi di movimento): sono documentate qui come
> osservazione del comportamento del dispositivo, ai fini di interoperabilità.
> Nessun contenuto del firmware è incluso o ridistribuito.

---

## 1. Dispositivi di riferimento

| Ruolo | Modello / firmware |
|---|---|
| NVR | Comelit **IPNVR116D**, firmware `V1.2.2_170928` (OEM antsvision) |
| Telecamere IP | Comelit **IPCAM162B** (OEM antsvision), firmware `V3.1.20170907`, e **IPCAM168A**, firmware `V3.0.20170209` (ciascuno letto su una telecamera) |

L'NVR e le telecamere stanno sulla **stessa LAN** (non dietro una sotto-rete PoE
isolata). Le telecamere sono dispositivi autonomi con il proprio IP, stream RTSP
e servizio ONVIF; l'NVR le aggrega.

### Architettura del rilevamento movimento

Il motion detection è calcolato **a bordo di ogni telecamera** (motore
`smart_motion` nel firmware), non dall'NVR. La telecamera pubblica i propri
eventi via ONVIF; l'NVR li **riceve e li ri-espone** sui propri canali. Si può
quindi leggere il movimento sia direttamente dalla telecamera, sia (come fa
Camelot View 101) dall'NVR, dove è già etichettato per canale.

```
Telecamera  ──(ONVIF/RTSP)──►  NVR  ──(RTSP metadata)──►  client
  smart_motion                      aggrega/inoltra                 (app)
```

---

## 2. Mappa delle porte

### NVR
| Porta | Servizio |
|---|---|
| 80 | Web server `NVRDVRIPC` (HTTP) — **niente** `device_service` ONVIF su questa porta (404) |
| 554 | RTSP (auth **Basic**) |
| 8081 | HTTPS (nginx) — interfaccia web di gestione |
| 8082 | Servizio ONVIF (gSOAP): `/onvif/device_service` |
| UDP 3702 | WS-Discovery: risponde alla ricerca ONVIF e dichiara la porta 8082 |

### Telecamere
| Porta | Servizio |
|---|---|
| 80 | ONVIF `device_service` completo + HTTP |
| 443 | HTTPS |
| 554 | RTSP (auth **Basic**) |

L'NVR ha un servizio ONVIF sulla porta **8082**, non sulla 80 dove lo si cerca di solito. Lo si scopre con la ricerca ONVIF standard
(WS-Discovery, richiesta `Probe` a `239.255.255.250:3702`), a cui rispondono sia l'NVR sia
le telecamere. Dalle risposte si distinguono così:

| | NVR | Telecamere |
|---|---|---|
| Indirizzo dichiarato | `http://<ip>:8082/onvif/device_service` | `http://<ip>/onvif/device_service` |
| Ambito `Profile/…` | `Streaming` e **`G`** (registrazioni) | solo `Streaming` |
| Ambito `name/…` | nome del dispositivo | nome dato alla telecamera |
| Ambito `type/…` | `video_encoder`, `audio_encoder`, `ptz`, `Network_Video_Transmitter` | gli stessi: non distingue |

Il modello commerciale non compare (`hardware/…` vale `1` sull'NVR e ripete il nome sulle
telecamere). `GetServices` sull'NVR risponde senza credenziali ed elenca, versione 2.21:
Device, Network, Security, System, Media, PTZ, Imaging, Events, **Replay, Search,
Recording**. `GetSystemDateAndTime` chiede invece le credenziali (401), contro lo standard.

Prova in sola lettura del 30/11/2026 sull'NVR (firmware 1.2.2), con le credenziali nel
messaggio (WS-UsernameToken, password in forma digest):

| Chiamata | Esito |
|---|---|
| `GetDeviceInformation` | risponde: produttore `-`, modello `1`, firmware `1.2.2`, più un campo fuori standard `AntsDeviceGroup`. Il modello commerciale non c'è nemmeno qui |
| `GetRecordings` | risponde: gli intervalli registrati delle **ultime 24 ore** di tutti i canali, solo flusso principale, solo traccia video. Identificativo `recording_<canale>_<flusso>_<inizio>_<fine>` (secondi dal 1970, UTC) |
| `GetRecordingSummary` | risposta vuota |
| `FindRecordings` | risposta vuota, nessun identificativo di ricerca |
| `FindEvents` con intervallo di tempo (argomento `tns1:RecordingHistory/Recording/State`) + `GetEventSearchResults` + `EndSearch` | **funziona**: restituisce gli intervalli registrati nel periodo chiesto, tagliati all'inizio del periodo. Ha ignorato il filtro sulla registrazione (ha risposto per tutti i canali) |
| `GetReplayUri` | risponde con `rtsp://<ip>:554/recording?ch=…&stream=0&start=…&stop=…`: lo stesso indirizzo di §3, con gli orari nell'ora locale del dispositivo |

Quindi una ricerca delle registrazioni per periodo esiste anche per via standard
(`FindEvents`), e l'indirizzo di riproduzione che il programma compone a mano è quello che
il dispositivo stesso dichiara. Cautele: provato su un solo periodo (le ultime 10 ore) e
senza confrontare il risultato con `frmFlashVideoQuery`; i fusi orari sono trattati in modo
incoerente (la registrazione in corso risulta finire un'ora nel futuro, `EndSearch`
restituisce l'ora locale marcata come UTC); una delle chiamate della prima prova ha aggiunto
una voce agli utenti collegati, la ricerca per eventi no (non isolato quale). **Non
verificato** se i registratori con firmware diverso hanno lo stesso servizio.

---

## 3. RTSP

### Autenticazione

**HTTP Basic**, non Digest. La challenge riportata dal server è:

```
WWW-Authenticate: Basic realm="@"
```

Header da inviare:

```
Authorization: Basic <base64("username:password")>
```

### URL degli stream (convenzione firmware antsvision)

| Stream | URL |
|---|---|
| Principale (H.264, ~1080p) | `rtsp://<ip>:554/ch{NN}.264` |
| Substream (H.264, ~360p) | `rtsp://<ip>:554/ch{NN}_sub.264` |

`{NN}` = numero canale a 2 cifre (`01`, `02`, …). Sulle telecamere singole il
canale è sempre `01`. Verificato interrogando direttamente una telecamera
(26/11/2026): stessi percorsi, stessa SDP con la traccia metadata, stesse
credenziali dell'NVR, e gli eventi di movimento hanno lo stesso formato
(`tns1:VideoSource/MotionAlarm`, `State="true"`, `VideoSourceToken` sempre
`VideoSource01`). L'`UtcTime` dell'evento non è affidabile: è l'ora locale
della telecamera, non UTC, e il firmware non segue il cambio tra ora legale e
solare nemmeno con NTP configurato (a fine novembre era ancora un'ora avanti).
Un client deve datare gli eventi con il proprio orologio. Esiste anche un parametro proprietario `?MediaType=3`
osservato nel traffico dell'app ufficiale, ma **non è necessario**: la traccia
metadata è presente anche senza.

### Tracce (SDP)

La `DESCRIBE` di un qualsiasi `ch{NN}.264` restituisce **due** media: il video e
una traccia metadata ONVIF.

```
m=video 0 RTP/AVP 96
a=rtpmap:96 H264/90000
a=control:?ctype=video

m=application 0 RTP/AVP 106
a=rtpmap:106 vnd.onvif.metadata/90000
a=control:?ctype=app106
a=sendonly
```

Per ricevere **solo** il movimento senza scaricare/decodificare il video, si fa
`SETUP` della sola traccia metadata:

```
SETUP rtsp://<ip>:554/ch{NN}.264?ctype=app106 RTSP/1.0
Transport: RTP/AVP/TCP;unicast;interleaved=0-1
```

### Keep-alive

Il `Session` header del `SETUP` riporta `timeout=60`. Senza traffico la sessione
viene chiusa dopo 60s: serve un `GET_PARAMETER` periodico (Camelot View 101 lo manda
ogni 25s) per tenerla viva.

---

## 4. Traccia metadata ONVIF (eventi di movimento)

### Trasporto

RTP su TCP **interleaved** (RFC 2326 §10.12). Sul socket RTSP si alternano:

- **Frame interleaved**: `'$'` (0x24) + canale (1 byte) + lunghezza (2 byte
  big-endian) + pacchetto RTP. I dati metadata sono sul canale interleaved `0`.
- **Risposte RTSP** (es. ack dei `GET_PARAMETER`): iniziano con `RTSP/1.0`.

Un client deve **demultiplexare** i due flussi sullo stesso socket.

Il payload RTP (dopo i 12 byte di header standard) è XML: documenti
`<tt:MetadataStream>`.

### Formato evento

```xml
<tt:MetadataStream xmlns:tt="http://www.onvif.org/ver10/schema"
                   xmlns:wsnt="http://docs.oasis-open.org/wsn/b-2"
                   xmlns:tns1="http://www.onvif.org/ver10/topics">
  <tt:Event>
    <wsnt:NotificationMessage>
      <wsnt:Topic Dialect="...Concrete">tns1:VideoSource/MotionAlarm</wsnt:Topic>
      <wsnt:Message>
        <tt:Message UtcTime="2025-12-27T08:23:27">
          <tt:Source>
            <tt:SimpleItem Name="VideoSourceToken" Value="VideoSource05"/>
          </tt:Source>
          <tt:Data>
            <tt:SimpleItem Name="State" Value="true"/>
          </tt:Data>
        </tt:Message>
      </wsnt:Message>
    </wsnt:NotificationMessage>
  </tt:Event>
</tt:MetadataStream>
```

Il programma legge anche l'altra forma prevista da ONVIF per il movimento, l'argomento
`tns1:RuleEngine/CellMotionDetector/Motion` con il campo `IsMotion` al posto di `State`.
**Non è mai stata vista** nella traccia metadata dei dispositivi provati: è letta come la
descrive lo standard, in vista di altri firmware. Chi la incontra su un apparecchio vero è
pregato di segnalarlo.

### ⚠ Quirk del firmware: non esiste l'evento "fine movimento"

Comportamento **osservato e verificato**: il firmware invia eventi
`State="true"` ripetuti mentre il movimento è attivo, ma **non invia mai**
`State="false"` a fine movimento (nel traffico catturato: 25 eventi, tutti
`true`, zero `false`). Quando il movimento cessa, la traccia semplicemente
smette di trasmettere.

Conseguenza per un client: non si può aspettare la transizione a `false`. Va
implementato un **timeout di auto-reset** — se non arrivano nuovi `true` entro N
secondi (Camelot View 101 usa 4s), si considera il movimento terminato.

Nota: il `VideoSourceToken` (`VideoSource05`…) non sempre coincide con il numero
di canale RTSP. Conviene attribuire l'evento al **canale della sessione** RTSP
(la sessione `ch03.264` riguarda il canale 3), non al token nel documento.

---

## 5. ONVIF SOAP (configurazione, sulle telecamere)

Le telecamere espongono un `device_service` ONVIF completo:

```
POST http://<ip-camera>/onvif/device_service
Content-Type: application/soap+xml; charset=utf-8
```

Servizi disponibili (namespace nella risposta): `device`, `media`, `events`,
`imaging`, `ptz`, `analytics`.

### Autenticazione SOAP

WS-UsernameToken con **PasswordDigest**:

```
Digest = Base64( SHA1( Nonce + Created + Password ) )
```

(`Created` in formato UTC ISO-8601, `Nonce` 16 byte casuali base64.)

### Lettura della zona di motion detection

La regola di movimento è un `CellMotionDetector` ONVIF. Si ottiene il token della
config analytics da `GetProfiles` (es. `VideoAnalyticsCfg01`), poi:

```
POST http://<ip-camera>/onvif/Analytics
<tan:GetRules>
  <tan:ConfigurationToken>VideoAnalyticsCfg01</tan:ConfigurationToken>
</tan:GetRules>
```

Risposta (esempio reale):

```xml
<tan:Rule Name="CellMotionDetector" Type="tt:CellMotionDetector">
  <tt:Parameters>
    <tt:SimpleItem Name="MinCount"      Value="4"/>
    <tt:SimpleItem Name="AlarmOnDelay"  Value="1000"/>
    <tt:SimpleItem Name="AlarmOffDelay" Value="1000"/>
    <tt:SimpleItem Name="ActiveCells"   Value="/AAKAQAAB4AAB+AAAYDfAA=="/>
  </tt:Parameters>
</tan:Rule>
```

- **`ActiveCells`** è una bitmap base64 della griglia di celle attive (nel
  dispositivo di test: 128 bit = griglia 16×8). Un bit a 1 = cella monitorata.
  Decodificandola si ricava esattamente quale porzione dell'immagine rileva il
  movimento. La si può **riscrivere** (via `ConfigureRules`/`ModifyRules`) per
  ridefinire la zona, senza usare l'interfaccia web del dispositivo.
- **`MinCount`** = numero minimo di celle che devono cambiare per dichiarare
  movimento. `AlarmOnDelay`/`AlarmOffDelay` in millisecondi.

Il nome amichevole della telecamera è leggibile da `GetScopes`
(`onvif://www.onvif.org/name/...`) o `GetDeviceInformation`.

---

## 5b. API HTTP/JSON dell'NVR (configurazione senza plugin)

L'interfaccia web dell'NVR (porta 80, e la stessa su 8081 HTTPS) è HTML +
jQuery che dialoga con il firmware tramite chiamate JSON. Il plugin video
(`<object type="application/x-rtspvideopluginv2">`, installer
`rtspvideoplugin2.0.exe` servito dal dispositivo, NPAPI: nessun browser attuale
lo carica) è usato **solo** per anteprima live, playback, browser file locale e
disegno delle zone (motion/privacy). Tutte le pagine di configurazione parlano
con l'API qui sotto, quindi restano utilizzabili anche senza plugin, e sono
replicabili da un client.

### Trasporto e autenticazione

```
POST http://<ip-nvr>/digest/frm<Nome>
Content-Type: application/json
{"Type": <int>, "Ch": <int>, "Data": { ... }}
```

(La web UI scrive `/goform/frm…` e lo riscrive in `/digest/frm…` lato client.)

1. **HTTP Digest** (RFC 2617, MD5, `qop=auth`) su ogni richiesta. Challenge
   osservata: `realm="antsvision.com"`, `domain="::"`, `opaque`, `stale`.
   Nota: la libreria Python `requests` non gestisce questa challenge; il
   Digest va calcolato a mano (vedi `tools/nvr_api_probe.py`).
2. **Login**: `frmUserLogin` con body `{"ip": "<ip>", "username": "…",
   "pwd": "<base64(password)>"}`. La risposta porta gli header **`S-HASH`,
   `X-HASH`, `C-HASH`**, da rimandare come header su tutte le richieste
   successive (la web UI li tiene in `sessionStorage`).
3. Risposte: `{"Result": 0, "Data": {...}}` in caso di successo,
   `{"Result": -1, "ErrorString": "..."}` in caso di errore.

### ⚠ Quirk: le sessioni si accumulano, non esiste logout

Ogni `frmUserLogin` aggiunge una voce a `frmUserOnline` (lista utenti online)
e **nessun endpoint di logout funziona**: `formLogoutCtrl` (usato dalla web UI
come form POST) risponde 404 sia su `/goform/` sia su `/digest/`. Le voci non
scadono a breve termine (osservate voci di mesi prima). Non è noto il limite
oltre cui il login viene rifiutato. Regola per un client: **un solo login per
operazione**, riuso della sessione, chiusura del socket keep-alive.

### Endpoint verificati (sola lettura)

| Endpoint | Body | Risposta (`Data`) |
|---|---|---|
| `frmUserLogin` | vedi sopra | `ChanNum`, `DVRType` (5=NVR, 3=IPC, 1=DVR), `SerialNumber`, `HttpPort`, `RTSPPort`, `RTMPPort`, `DVRPort`, `AlarmInPortNum`, `AlarmOutPortNum`, `SupportSmart`, `NVRIp[]`, `SupportZeroChNum` |
| `frmGetPreviewInfo` | `Type:0, Ch:0` | `Channels: [[nome, flag, flag, flag], …]` — **nomi reali dei canali** |
| `frmGetPlaybackInfo` | `Type:0, Ch:0` | `Channels: [[nome, flag], …]` |
| `frmNetDevCFG` | `Type:0, Ch:0` | `NetChannelList: [{IP, VideoPort, ProtocolType, Mac, Description, UserName}, …]` — **telecamera associata per canale** (IP vuoto = canale libero); `Protocols` (0=Onvif, 1=I8, 21=I8H, 22=Rtsp, 25=SLINK) |
| `frmUserOnline` | `Type:0, Ch:0` | `LoginUserInfoList: [{UserName, LoginTime, LoginIP, IsLocal}]` |
| `frmUserRights_V2` | `Type:0, Ch:0` | array di permessi per canale |
| `frmMotionDetPara` | `Type:0, Ch:<n>` | `MotionDetetion{EnableHandleMotion, MotionSensitive, MotionHandleType}`, `MotionScope` (griglia **18 righe × 22 colonne** di 0/1), `AlarmTime` (7 giorni × 8 fasce), `RelRecordChan`, `RelPreviewChan`, `RelSnapChan`, `PTZ` |
| `frmGetSmartInfo` | `Type:4` | `DiskInfo[]` (altri `Type` → errore) |
| `frmAlarmInPara` | `Type:0` | `AlarmInCount`, `AlarmOutCount` (Result -1 sul dispositivo di test) |
| `frmGetHDInfo` | `Type:0, Ch:0` | `HDInfoList: [{HDNo, SataHasDisk, Capacity, FreeSpace (MB), HdStatus (6 = in uso), HdRecordStatus}]`. ⚠ `HDNo` vale 0 anche sul secondo alloggiamento: numerare per posizione |
| `frmVideoPlanPara` | `Type:0, Ch:<1-based>` | `RecordMode` (0 nessuna, 1 programmata, 2 su allarme, 3 programmata+allarme), `RecordSched` (7 giorni **0 = lunedì** × 8 fasce `[hhIniz, mmIniz, hhFine, mmFine]`, `[0,0,0,0]` = fascia vuota), `PreRecordTime`, `RecordTime`. ⚠ **la risposta non ha il campo `Result`**, solo `Data` |
| `frmDevicePara` | `Type:0, Ch:0` | `DVRName`, `DVRID`, `DiskNum`, `SerialNumber`, `DVRType`, `ChanNum`, `HttpPort`, `HttpsPort`, `RTSPPort`, `AlarmInPortNum`, `AlarmOutPortNum`, `PtzType`, `SupportLocalRes[]`, `CurLocalRes` |
| `GetFactoryInfo` (senza prefisso `frm`) | `Type:0, Ch:1` | `SoftwareVersion`, `VersionDescription`, e se presenti `HardwareVersion`, `SnType`, `WebSite`, `Phone`, `Copyright` |
| `frmNetWorkCap` | `Type:0, Ch:0` | `NetInterfaceCap: [["LAN1", "eth0"], …]` — nome logico e **nome dell'interfaccia** da passare a `frmNetSetting_multi` |
| `frmNetSetting_multi` | `Type:0, Ch:-1, Data:{"NetworkCardIdx": "eth0"}` | `DVRIP`, `DVRIPMask`, `GatewayIpAddr`, `MACAddr`, `UseDhcp`, `AutoGetDnsAddr`, `DnsServer1IpAddr`, `DnsServer2IpAddr`, `HttpPortNo`, `HttpsPort`, `RtspPort`, `RtmpPort`, `DvrPort`, `wOnvifPort`, `Ex*Port`, `DefaultRoute`, `EnableUPNP`, `EnablePPPOE`, `PPPoEUser`, `PPPoEPassword`, `PPPoEIP`. ⚠ `NetworkCardIdx` deve essere il **nome** (`"eth0"`): con `0`, `"0"` o `"LAN1"` risponde `Result -1 "get local eth cfg fail !"` |
| `frmDeviceTimeCtrl` | `Type:0, Ch:1` | `Time: [anno, mese, giorno, ora, min, sec]` — ora corrente del dispositivo (`Type:1` **scrive** l'ora) |
| `frmNetNtpPara` | `Type:0, Ch:1` | `EnableNTP`, `NTPServer`, `TimeInterval` (ore), `TimeZoneType`, `EnableBias`, `TimeOffsetMinute` |
| `mGetParaNetNtp` | `{ch:0, type:0, param:{ip, username, pwd}, data:{}}` | stessi campi di `frmNetNtpPara` (endpoint alternativo della vecchia pagina `net_ntp.asp`, chiavi minuscole) |
| `frmGetTimeZoneCap` | `Type:0, Ch:1` | `TimeZone: [{TimeZoneType, TimeZoneDescribe}]` — 34 fusi, `TimeZoneType` 14 = UTC+00:00 |
| `frmDDSTPara` | `Type:0, Ch:1` | `EnableDST`, `DSTMode`, `DSTBias` (min), `BeginPoint`/`EndPoint` `{Month, WeekNo, WeekDate, Hour, Min}`, `BeginPointByTime`/`EndPointByTime` |
| `frmUserManage` | `Type:0, Ch:0` | `UserInfoList: [{UserName, Priority}]` — 0 amministratore, 1 predefinito, 2 operatore, 3 utente normale, 4 nessun permesso. Nessuna password. (`Type:1` modifica, `Type:2` **elimina**) |
| `frmNetDDNSPara` | `Type:0, Ch:0` | `EnableDDNS`, `HostIndex`, `ServerName`, `ServerPort`, `CheckIPIntervalTime`, `UserName`, `Password`, `DomainName`, `EmailAddress` — ⚠ **restituisce la password in chiaro**: non mostrarla né registrarla |
| `frmGetDDNSServiceAbility` | `Type:0, Ch:0` | `ServiceList: [{Index, Describe, ServerName, ServerPort, CheckIPIntervalTime}]` |
| `frmEmailSetting` | `Type:0, Ch:0` | `SenderAddress`, `Password` (in chiaro), `EnableSSL`, `SmtpServer`, `SmtpPort`, `RecvArray: [{RecvAddress}]`, `Attachment`, `EnableVerify`. Non esiste un flag "e-mail abilitata": si deduce da `SmtpServer` valorizzato |

Note:

- `ChanNum` è **25** sull'IPNVR116D (16 canali fisici più canali virtuali),
  ma solo i canali con `IP` valorizzato in `frmNetDevCFG` hanno una telecamera.
- `AlarmInPortNum` del **login** vale 29 sull'IPNVR116D, mentre `frmDevicePara`
  riporta 4 (il numero reale di morsetti): usare quello di `frmDevicePara`.
- La web UI scrive `/goform/frmXxx` e `Auth_Request` riscrive l'URL in
  `/digest/frmXxx` (`config.url.replace("goform","digest")` in `auth_request.js`).

**Non trovato**: nessun endpoint espone il *nome* del modello commerciale né il
numero di versione del bootloader; `GetFactoryInfo` sul dispositivo di test non
restituisce `HardwareVersion`, `SnType`, `WebSite`, `Phone` né `Copyright`
(la web UI li nasconde quando mancano). Non esiste un endpoint di **logout**
(`formLogoutCtrl` → 404 sia su `/goform/` sia su `/digest/`).

### Ricerca registrazioni (`frmFlashVideoQuery`) — verificata

Body (schema diverso dagli altri endpoint, chiavi minuscole):

```json
{"type": 0, "content": [1, 3], "date": [2026, 9, 21], "condition": 0, "trig_type": 32767, "data": {}}
```

- `content`: canali **1-based**, massimo 4 per richiesta (limite della web UI).
- `date`: `[anno, mese, giorno]` interi.
- `condition`: **0 = qualsiasi tipo** tra quelli in `trig_type`; 1 = tutti i tipi
  insieme (con la maschera completa non trova nulla).
- `trig_type`: maschera dei tipi (`0x1` continua, `0x2` movimento, `0x4` allarme,
  `0x8`…`0x4000` funzioni smart, `0x7FFF` tutto).

Risposta (chiave `result`, minuscola):

```json
{"result": 0, "data": {"search_result": [
  {"ch": 0, "inquiry_type": 32767, "data": [[1, 0, 17307, 32767], [3, 17307, 17325, 32767], …]}
]}}
```

- `ch` è **0-based**.
- ogni elemento di `data` è `[tipo, inizio, fine, maschera_richiesta]` con inizio e
  fine in **secondi dalla mezzanotte** (fine max 86399); `tipo` è la maschera del
  segmento (1 continua, 2 movimento, 3 continua+movimento).
- `[[0, 0, 0, 0]]` = nessuna registrazione quel giorno.

Dischi: `frmGetHDInfo` → `HDInfoList[{HDNo, SataHasDisk, Capacity, FreeSpace (MB),
HdStatus (6 = in uso), HdRecordStatus}]`. Piano di registrazione: `frmVideoPlanPara`
(`Ch` 1-based) → `RecordMode`, `RecordSched` (7 giorni × 8 fasce `[hh, mm, hh, mm]`).

### Riproduzione delle registrazioni via RTSP — verificata

Ricavata dalle stringhe del plugin web (`nprtspvideopluginv2.dll`, estratto con
`innoextract` dall'installer Inno Setup `rtspvideoplugin2.0.exe`) e verificata
con DESCRIBE/SETUP/PLAY e con LibVLC. Autenticazione **Basic** come il live.

| URL | Payload | Note |
|---|---|---|
| `rtsp://<ip>:554/recording?ch=<N>&stream=0&start=<T>&stop=<T>&rec_inquiry_type=32767` | `H264/90000` (PT 96) | **Usato dall'app**: H.264 puro, `a=range:npt=0-<durata>`, seek con `PLAY Range: npt=<s>-` |
| `rtsp://<ip>:554/recording_comb?ch=…&stream=…&start=…&stop=…&rec_inquiry_type=…[&playback_mode=…]` | `AntsComb/90000` (PT 110) | **Usato dall'app per x2/x4/x8**: stesso video, in un contenitore proprietario inviato senza limite di velocità (formato qui sotto) |
| `rtsp://<ip>:554/playback?ch=<N>&start=…&stop=…` | H264 + `pcmu/8000` | Range non interpretato (`npt=0-`); da approfondire per l'audio |
| `rtsp://<ip>:554/living_comb<NN><suffix>.264?MediaType=3` | `AntsComb/90000` (PT 110) + metadata | Live combinato usato dal client originale (RTSP su TCP interlacciato, LibVLC 2.0.3/LIVE555 incorporata). Stesso contenitore di `recording_comb`, audio compreso (record di tipo 8). **Verificato sulla telecamera** (`living_comb01.264?MediaType=3`, 27/11/2026): SETUP sulla traccia `ctype=video`, PLAY, video + audio G.711. **Sul registratore** lo stesso giorno DESCRIBE risponde 200 ma la connessione viene chiusa al SETUP, su più canali, con due client originali collegati: causa non chiarita |
| `rtsp://<ip>:554/audioback/ch_<NN>/type_g711u` | — | Audio di ritorno (backchannel), non testato |

- `ch` è **1-based**; `stream` 0 = principale, 1 = secondario. Il registratore
  conserva **entrambi**: con `stream=1` si riceve la registrazione a 640×360
  (circa 0,8 Mbit/s contro i 4-6 del principale, cadenza intorno a 15 fps).
- `start`/`stop`: **`yyyyMMddHHmmss`**, ora locale dell'NVR. Con questo formato
  l'NVR risponde `a=range:npt=0-<secondi>`; con altri formati (ISO 8601, epoch)
  accetta la DESCRIBE ma non calcola la durata.
- `rec_inquiry_type`: stessa maschera dei tipi della ricerca (`32767` = tutto).
- Il plugin manda anche `Range: clock=yyyyMMddTHHmmss.fffZ-` e `Require:
  onvif-replay` (replay ONVIF): non necessari con il path `recording`.
- `Scale:`, `Speed:` e `Rate-Control:` vengono **ignorati** sul path `recording`:
  il server invia sempre a tempo reale (misurato: 4 s di video in 4 s).
- `recording_comb` invece viene inviato **senza limitazione di banda** (misurati
  fino a 20 MB/s, cioè 20-45× il tempo reale del flusso principale): è così che il
  plugin ottiene x2/x4/x8, decodificando in locale il contenitore AntsComb.
  L'app fa lo stesso (`AntsCombDemuxer`, `FastPlaybackSession`): vedi il formato
  qui sotto. Il ritmo lo decide il client: se smette di leggere dal socket il TCP
  rallenta il registratore, che riprende senza errori (provato con pause di 4 s).
  Se il modello di URL configurato non è quello antsvision, l'app ripiega sulla
  vecchia "scansione rapida": riproduce 2 s e salta avanti.
- LibVLC: riconosce durata e dimensioni (1920×1080), il seek funziona, ma
  `player.Time` non avanza durante la riproduzione (il server non aggiorna il
  tempo): l'app stima la posizione localmente (offset seek + cronometro).
- Ogni riproduzione è **una sessione RTSP** (conta nel limite del dispositivo):
  l'app ne tiene una sola e la chiude con TEARDOWN allo Stop e al cambio vista.
  Passare da x1 a xN (o viceversa) chiude la sessione in corso e ne apre una
  sull'altro path, dallo stesso punto.
- **Riproduzioni contemporanee** (misurato il 27/11/2026 sull'IPNVR116D, mentre
  altri client erano collegati): 8 sessioni `recording_comb` insieme partono tutte
  e ricevono dati senza rallentare (flusso secondario, lettura al ritmo di una
  riproduzione); la **nona viene rifiutata chiudendo la connessione al SETUP**,
  senza un codice di errore RTSP. Due sessioni sullo stesso canale sono ammesse, e
  anche due sul flusso principale. Non è noto se il tetto di 8 sia per client o
  complessivo.

#### Contenitore AntsComb (payload RTP 110)

Ricavato osservando il flusso `recording_comb` di un IPNVR116D (firmware 1.2.2)
e verificato in due modi: l'H.264 estratto si decodifica senza errori (ffmpeg), e
l'intestazione di ogni record dà esattamente la lunghezza dei dati che seguono
(un minuto di registrazione consumato fino all'ultimo byte).

**Pacchetto RTP.** Header standard con il bit di estensione attivo (`0x90`), numero
di sequenza crescente, timestamp sempre 0. L'estensione ha profilo `0xC4DB` e
lunghezza 4 parole (16 byte di dati):

| Byte dell'estensione | Significato |
|---|---|
| 0 | `0x40` primo pacchetto di un fotogramma, `0x00` intermedio, `0x80` ultimo (coincide con il marker RTP). Un fotogramma che sta in un pacchetto ha solo `0x80` |
| 1-2 | osservati `01 04`, non interpretati |
| 3-15 | zero |

I pacchetti arrivano fino a 32.768 byte (ben oltre l'MTU: è un flusso solo TCP).

**Record.** Tolti header ed estensione, i payload messi in fila formano una sequenza
di record. Ogni record ha un'intestazione di 36 byte, **little-endian**:

| Offset | Dimensione | Campo |
|---|---|---|
| 0 | 4 | magic `00 00 01 AB`. Se vale 0, il record è un riempitivo di soli 36 byte (tipo 27), da saltare |
| 4 | 4 | tipo. Flusso principale (`stream=0`): `1` fotogramma chiave, `9` predetto. Flusso secondario (`stream=1`): `18` chiave, `19` predetto. `8` = **audio** (solo se la telecamera invia un flusso composito): 320 byte di G.711 µ-law 8 kHz mono per record (40 ms), numerazione propria, campo dei tempi a 8000 Hz, campi larghezza/altezza senza significato |
| 8 | 4 | numero progressivo del fotogramma |
| 12 | 4 | ora di registrazione: secondi dal 1970, **nell'ora locale del registratore** (non UTC) |
| 16 | 4 | microsecondi dentro il secondo |
| 20 | 4 | lunghezza dei dati che seguono |
| 24 | 2 + 2 | larghezza, altezza |
| 28 | 4 | osservato `8`, non interpretato |
| 32 | 4 | timestamp a 90 kHz (3600 per fotogramma a 25 fps) |

Seguono `lunghezza` byte di **H.264 Annex B** (start code `00 00 00 01`); il
fotogramma chiave porta SPS, PPS e SEI davanti alla slice. Profilo Baseline,
niente fotogrammi B. Il flusso comincia dal fotogramma chiave che precede l'ora
chiesta e, nelle prove, è proseguito per meno di un secondo oltre `stop`.

**Il PLAY va mandato senza `Range`.** Con `Range: npt=0.000-` il registratore invia
i primi 38 fotogrammi, poi ricomincia dal primo e li rimanda identici (stesso numero
progressivo): a schermo sarebbe un salto all'indietro di un secondo e mezzo a ogni
avvio. Senza `Range` il flusso parte una volta sola. L'app scarta comunque i
fotogrammi il cui numero progressivo non supera l'ultimo già consegnato.

Nei primi due secondi circa il registratore invia a poche volte il tempo reale, poi
sale a regime: a x4 e x8 la riproduzione raggiunge la velocità piena dopo quel tratto.

Non osservati (potrebbero esistere): record audio, altri tipi di record.

**La sessione va chiusa aspettando il registratore.** Su questo path il registratore
spinge dati alla massima velocità. Se dopo il `TEARDOWN` si chiude subito il socket,
con dati ancora in arrivo, la chiusura parte come RESET e il `TEARDOWN` può non essere
elaborato: la sessione resta contata fino al suo timeout (circa un minuto). Misurato:
16 sessioni aperte e chiuse così in 25 secondi, e il registratore ha continuato ad
accettare le nuove (DESCRIBE/SETUP/PLAY 200) **senza più inviare dati**, finché le
vecchie non sono scadute. Rimedio: dopo il `TEARDOWN` continuare a leggere, scartando,
finché il flusso si ferma (250 ms di silenzio), e solo allora chiudere. Con questo, 24
sessioni in fila non hanno dato problemi.

**Cadenza.** Il flusso principale è regolare (3600 tick per fotogramma). Il secondario
no: i passi osservati alternano 3600 e 7200 tick. Per riprodurlo correttamente serve
il timestamp di ogni fotogramma, non una cadenza fissa.

**Nota per chi usa LibVLC.** L'app impacchetta l'H.264 estratto in un MPEG-TS minimo
(`H264TsMuxer`: PAT, PMT, un PES per fotogramma con PTS preso dal timestamp a 90 kHz)
e lo dà a LibVLC come sorgente dell'applicazione (`libvlc_media_new_callbacks`) con
`:demux=ts`. Con l'H.264 «nudo» (`:demux=h264`) LibVLC funziona, ma deve inventare una
cadenza fissa e **non riporta il tempo di riproduzione**; con il TS il tempo è esatto,
ed è ciò che permette di tenere allineati più canali. Inoltre LibVLC regola il ritmo
di lettura, la pausa e la velocità **solo se viene fornita anche la funzione di
riposizionamento**: senza, tratta la sorgente come una diretta e legge tutto alla
massima velocità. Basta una funzione che accetti soltanto il salto sul punto in cui
si è già.

### Endpoint individuati ma non ancora verificati

Dai JS della web UI: `frmDeviceReboot`, `frmDeviceParaV2` (telecamere),
`frmPTZControl/Preset/Cruise/Track/Color`, `frmSaveData`/`frmModifyDevCfg`/`frmDoSearch` (gestione IPC,
**scrittura**), `frmNetIPCPortMapping`, `frmDecoderPara`, `frmEvideoDdns`,
`frmZeroPara`, `frmNetAlarmDev`, `frmNetWifi`, `frmNet3G`, `frmAutoReboot`,
`frmAlarmIn`/`frmAlarmOut`/`frmAlarmException`, `frmBitRate`, `frmHDFormat`,
`frmUserRights`, `goform/upldForm` (upload firmware).

Strumenti: `tools/nvr_api_probe.py` esegue login e le letture sopra, salvando il
dump JSON. Nell'app: Impostazioni → «Diagnostica NVR» produce lo stesso report
nella cartella dei log, e la vista **Dispositivo** (F4) mostra in sola lettura
dispositivo, dischi, canali, piani di registrazione, motion, rete/ora/utenti e
sessioni aperte — un login solo per visita, riusato dal pulsante «Aggiorna».

---

## 6. Standard vs proprietario — riepilogo

| Elemento | Natura |
|---|---|
| RTSP / RTP / SDP / interleaving | Standard IETF (RFC) |
| Tracce metadata, topic `MotionAlarm`, `CellMotionDetector`, SOAP analytics | Standard **ONVIF** (pubblico) |
| Path URL `ch{NN}.264`, `?ctype=app106`, `?MediaType=3`, `recording?…` | Convenzione firmware antsvision |
| Auth RTSP Basic con `realm="@"` | Scelta del firmware (lecita ma fuori standard comune) |
| Servizio ONVIF dell'NVR sulla porta 8082 invece della 80 | Scelta del firmware NVR |
| API `/digest/frm*` (JSON + Digest + header S/X/C-HASH) | Proprietaria antsvision, osservata dalla web UI |
| Contenitore `AntsComb` (`recording_comb`, `living_comb`) | Proprietario antsvision, ricavato osservando il flusso (§5b) |
| Protocolli fra NVR e telecamere (I8, I8H, SLINK) e collegamento cloud | Proprietari antsvision: **non usati** dall'app e non descritti qui |
| Sessioni HTTP che si accumulano senza logout | Quirk del firmware |
| Assenza di `State="false"` | Quirk del firmware |

In pratica: **il 90% è ONVIF/RTSP standard**; il restante è facilmente
descrivibile come sopra. È per questo che, una volta capita la mappa, un client
generico ci parla senza bisogno del software ufficiale.

---

## 7. Contribuire con altri dispositivi

Se usi Camelot View 101 (o ne studi il protocollo) con un NVR/telecamera diverso,
una scheda come questa aiuta altri utenti. Servono:

1. **Marca, modello, versione firmware**.
2. **Porte aperte** (es. `nmap` o un semplice test TCP su 80/554/8000/8081).
3. **Path RTSP** di main e substream, e l'**autenticazione** (Basic/Digest).
4. **SDP** della `DESCRIBE` di uno stream (rivela se c'è una traccia metadata e
   con quale `control`).
5. Se c'è ONVIF: output di `GetServices` e, per il motion, `GetRules`.
6. Eventuali **quirk** (come l'assenza di `State="false"` qui).

Vedi anche [COMPATIBILITA.md](../COMPATIBILITA.md) per i preset URL RTSP dei
principali produttori.

Strumento di diagnostica incluso: [`tools/test_motion_metadata.py`](../../tools/test_motion_metadata.py)
apre la traccia metadata di un canale e stampa gli eventi in tempo reale.

---

## 8. Note legali

- Tutto quanto sopra deriva da **osservazione del traffico** e da interrogazione
  di dispositivi sulla propria rete, ai fini di **interoperabilità** — attività
  tutelata in UE dalla Direttiva 2009/24/CE (art. 5-6).
- I marchi citati (Comelit, antsvision, ONVIF, e i produttori in
  COMPATIBILITA.md) appartengono ai rispettivi titolari; sono usati solo a scopo
  identificativo. Questo progetto non è affiliato né approvato da essi.
- **Non** ridistribuire file di firmware o altro materiale coperto da copyright
  del produttore.
