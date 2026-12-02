# Compatibilità dispositivi

Camelot View 101 visualizza qualunque telecamera o NVR che esponga stream **RTSP** (H.264, trasporto TCP). Gli URL vengono generati da due template configurabili (stream principale e substream) con questi placeholder:

| Placeholder | Significato |
|---|---|
| `{username}` / `{password}` | Credenziali (con URL-escaping automatico) |
| `{ip}` / `{port}` | Indirizzo e porta RTSP del dispositivo |
| `{channel}` | Numero canale 1-based senza padding (`1`, `2`, … `16`) |
| `{channel:D2}` | Numero canale a 2 cifre (`01`, `02`, … `16`) |

I preset qui sotto sono selezionabili dall'app (wizard di primo avvio e Impostazioni → Avanzate). Il **rilevamento automatico dei canali** via HTTP funziona solo con NVR Comelit/antsvision; per gli altri produttori il numero di canali va impostato a mano.

## Preset inclusi

| Produttore | Template main | Template sub | Porta | Note | Verifica |
|---|---|---|---|---|---|
| Comelit / antsvision (NVR) | `/ch{channel:D2}.264` | `/ch{channel:D2}_sub.264` | 554 | Default; testato su hardware reale (IPNVR116D) | ✅ Testato |
| Hikvision / HiLook / Annke (NVR) | `/Streaming/Channels/{channel}01` | `/Streaming/Channels/{channel}02` | 554 | RTSP da abilitare sul dispositivo. L'ID stream è `canale×100+1/2`: per canali 1-99 equivale alla concatenazione `{channel}01`/`{channel}02` | 📄 Doc ufficiale |
| Hikvision (telecamera) | `/Streaming/Channels/101` | `/Streaming/Channels/102` | 554 | Canale fisso 1 | 📄 Doc ufficiale |
| Dahua / Amcrest / Lorex (NVR) | `/cam/realmonitor?channel={channel}&subtype=0` | `…&subtype=1` | 554 | Alcuni Lorex montano firmware Hikvision: provare quel preset | 📄 Doc ufficiale |
| Dahua / Imou (telecamera) | `/cam/realmonitor?channel=1&subtype=0` | `…&subtype=1` | 554 | Imou: abilitare RTSP dall'app Imou Life; modelli a batteria non supportano RTSP | 📄 Doc ufficiale |
| Reolink (NVR) | `/Preview_{channel:D2}_main` | `/Preview_{channel:D2}_sub` | 554 | Evitare caratteri speciali nella password | 📄 Doc ufficiale |
| Reolink (telecamera) | `/Preview_01_main` | `/Preview_01_sub` | 554 | | 📄 Doc ufficiale |
| Uniview / UNV (NVR) | `/unicast/c{channel}/s0/live` | `/unicast/c{channel}/s1/live` | 554 | Alcuni modelli usano porta 9090 | 🌐 Community |
| Uniview / UNV (telecamera) | `/media/video1` | `/media/video2` | 554 | | 🌐 Community |
| TP-Link Tapo / VIGI (telecamera) | `/stream1` | `/stream2` | 554 | **Tapo: creare un "Camera Account"** dedicato nell'app (≠ account cloud TP-Link). VIGI: max 4 connessioni main / 3 sub | 📄 Doc ufficiale |
| TP-Link VIGI (NVR) | `/live/{channel}/1/avm` | `/live/{channel}/2/avm` | 554 | | 📄 Doc ufficiale |
| Foscam (telecamera) | `/videoMain` | `/videoSub` | **88** | ⚠️ Porta default 88, non 554 (alcuni modelli: 554). Modelli molto vecchi senza RTSP | 📄 Doc ufficiale |
| Axis (telecamera) | `/axis-media/media.amp` | `/axis-media/media.amp?resolution=640x480` | 554 | Il substream è parametrico (`resolution` o `streamprofile`, configurabile sul device) | 📄 Doc ufficiale |
| Vivotek (telecamera) | `/live.sdp` | `/live2.sdp` | 554 | Firmware recenti dopo factory reset: `live1s1.sdp` — verificare l'access name nella UI web | 🌐 Community |

Legenda: ✅ testato su hardware reale · 📄 documentazione ufficiale del produttore · 🌐 fonti community concordi

## Non supportati dal sistema a template

- **Ubiquiti UniFi Protect**: usa `rtsps://` con un token opaco per camera nel path (es. `rtsps://ip:7441/xyzabc…`), generato dall'interfaccia Protect e non derivabile da credenziali/canale. Servirebbe il supporto a URL liberi per-camera (possibile sviluppo futuro).
- **ONVIF generico**: ONVIF standardizza discovery e configurazione, **non** il path RTSP. Per una camera ONVIF di marca ignota: usare [ONVIF Device Manager](https://sourceforge.net/projects/onvifdm/) per scoprire l'URL RTSP reale, poi adattare il template manualmente nelle Impostazioni → Avanzate.

## Note sui limiti di connessione

Molti dispositivi accettano poche connessioni RTSP simultanee (tipicamente 3-5 per camera, di cui 1-2 sul main stream). Camelot View 101 apre **1 connessione main** (visualizzazione) **+ 1 sub** (motion detection, se attivo) per canale, invia sempre il TEARDOWN RTSP alla chiusura e impedisce istanze multiple proprio per non saturare gli slot. Se un dispositivo smette di rispondere dopo connessioni interrotte male (kill, crash), gli slot si liberano al timeout del firmware (in genere 1-2 minuti).

## Serie 100 Comelit: a chi serve questo programma

Il programma nasce per gli impianti Comelit della **serie 100**, quelli gestiti dal client
per PC *Comelit View 100* (ultima versione 2.0, maggio 2019), che secondo Comelit non è
garantito sui sistemi operativi successivi a Windows 7. Questi sono i 67 modelli che Comelit
elenca per quel client nella [pagina dei download](https://pro.comelitgroup.com/it-it/downloads/videosorveglianza/software-1)
(letta il 30/11/2026). In **grassetto** quelli su cui il programma è stato provato; sugli
altri ci si aspetta lo stesso comportamento, ma nessuno l'ha verificato.

| Tipo | Modelli |
|---|---|
| Registratori IP (21) | IPNVR104BPOE, IPNVR104DPOE, IPNVR104EPOE, IPNVR104FPOE, IPNVR108BPOE, IPNVR108DPOE, IPNVR108FPOE, IPNVR116B, IPNVR116C, **IPNVR116D**, IPNVR116DPOE, IPNVR116E, IPNVR125A, IPNVR125D, IPNVR128DSL, IPNVR136A, IPNVR136D, IPNVR136E, IPNVR164D, IPNVR164E, IPNVR164F |
| Registratori AHD (3) | AHDVR104A, AHDVR106A, AHDVR108A |
| Telecamere IP (36) | IPCAM101B, IPCAM101C, IPCAM102A, IPCAM102B, IPCAM102C, IPCAM102D, IPCAM122A, IPCAM152A, IPCAM153A, IPCAM161A, IPCAM161B, IPCAM161C, IPCAM162A, **IPCAM162B**, IPCAM162C, IPCAM1622A, IPCAM1622B, IPCAM1622C, IPCAM163A, IPCAM1638A, IPCAM164KA, IPCAM165A, IPCAM166B, IPCAM166C, IPCAM166D, IPCAM167A, **IPCAM168A**, IPCAM168B, IPCAM169A, IPCAM172A, IPCAM183A, IPCAM183B, IPCAM184KA, IPCAM1838A, IPCAM185A, IPCAM185B |
| Telecamere PTZ (7) | IPPTZ110IRA, IPPTZ120IRC, IPPTZ120IRD, IPPTZ120IRE, IPPTZ130IRA, IPPTZ130IRB, IPPTZ130IRC |

Non sono nell'elenco, e quindi sono i primi candidati a non funzionare, i registratori
IPNVR116A e IPNVR109A. I registratori AHD e le telecamere PTZ non sono mai stati provati:
il programma oggi non ha i comandi PTZ.

### Generazioni di firmware nella serie 100

La serie 100 non ha un firmware solo. Dall'[elenco dei firmware](https://pro.comelitgroup.com/it-it/downloads/videosorveglianza/firmware-1/serie-100)
pubblicato da Comelit risultano più generazioni; la lettera finale della sigla le segue. Per
capire quanto si somigliano abbiamo confrontato alcuni pacchetti (30/11/2026), cercandovi gli
indirizzi che il programma usa: quelli del video (RTSP) e quelli dell'interfaccia web del
registratore. È un confronto **sui file, senza gli apparecchi**: dice se l'interfaccia c'è, non
se si comporta allo stesso modo.

**Con un registratore conta il registratore**: il programma parla con lui, e il modello delle
telecamere collegate non cambia niente.

| Registratori | Cosa risulta | Cosa aspettarsi |
|---|---|---|
| **IPNVR116D** (1.2.2 del 28/09/2017) | provato sull'impianto | tutto |
| IPNVR125D | pacchetto identico a quello del 116D, byte per byte | tutto |
| Linea 1.2.2 / 1.3.3 (2017-2018): IPNVR104EPOE, 108DPOE, 116DPOE, 116E, 128DSL, 136D, 136E, 164D, 164E, 164F; AHDVR104A, 106A, 108A | confrontato il 116E (1.3.3): processore diverso, ma stesse pagine e 139 indirizzi dell'interfaccia web su 140, compresi tutti quelli usati dal programma; stessi indirizzi del video | tutto, da confermare su un apparecchio vero |
| Linea «4.0» (2015-2016): IPNVR104BPOE, 108BPOE, 116B, 116C, 125A | confrontato il 116C: stesso fabbricante e stessi indirizzi del video, ma l'interfaccia web risponde ad altri indirizzi (`/goform/…` invece di `/digest/…`) e 7 delle 18 chiamate usate dal programma mancano o hanno un altro nome | il video dal vivo sì; **registrazioni e pagina Dispositivo no**, finché qualcuno con uno di questi modelli non aiuta ad adattarle |

Per le telecamere collegate direttamente (senza passare dal registratore) contano l'indirizzo
del video e gli eventi di movimento:

| Telecamere | Cosa risulta | Cosa aspettarsi |
|---|---|---|
| **IPCAM162B**, **IPCAM168A** | provate sull'impianto | dal vivo, movimento, audio |
| Firmware 3.0 del 07/09/2017: IPCAM102B, 102C, 162A, 1622A, 1622B, 167A, 167B (per 102B, 162A, 1622A, 167A, 168A solo i numeri di serie recenti) | stessa versione e dimensione dei pacchetti di 162B e 168A, che fra loro sono identici | come le provate |
| Firmware 4.0 del 2019: IPCAM102D, 122A, 162C, 1622C, 168B, 172A, 164KA, 184KA | confrontato il 162C: piattaforma più recente con un'interfaccia web rifatta; l'indirizzo del video ha la stessa forma, gli eventi di movimento non li abbiamo trovati (ma la ricerca potrebbe non aver aperto tutto il pacchetto) | dal vivo probabile, movimento ignoto |
| Firmware precedenti (1.2 e 1.1 del 2016, 3.0 del 01/2017) e PTZ | non confrontati | ignoto |

Per i modelli dell'elenco di Comelit View 100 che qui non compaiono, Comelit non pubblica un
firmware.

Le serie Comelit per cui esiste un software aggiornato (Next, Advance, Smart) e le serie
Easy e 700, che hanno client diversi, sono fuori dallo scopo del progetto: da lì può
arrivare al massimo il video dal vivo, con il preset giusto.

Il programma non può sapere a quale modello è collegato: i dispositivi non lo dichiarano, e lo
stesso firmware sta in apparecchi venduti con sigle diverse. Legge però la versione del
firmware e, nella prova di connessione e nella pagina Dispositivo, dice se è quella provata
(1.2.2), una della stessa linea (1.2.x, 1.3.x) o una mai vista.

Se hai uno di questi modelli, il rapporto di «Diagnostica NVR» (Impostazioni) è il modo più
rapido per dire se funziona, insieme alla sigla letta sull'etichetta: riporta versione del
firmware e giudizio di compatibilità; controlla che non contenga dati che non vuoi pubblicare (numero
di serie, indirizzi) prima di allegarlo a una segnalazione.

## Approfondimento tecnico

Per il funzionamento dettagliato del protocollo (RTSP, traccia metadata ONVIF per
il motion detection, configurazione zone via SOAP, quirk del firmware) vedi
[docs/PROTOCOLLO.md](docs/PROTOCOLLO.md).

## Contribuire

Se verifichi il funzionamento con un dispositivo non in lista (o trovi un errore), apri una issue indicando: produttore, modello, firmware, template usati e porta. Per i dispositivi con traccia metadata ONVIF, lo schema di una scheda di compatibilità è in fondo a [docs/PROTOCOLLO.md](docs/PROTOCOLLO.md).
