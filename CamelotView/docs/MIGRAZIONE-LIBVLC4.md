# Migrazione da LibVLC 3 / LibVLCSharp 3 a LibVLC 4 / LibVLCSharp 4

Nota di lavoro del 30/11/2026: la migrazione **non si fa adesso** (LibVLC 4 è ancora in
anteprima). Serve a sapere cosa cambierà e a isolare già oggi i punti giusti del codice.

**Stato della preparazione (30/11/2026).** Delle proposte del §5 sono fatte:

- §5.3, §5.4, §5.6 — `Services/VlcEngine.cs` è l'unico file che crea istanze e media, nomina le
  opzioni, legge tempo, contatori e tracce. Il giorno della migrazione le righe 4-8, 14-15,
  18-19 e 21 della tabella del §2 si correggono lì.
- §5.1, in forma ridotta — tutti gli arresti passano da `VlcEngine.StopAndWait(player)`, che
  ferma e ritorna a sessione chiusa, e dal thread dell'interfaccia fa eseguire lo Stop nativo a
  un altro thread. I comandi di `PlaybackService` restano sincroni: con lo stop asincrono della
  4 quel metodo dovrà aspettare l'evento `Stopped` con un limite di tempo (riga 10), e va
  riprovato che l'attesa dal thread dell'interfaccia non si blocchi (§4.3).
- §5.7 — il programma di prova senza interfaccia e gli script delle misure sono conservati
  fuori dal repository, con i valori di riferimento presi su LibVLC 3.0.24.

Restano da fare, perché toccano il comportamento e l'interfaccia e non servono finché si resta
sulla 3: §5.2 (stato e fine del flusso come concetti nostri, compreso lo spostamento di
`SetRate` fuori dal gestore di `Playing`) e §5.5 (un controllo nostro attorno a `VideoView`).

**Come è stata fatta.** Lettura dei sorgenti, nessuna esecuzione: né LibVLC 4 né LibVLCSharp 4
sono stati installati o provati. Ogni affermazione è marcata:

- **[V]** verificato leggendo la fonte indicata (sorgente o documento ufficiale);
- **[D]** dedotto da ciò che è stato letto, non scritto esplicitamente in una fonte;
- **[N]** non verificato.

Versioni lette: LibVLCSharp ramo `master` (ultimo commit del 03/11/2026) e ramo `3.x`; VLC ramo
`master` (ultimo commit del 30/11/2026) e ramo `3.0.x`. I siti `code.videolan.org` e
`forum.videolan.org` rifiutano le letture automatiche (protezione anti-bot): i sorgenti sono
stati letti dagli specchi ufficiali su GitHub, gli elenchi delle segnalazioni dall'API pubblica
di GitLab (senza i commenti, che richiedono l'accesso).

## Fonti

| Sigla | Fonte |
|---|---|
| LVS-MP | `src/LibVLCSharp/MediaPlayer.cs`, master — https://github.com/videolan/libvlcsharp/blob/master/src/LibVLCSharp/MediaPlayer.cs |
| LVS-M | `src/LibVLCSharp/Media.cs`, master — https://github.com/videolan/libvlcsharp/blob/master/src/LibVLCSharp/Media.cs |
| LVS-MI | `src/LibVLCSharp/MediaInput.cs`, master — https://github.com/videolan/libvlcsharp/blob/master/src/LibVLCSharp/MediaInput.cs |
| LVS-EV | `src/LibVLCSharp/Events/MediaPlayerEventManager.cs` e `MediaPlayerCallbacks.cs`, master — https://github.com/videolan/libvlcsharp/tree/master/src/LibVLCSharp/Events |
| LVS-ST | `src/LibVLCSharp/Structures/MediaStats.cs`, `MediaTrack.cs`, `OutputCallbacks.cs`, master — https://github.com/videolan/libvlcsharp/tree/master/src/LibVLCSharp/Structures |
| LVS-CFG | `src/LibVLCSharp/MediaConfiguration.cs`, master — https://github.com/videolan/libvlcsharp/blob/master/src/LibVLCSharp/MediaConfiguration.cs |
| LVS-L | `src/LibVLCSharp/LibVLC.cs`, master — https://github.com/videolan/libvlcsharp/blob/master/src/LibVLCSharp/LibVLC.cs |
| LVS-WPF | `src/LibVLCSharp.WPF/VideoView.cs`, `ForegroundWindow.cs`, `README.md`, master — https://github.com/videolan/libvlcsharp/tree/master/src/LibVLCSharp.WPF |
| LVS-D3D | `samples/LibVLCSharp.CustomRendering.Direct3D11/Program.cs`, master — https://github.com/videolan/libvlcsharp/blob/master/samples/LibVLCSharp.CustomRendering.Direct3D11/Program.cs |
| LVS-DOC | `docs/libvlc_preview.md`, `versioning.md`, `best_practices.md`, `async_support.md`, master — https://github.com/videolan/libvlcsharp/tree/master/docs |
| LVS-3 | Gli stessi file sul ramo `3.x` (`src/LibVLCSharp/Shared/…`) e `NEWS` — https://github.com/videolan/libvlcsharp/tree/3.x |
| VLC-MIG | `doc/libvlc/CHANGES-v3-to-v4.md` (guida ufficiale 3 → 4) — https://github.com/videolan/vlc/blob/master/doc/libvlc/CHANGES-v3-to-v4.md |
| VLC-H | `include/vlc/libvlc_media_player.h`, `libvlc_media.h`, master — https://github.com/videolan/vlc/tree/master/include/vlc |
| VLC-LIB | `lib/media_player.c`, `lib/media.c`, `lib/video.c`, master e 3.0.x — https://github.com/videolan/vlc/tree/master/lib |
| VLC-PL | `include/vlc_player.h`, master — https://github.com/videolan/vlc/blob/master/include/vlc_player.h |
| VLC-MOD | Moduli, master: `src/libvlc-module.c`, `modules/access/live555.cpp`, `modules/access/imem-access.c`, `modules/codec/avcodec/avcodec.c`, `modules/stream_filter/prefetch.c`, `modules/stream_out/standard.c`, `modules/video_chroma/d3d11_fmt.cpp`, `src/input/input.c` — https://github.com/videolan/vlc |
| VLC-SMP | `doc/libvlc/d3d11_player.cpp`, `d3d9_player.c` (esempi ufficiali) — https://github.com/videolan/vlc/tree/master/doc/libvlc |
| VLC-NEWS | `NEWS`, master — https://github.com/videolan/vlc/blob/master/NEWS |
| MS-D3DI | «WPF and Direct3D9 interop» — https://learn.microsoft.com/dotnet/desktop/wpf/advanced/wpf-and-direct3d9-interoperation |
| FEED | Indici dei pacchetti: nuget.org e https://f.feedz.io/videolan/preview/nuget/index.json |

---

## 1. Stato di rilascio e pacchetti

- **LibVLC 4 non è rilasciata.** [V] Il `NEWS` di VLC ha ancora l'intestazione «Changes between
  3.0.x and 4.0.0-dev»; nel repository esistono solo le etichette `4.0-dev` e `4.0.0-dev`.
  L'ultima stabile è la 3.0.24. (VLC-NEWS)
- **LibVLCSharp 4 non è rilasciata.** [V] `docs/versioning.md`: «LibVLC 4.x is the current
  nightly engine version. LibVLCSharp 4 support is underway». `docs/libvlc_preview.md`: «It is
  advised NOT TO use these builds in production». Su nuget.org l'ultima versione è la 3.10.2
  (LibVLCSharp, LibVLCSharp.WPF) e la 3.0.24 (VideoLAN.LibVLC.Windows). (LVS-DOC, FEED)
- **Pacchetti di anteprima.** [V] Stessi nomi dei pacchetti stabili, su un feed separato:
  `https://f.feedz.io/videolan/preview/nuget/index.json`.
  - `LibVLCSharp` e `LibVLCSharp.WPF`: `4.0.0-alpha-AAAAMMGG-NNNNN` (l'ultima vista:
    `4.0.0-alpha-20261104-10492`). `LibVLCSharp.WPF` ha come destinazioni `net461`,
    `netcoreapp3.1`, `net6.0-windows`: utilizzabile da `net10.0-windows`.
  - `VideoLAN.LibVLC.Windows`: `4.0.0-alpha-AAAAMMGG` (l'ultima vista: `4.0.0-alpha-20261110`).
- **Le due anteprime vanno prese della stessa epoca.** [D] L'API nativa di LibVLC 4 cambia
  ancora: il sistema di eventi (`libvlc_event_manager_t`) è stato tolto dal ramo principale di
  VLC a fine giugno 2026 e LibVLCSharp `master` chiama già la nuova
  `libvlc_media_player_new(istanza, callback, opaco)`. Un LibVLCSharp alpha recente con una
  notturna di LibVLC precedente a quella data non può funzionare. L'esempio Direct3D 11 nel
  repository di LibVLCSharp cita ancora `VideoLAN.LibVLC.Windows 4.0.0-alpha-20240819`: è un
  riferimento rimasto indietro. (VLC-MIG, LVS-MP, LVS-D3D)
- **Politica delle versioni.** [V] LibVLCSharp N funziona solo con LibVLC N; quando uscirà la 4
  i due rami verranno mantenuti insieme, con lo stesso nome di pacchetto. (LVS-DOC)
- **Esiste un pacchetto non ufficiale** `LibVLC4Sharp.WPF` su nuget.org (autore terzo, licenza
  MIT, descrizione: «WPF VideoView for LibVLC 4.x using libvlc_video_set_output_callbacks +
  D3DImage»). [V] solo l'esistenza e la descrizione; [N] qualità e funzionamento. Può servire
  come lettura per il secondo tempo (§3), non come dipendenza.

**Aggiornamento in corso a 3.10.2 / 3.0.24.** [V] Il `NEWS` del ramo `3.x` non riporta
cambiamenti incompatibili per WPF fra 3.8.5 e 3.10.2 (l'unico «BREAKING» riguarda UWP e WinUI).
Attenzione a non leggere il `NEWS` del ramo `master`: sotto il titolo «3.10.0» elenca i
cambiamenti incompatibili della 4 (eventi rimossi, tempi in microsecondi), che nel ramo `3.x`
non ci sono.

---

## 2. Cosa cambia, uso per uso

Tre cambiamenti attraversano tutto (VLC-MIG §1):

1. **Spazio dei nomi**: `LibVLCSharp.Shared` diventa `LibVLCSharp`. [V] (LVS-DOC)
2. **Tempi in microsecondi** ovunque (prima millisecondi). [V] (VLC-MIG §5, LVS-MP)
3. **Stop asincrono** e nuovo modello di stati: spariscono `EndReached`, `VLCState.Ended` e
   `VLCState.Buffering`. [V] (VLC-MIG §2.3 e §3, LVS-EV, LVS-M)

### Tabella: uso nel nostro codice → cosa cambia in 4 → fonte

| # | Uso nel nostro codice | Cosa cambia in 4 | Fonte |
|---|---|---|---|
| 1 | `using LibVLCSharp.Shared;` in tutti i servizi; `LibVLCSharp.Shared.Core.Initialize()` in `App.OnStartup`, `CameraService.Initialize`, `PlaybackService.CreateLibVlc`, `ClipExportService.EnsureInitialized`; alias `VlcMediaPlayer = LibVLCSharp.Shared.MediaPlayer` in `CameraPanel.xaml.cs` | Lo spazio dei nomi è `LibVLCSharp`. `Core.Initialize(string? percorso = null)` resta, e lancia `VLCException` se le versioni maggiori di LibVLC e LibVLCSharp non coincidono. **[V]** | LVS-DOC, `Core/Core.Desktop.cs` |
| 2 | `new LibVLC(string[] opzioni)` (4 punti: `CameraService.Initialize`, `PlaybackService.CreateLibVlc` — usato anche da `MultiPlaybackService` —, `ClipExportService.EnsureInitialized`, costruttore di `FrameCaptureService`) | Stessa firma. Sparisce il costruttore a tre argomenti (non lo usiamo). `libvlc_new` fallisce con un'opzione sconosciuta: vedi riga 3. **[V]** | LVS-L |
| 3 | Opzioni globali: `--rtsp-tcp`, `--network-caching`, `--rtsp-frame-buffer-size`, `--quiet`, `--avcodec-threads`, `--no-audio`, `--no-video-title-show`, `--vout=dummy`, `--aout=dummy` | Esistono tutte ancora nei sorgenti di VLC `master`. **[V]** per i nomi; **[N]** che i moduli (in particolare live555 per RTSP) siano compilati nelle notturne per Windows. Novità: `--hw-dec` (booleano) e `--dec-dev`; `--stats-min-report-interval` (250 ms di serie). In libvlc 4 le scritte a video (OSD) sono spente di serie. | VLC-MOD, VLC-NEWS |
| 4 | `new Media(_libVLC, new Uri(url))` (`CameraService.StartStreamInternal`, `ProbeResolutionAsync`, `PlaybackService.StartNormal`, `ClipExportService.Start`, `FrameCapturePlayer`) | **Non compila**: il primo argomento `LibVLC` è stato tolto. Diventa `new Media(new Uri(url), opzioni…)`. **[V]** | LVS-M righe 168-227 |
| 5 | `new Media(_libVLC, session.Input, ":demux=ts", …)` (`PlaybackService.StartFast`, `ClipExportService.Start`) | **Non compila**: diventa `new Media(MediaInput input, params string[] opzioni)`. **[V]** | LVS-M riga 224 |
| 6 | `media.AddOption(":rtsp-tcp")`, `":no-audio"`, `":demux=ts"`, `":network-caching=300"`, `":file-caching=300"`, `":prefetch-buffer-size=256"`, `":sout=…"` | `AddOption(string)` invariato; le opzioni esistono ancora. **[V]** | LVS-M, VLC-MOD |
| 7 | `media.AddOption(":avcodec-hw=none")` (`CameraService.StartStreamInternal`, `FrameCapturePlayer`) | **Compila ma non fa più nulla**: `avcodec-hw` è dichiarata obsoleta («removed since 4.0.0») e viene ignorata. La decodifica via processore si chiede con `hw-dec` (`:no-hw-dec`) o `dec-dev` (`:dec-dev=none`). **[V]** l'obsolescenza e l'esistenza delle nuove opzioni; **[D]** che funzionino come opzione del singolo media (l'ingresso legge `hw-dec` con `var_InheritBool`). Anche `MediaPlayer.EnableHardwareDecoding` di LibVLCSharp `master` produce ancora `:avcodec-hw=…`: su LibVLC 4 è quindi inefficace **[D]**. | `avcodec.c` riga 127, `libvlc-module.c`, `src/input/input.c`, LVS-CFG |
| 8 | `":prefetch-read-size=32768"` (`PlaybackService.StartFast`) | Obsoleta dalla 4.0.0: ignorata. `prefetch-buffer-size` resta (16 MB di serie). **[V]** | `prefetch.c` righe 552-555 |
| 9 | `new MediaPlayer(_libVLC)`; `player.Media = media; player.Play()`; `player.Play(media)`; `player.Media = null` | Compilano. Differenze: (a) il *getter* `Media` restituisce ogni volta un oggetto nuovo che va rilasciato (noi usiamo solo il *setter*); (b) `set_media` «apre il media senza avviarlo» ed è sincrono solo a player fermo: se il player sta ancora fermandosi, il cambio avviene dopo. **[V]** | LVS-MP righe 743-818, VLC-H righe 694-726, VLC-PL |
| 10 | `player.Stop()` sincrono (`CameraService.StopPlayer`, `StopAll`, `ScheduleReconnect`, `ProbeResolutionAsync`; `PlaybackService.StopSessions`; `ClipExportService.StopPlayer`; `FrameCapturePlayer.Dispose`) | **Compila ma cambia significato.** `Stop()` restituisce `bool` e chiama `libvlc_media_player_stop_async`: ritorna subito, la sessione si chiude dopo. Per sapere quando è finita: `Task<bool> StopAsync()`, che aspetta l'evento `Stopped`. **Trappola letta nel sorgente**: `StopAsync` ignora il valore di ritorno di `Stop()`; se il player era già fermo (stop «a vuoto», ritorno -1) l'evento non arriva e il `Task` non si completa mai. La documentazione di LibVLCSharp cita proprio i flussi RTSP come caso in cui usare `StopAsync`. **[V]** | LVS-MP righe 900-929, VLC-H righe 787-798, VLC-MIG §3 e §7.7, LVS-DOC `async_support.md` |
| 11 | Eventi `Playing`, `Paused`, `Stopped`, `EncounteredError` | Esistono ancora, stessa firma. Internamente arrivano tutti da un'unica notifica di cambio stato. Nuovo evento `Stopping`. **[V]** | LVS-EV |
| 12 | Evento `EndReached` (`CameraService.CreatePlayer` → riconnessione; `PlaybackService.EnsureInitialized`; `ClipExportService.EnsureInitialized` → `Completed`) | **Non compila: rimosso.** A fine flusso il player passa da `Stopping` a `Stopped`, come per uno stop chiesto da noi. La libreria nativa comunica il motivo (`error` / `eos` / `user`) con `on_media_stopping`, ma LibVLCSharp `master` **non lo espone** (campo lasciato a NULL: «not bridged»). Quindi: «fine da sola» = `Stopped` che non abbiamo chiesto noi. **[V]** | LVS-MP (elenco degli eventi, righe 3350-3647), LVS-EV (`MediaPlayerCallbacks.cs` riga 102), VLC-H righe 208-265 |
| 13 | `VLCState.Buffering`, `VLCState.Ended` (`PlaybackService.IsActive`, `HasEnded`); `VLCState.NothingSpecial`, `Stopped`, `Paused`, `Playing`, `Opening`, `Error` | **Non compila** per `Buffering` ed `Ended`: rimossi. Restano `NothingSpecial`, `Opening`, `Playing`, `Paused`, `Stopped`, `Stopping` (nuovo), `Error`. I valori numerici sono cambiati. Dopo la fine del flusso lo stato è `Stopped` **[D]**. | LVS-M righe 824-860, VLC-MIG §2.3 |
| 14 | `long ms = _player.Time` (`PlaybackService.PositionSeconds`) | **Compila e sbaglia di un fattore 1000**: `Time` ora è in microsecondi. **[V]** | LVS-MP righe 1007-1011, VLC-MIG §5 |
| 15 | `_player.Time = …` (`PlaybackService.SeekCore`) | **Non compila**: `Time` è di sola lettura. Si usa `SetTime(long microsecondi, bool fast = false)` oppure `SeekTo(TimeSpan, bool fast = false)`. Anche `Position` è diventata `double` di sola lettura con `SetPosition`. **[V]** | LVS-MP righe 997-1036 |
| 16 | `_player.SetRate(rate)` (`PlaybackService`), `Rate` | Stesso nome; restituisce `bool` invece di `int` (non usiamo il valore). **[V]** Vedi §4.7 per la chiamata fatta dentro l'evento `Playing`. | LVS-MP riga 1110 |
| 17 | `SetPause(bool)`, `Pause()`, `IsPlaying`, `CanPause`, `State` | Invariati. **[V]** | LVS-MP |
| 18 | `player.AudioTrackDescription.Any(d => d.Id >= 0)` (`CameraService.HasAudioTrack`) | **Non compila**: `AudioTrackDescription`, `AudioTrack`, `AudioTrackCount`, `SetAudioTrack` e gli equivalenti video e sottotitoli sono rimossi. Nuova API: `MediaTrackList? Tracks(TrackType)`, `SelectedTrack(TrackType)`, `Select(MediaTrack)`, `Unselect(TrackType)`. `MediaTrackList` è `IDisposable`, enumerabile, con `Count`. L'identificativo della traccia è una stringa. **[V]** | LVS-MP righe 2024-2185, LVS-ST |
| 19 | `media.Tracks.FirstOrDefault(t => t.TrackType == TrackType.Video)` e `videoTrack.Data.Video.Width` (`CameraService.ProbeResolutionAsync`) | **Non compila**: `Media.Tracks` (vettore di strutture) diventa `Media.TrackList(TrackType)`, che restituisce `MediaTrackList?`; `MediaTrack` è una classe da rilasciare. `Data.Video.Width/Height` restano. **[V]** | LVS-M riga 513, LVS-ST |
| 20 | `probePlayer.Size(0, ref w, ref h)` | Stessa firma. Cambia la sorgente del dato: non più l'uscita video ma la **traccia video selezionata**; il primo argomento è ignorato. **[V]** Il momento in cui diventa disponibile può cambiare **[N]**. | LVS-MP riga 1627, `lib/video.c` righe 159-177 |
| 21 | `media.Statistics` → `DisplayedPictures`, `LostPictures`, `DemuxCorrupted`, `DemuxDiscontinuity`, `DemuxReadBytes` (`CameraService.GetStreamCounters`) | La proprietà resta; i campi interi diventano **`ulong`** (la costruzione di `StreamCounters` con `int` non compila senza conversione). Aggiunto `LatePictures`; tolti `SentPackets`, `SentBytes`, `SendBitrate`. **[V]** | LVS-ST, VLC-H `libvlc_media.h` righe 101-125 |
| 22 | `player.TakeSnapshot(0, percorso, 0, 0)` (`CameraService`, `PlaybackService`) | Stessa firma. Aggiunto `TakeSnapshotAsync`, che aspetta l'evento `SnapshotTaken`. Il commento di LibVLCSharp dice che la funzione sincrona «ritorna subito»: il controllo `File.Exists` fatto subito dopo in `CameraPanel.Snapshot_Click` va riprovato. **[V]** la firma, **[N]** il comportamento. | LVS-MP righe 1746-1792 |
| 23 | Sottoclasse di `MediaInput` (`FastPlaybackSession.QueueInput`): `Open(out ulong)`, `Read(IntPtr, uint)`, `Seek(ulong)`, `Close()`, `CanSeek = true` | Classe e firme **identiche** (cambia solo lo spazio dei nomi). Sotto, `libvlc_media_new_callbacks` prende una struttura al posto di quattro puntatori: se ne occupa LibVLCSharp. **[V]** | LVS-MI, LVS-M righe 270-278 e 673-753, VLC-MIG §4.5 |
| 24 | `SetVideoFormat("BGRA", l, a, passo)` e `SetVideoCallbacks(Lock, null, Display)` (`FrameCapturePlayer`) | Firme e delegati identici; le funzioni native esistono ancora e non sono deprecate. In 4 `libvlc_video_set_callbacks` forza `dec-dev=none`, `vout=vmem`, `window=dummy` (in 3 forzava `avcodec-hw=none`): il nostro `:avcodec-hw=none` è già oggi ridondante. **[V]** | LVS-MP righe 1543-1572 e 2886-2913, `lib/media_player.c` (3.0.x riga 1103, master riga 1164) |
| 25 | `:sout=#std{access=file,mux=mp4,dst=…}` (`ClipExportService.Start`) | Il modulo `standard` (alias `std`) e le sue opzioni `access`, `mux`, `dst` esistono; esiste il muxer mp4. **[V]** l'esistenza; **[N]** che la catena si comporti allo stesso modo (chiusura del file, scrittura dell'indice `moov`). | `modules/stream_out/standard.c`, `modules/mux/mp4/mp4.c` |
| 26 | `<vlc:VideoView>` in `CameraPanel.xaml` (con contenuto sovrapposto) e in `RecordingsView.xaml` (5 istanze); `VideoView.MediaPlayer = …`; `LibVLCSharp.WPF.VideoView[]` | **Invariato.** `VideoView.cs` e `ForegroundWindow.cs` di `master` sono uguali a quelli di `3.x` tranne la riga `using`. Stesso spazio dei nomi XAML, stesso meccanismo (HWND + finestra trasparente sovrapposta). **[V]** per confronto dei file; **[N]** il funzionamento in esecuzione. | LVS-WPF |
| 27 | `player.Dispose()`, `media.Dispose()`, `libVLC.Dispose()` | Invariati. La distruzione nativa del player chiama `vlc_player_Delete` dopo aver tolto gli ascoltatori. **[V]** Che il TEARDOWN RTSP parta sempre anche con `Dispose` senza attesa dello `Stopped` è **[N]**. | `lib/media_player.c` righe 916-940 |

---

## 3. Uscita video

### 3.1 `VideoView` con HWND esiste ancora: la migrazione in due tempi è possibile

[V] Il pacchetto `LibVLCSharp.WPF` della 4 contiene lo stesso `VideoView` della 3 (stesso file,
stessa finestra sovrapposta per il problema dell'*airspace*, stesso `README`). `MediaPlayer.Hwnd`
esiste; `libvlc_media_player_set_hwnd` esiste. (LVS-WPF, LVS-MP riga 985, VLC-H riga 1574)

Quindi:

- **Primo tempo**: si cambia solo l'API (§2), i `VideoView` restano come sono. Resta valido tutto
  ciò che oggi ruota attorno alla finestra sovrapposta: il ciclo su `OwnedWindows` in
  `MainWindow.Window_Closing`, lo sgancio in `CameraPanel.Detach`, l'eccezione Win32 1400
  ignorata in chiusura (`App.xaml.cs`).
- **Secondo tempo**: si sostituisce l'uscita video con `SetOutputCallbacks`.

Una differenza da tenere presente già nel primo tempo: [V] in LibVLC 3 `set_hwnd` azzerava
`vout` e `avcodec-hw` sul player (`lib/media_player.c` 3.0.x, righe 1222-1223). **È il motivo
per cui oggi `--vout=…` e `--avcodec-hw=dxva2` globali risultano ignorati.** In `master`
`set_hwnd` imposta solo `window`: [D] in 4 un `--vout` globale dovrebbe avere effetto anche con
`VideoView`.

[D] Nel primo tempo non c'è da aspettarsi un risparmio di memoria: con l'HWND ogni player crea
ancora il proprio dispositivo di decodifica («internal decoder device» in `d3d11_fmt.cpp`).

### 3.2 Come funziona `SetOutputCallbacks` con Direct3D 11

[V] Firma in LibVLCSharp (LVS-MP riga 2269):

```
bool SetOutputCallbacks(VideoEngine engine, OutputSetup? outputSetup, OutputCleanup? outputCleanup,
    SetWindow? setWindow, UpdateOutput updateOutput, Swap swap, MakeCurrent makeCurrent,
    GetProcAddress? getProcAddress, FrameMetadata? metadata, OutputSelectPlane? selectPlane)
```

Motori disponibili (`VideoEngine`): `Disable`, `OpenGL`, `OpenGLES2`, `D3D11`, `D3D9`, `Anw`
(Android). Con `D3D11`
la libreria imposta `vout=d3d11drawable`, `dec-dev=d3d11`, `window=wextern`; con `D3D9` imposta
`vout=direct3d9`, `dec-dev=d3d9`. (VLC-LIB `lib/media_player.c` righe 1218-1278)

Sequenza delle chiamate [V] (VLC-H righe 1023-1417, LVS-D3D, VLC-SMP):

1. **`OutputSetup`**: l'applicazione consegna a VLC un `ID3D11DeviceContext*` (e, se vuole, un
   mutex). Il dispositivo lo crea l'applicazione, con `D3D11_CREATE_DEVICE_VIDEO_SUPPORT`
   (serve alla decodifica hardware) e con la protezione multithread attiva. VLC usa **quel**
   dispositivo sia per decodificare sia per disegnare.
2. **`SetWindow`**: VLC consegna all'applicazione le funzioni da chiamare quando cambia la
   dimensione dell'area (`OutputResize`) e per il mouse.
3. **`UpdateOutput`**: VLC comunica larghezza e altezza del disegno; l'applicazione crea la
   texture di destinazione e risponde con il formato DXGI e lo spazio colore.
4. **`MakeCurrent(true)`** → (**`SelectPlane`** per ogni piano) → VLC disegna →
   **`MakeCurrent(false)`** → **`Swap`**: il fotogramma è pronto.
5. **`OutputCleanup`**: rilascio. `OutputSetup` e `OutputCleanup` possono essere chiamate più
   volte per riproduzione.

Avvertenza della documentazione nativa: «VLC will perform video rendering in its own thread and
at its own rate, You need to provide your own synchronisation mechanism».

Negli esempi ufficiali (C++ e C#) i dispositivi sono **due**: uno dell'applicazione (con la
catena di scambio della finestra) e uno dato a VLC; la texture è creata dal primo con
`D3D11_RESOURCE_MISC_SHARED | D3D11_RESOURCE_MISC_SHARED_NTHANDLE` e aperta dal secondo con
`OpenSharedResource1`. [V]

### 3.3 Cosa serve per portarlo in WPF

WPF non disegna Direct3D 11: l'unico ponte verso una superficie Direct3D è `D3DImage`, che
accetta una `IDirect3DSurface9`. Requisiti di `D3DImage` [V] (MS-D3DI):

- dispositivo creato con `Direct3DCreate9Ex`, flag `D3DCREATE_MULTITHREADED` e
  `D3DCREATE_FPU_PRESERVE`, una finestra fittizia come HWND;
- superficie di tipo destinazione di disegno, formato `A8R8G8B8` o `X8R8G8B8`; con WDDM si può
  passare il livello 0 di una texture;
- `Lock` / `SetBackBuffer` / `AddDirtyRect` / `Unlock` sul thread dell'interfaccia;
- gestione di `IsFrontBufferAvailableChanged` (blocco schermo, cambio utente): la superficie va
  riassegnata;
- **se WPF disegna interamente via software, `D3DImage` non mostra nulla** (caso tipico: sessione
  di Desktop remoto) — per un programma di sorveglianza va deciso un ripiego;
- prestazioni ridotte se l'immagine sta a cavallo di due schede video.

Due strade, nessuna delle due provata:

- **A. Motore `D3D11` + superficie condivisa con Direct3D 9Ex.** In `UpdateOutput` si crea la
  texture di destinazione in formato BGRA, condivisa; la si apre dal dispositivo Direct3D 9Ex e
  se ne dà il livello 0 a `D3DImage`. In `Swap` si accoda al thread dell'interfaccia il
  `Lock`/`AddDirtyRect`/`Unlock`. [N] Due dettagli noti dalla pratica ma non verificati in questa
  ricerca: Direct3D 9Ex apre solo le maniglie condivise «vecchio tipo» (non quelle NT usate
  dagli esempi), e fra i due dispositivi serve un `Flush` prima che WPF legga la superficie.
- **B. Motore `D3D9`.** L'esempio ufficiale `d3d9_player.c` usa già `Direct3DCreate9Ex` e una
  texture condivisa fra il dispositivo dell'applicazione e quello di VLC: la superficie
  dell'applicazione può essere data direttamente a `D3DImage`, senza ponte 11 → 9. [V] l'esempio;
  [D] l'aggancio a `D3DImage`. Contro: la decodifica hardware passa per DXVA2 (`dec-dev=d3d9`)
  invece di D3D11VA.

Con entrambe, il video diventa un'immagine WPF qualunque: [D] spariscono la finestra
sovrapposta, il problema dell'*airspace* e i trucchi di chiusura legati alle finestre possedute.
Serve codice `unsafe` e un pacchetto di dichiarazioni Direct3D (gli esempi usano
`TerraFX.Interop.Windows`).

### 3.4 Un solo dispositivo Direct3D 11 per più player

[V] L'API lo consente tecnicamente: è l'applicazione a scegliere quale contesto consegnare in
`OutputSetup`, e nulla impedisce di dare lo stesso a più player. VLC ricava il dispositivo dal
contesto (`GetDevice`) e lo usa anche per la decodifica. (`d3d11_fmt.cpp` righe 421-466 e 568-590)

[V] Vincolo letto nel sorgente: se l'applicazione non fornisce il mutex, **ogni player ne crea
uno suo** («external ID3D11DeviceContext mutex not provided, using internal one»). Con un
contesto condiviso, mutex diversi non si escludono a vicenda: [D] condividendo il dispositivo
bisogna consegnare **lo stesso mutex** a tutti i player e usarlo anche nel codice
dell'applicazione che tocca quel contesto.

[D] Conseguenze: tutti i player (disegno e decodifica) si mettono in fila sullo stesso contesto;
con 6-9 flussi a 25 fotogrammi al secondo l'effetto sulle prestazioni è da misurare. Il risparmio
di memoria è incerto: le superfici di decodifica (oggi 20 da 1920×1088 per flusso) appartengono
al decodificatore di ciascun flusso, non al dispositivo.

[N] Non ho trovato né un esempio né una dichiarazione ufficiale che dica «più player sullo
stesso dispositivo è supportato». Va prototipato prima di contarci.

### 3.5 Problemi noti

- [V] Segnalazione LibVLCSharp n. 607 (chiusa il 30/03/2023): `SetOutputCallbacks` lanciava
  `MarshalDirectiveException` per le strutture con campi `bool`. In `master` i delegati usano
  puntatori (`SetupDeviceConfig*`, `RenderConfig*`) e richiedono codice `unsafe`. [N] la
  discussione della segnalazione (i commenti non sono leggibili senza accesso).
- [V] Commit di `master` del 22/10/2026: la funzione di pulizia del formato video
  (`libvlc_video_cleanup_cb`) era dichiarata con la firma sbagliata e «crashed the process
  whenever a cleanup callback was set». Indica che le parti meno usate dell'interoperabilità
  della 4 sono ancora in assestamento.
- [V] Segnalazione n. 342 (2020, chiusa): chiedeva proprio `set_output_callbacks` + `D3DImage`
  in WPF. [N] la risposta dei manutentori.
- [V] Non esiste un controllo WPF ufficiale basato su `SetOutputCallbacks`: né nel pacchetto
  `LibVLCSharp.WPF` né fra gli esempi (l'unico esempio Direct3D 11 è una finestra WinForms).
  Il lavoro del §3.3 è tutto a carico nostro.
- [V] Fra le segnalazioni aperte con traguardo «LibVLCSharp 4» c'è la n. 122, «Raise event user
  callbacks from different thread»: gli eventi arrivano ancora dal thread di LibVLC (vedi §4.7).

---

## 4. Comportamenti da riverificare

Per ognuno: cosa sappiamo oggi (dalle note di progetto e dal codice), cosa dicono i sorgenti della 4,
cosa provare.

### 4.1 Ritmo di lettura di una sorgente `MediaInput` dichiarata riposizionabile

Oggi: `QueueInput` imposta `CanSeek = true` perché senza funzione di riposizionamento LibVLC
legge tutto alla massima velocità.
[V] La causa è in `modules/access/imem-access.c`: `STREAM_CAN_PAUSE` e `STREAM_CAN_CONTROL_PACE`
rispondono «sì» solo se esiste la funzione `seek`. **In `master` la logica è identica**, e
LibVLCSharp passa la funzione `seek` solo se `CanSeek` è vero.
Da provare: x2/x4/x8 esatti, pausa, e che il `Seek` «sul punto in cui si è già» basti ancora
(LibVLC 4 potrebbe tentare salti diversi all'apertura). Da riprovare anche la lettura anticipata
senza `prefetch-read-size` (riga 8 della tabella): era lì per non scaricare minuti di flusso
dal registratore.

### 4.2 `--vout=dummy` che va in crash allo stop

Oggi: nei programmi di prova senza finestra si usa l'uscita in memoria; `ClipExportService`
passa `--vout=dummy` ma con `sout` l'uscita video non viene creata.
[V] Il modulo `dummy` esiste ancora (`modules/video_output/vdummy.c`). [N] Il crash: è un
comportamento in esecuzione, dai sorgenti non si ricava nulla. Da riprovare; nel frattempo la
regola resta.

### 4.3 Stop dal thread dell'interfaccia

Oggi: `Stop()` blocca, e se l'uscita video sta nascendo l'attesa diventa circolare.
[V] In 4 `Stop()` non blocca più. [D] Il rischio però si sposta, non sparisce: chi aspetta in
modo sincrono lo `Stopped` (`StopAsync().Wait()`) sul thread dell'interfaccia ricrea la stessa
attesa circolare se la chiusura dell'uscita video ha bisogno della finestra. La regola diventa:
**mai attendere in modo sincrono sul thread dell'interfaccia**.
Conseguenze sul codice, tutte [D]:

- `CameraService.StopStreamAsync` → `StartStream` aspetta il `Task` dell'arresto prima di aprire
  la nuova sessione. Con `Stop()` che ritorna subito quel `Task` si completerebbe **prima** del
  TEARDOWN: sessioni doppie sullo stesso canale, proprio ciò che il meccanismo deve evitare.
- `PlaybackService.StopSessions` usa `_transition` per ignorare gli eventi dello stop interno:
  con lo stop asincrono lo `Stopped` arriva quando `_transition` è già tornato falso, e
  l'interfaccia riceve un «fermato» spurio. Inoltre `Stop()` seguito subito da `Play(media)`
  non garantisce più l'ordine (riga 9 della tabella).
- `MultiPlaybackService.StartSlots` chiude tutte le sessioni e poi aspetta 200 ms: va agganciato
  allo `Stopped` vero.
- `ClipExportService.StopPlayer`: l'MP4 è completo solo a muxer chiuso; la dimensione del file va
  letta dopo lo `Stopped`.

Da provare: tempo fra `Stop()` e `Stopped`, e che il TEARDOWN sia sul filo prima dello `Stopped`.

### 4.4 Contatori aggiornati una volta al secondo, `ReadBytes` a zero con RTSP

[V] In 3.0.x le statistiche sono ricalcolate ogni 250 ms (`src/input/input.c`, valore fisso); in
`master` l'intervallo è l'opzione `stats-min-report-interval`, 250 ms di serie. Non ho trovato
nei sorgenti la causa della cadenza di circa un secondo osservata nell'app.
[D] `ReadBytes` resta probabilmente a zero: live555 è ancora un modulo che legge la rete da sé,
senza passare dal livello che conta i byte letti.
Da provare con la «Prova prestazioni»: cadenza reale, `DemuxReadBytes`, soglia del rumore di
fondo dei fotogrammi persi (oggi 2%), e se conviene usare il nuovo `LatePictures`. I campi sono
`ulong` (riga 21).

### 4.5 `:no-audio` per media

Oggi: tutti i canali tranne uno hanno `:no-audio`, e LibVLC elenca comunque la traccia audio
(è così che `HasAudioTrack` decide se mostrare il pulsante).
[V] L'opzione `audio` esiste ancora. [N] Che con `:no-audio` la traccia compaia ancora in
`player.Tracks(TrackType.Audio)`: da provare; se non compare, il rilevamento va rifatto (per
esempio con una selezione nulla al posto di `:no-audio`: `Unselect(TrackType.Audio)`).

### 4.6 Opzione `--vout` globale ignorata

[V] Spiegata e destinata a cambiare: vedi §3.1. Da provare: `--vout=…` e `--dec-dev=…` globali
con `VideoView`, che in 4 renderebbero possibili i confronti fra uscite video oggi impossibili.
Attenzione al rovescio: [D] il `--vout=dummy` di `ClipExportService` in 4 avrebbe effetto anche
su un player agganciato a un HWND, se mai quell'istanza venisse condivisa.

### 4.7 Chiamate al player dall'interno di un evento

[V] In 4 gli eventi sono chiamati **con il blocco del player preso** («All callbacks are called
with the player locked», `vlc_player.h`), e le funzioni di libvlc prendono lo stesso blocco
(per esempio `libvlc_media_player_set_rate`). LibVLCSharp inoltra gli eventi direttamente, senza
cambiare thread. [D] Una chiamata al player dall'interno di un gestore di evento si blocca.
Nel nostro codice c'è un caso: `PlaybackService.EnsureInitialized`, gestore di `Playing`, chiama
`_player.SetRate(Rate)`. Gli altri gestori passano già da `Task.Run` o non toccano il player.

### 4.8 Altri punti

- **Fine del flusso dal vivo e riconnessione** (riga 12). Oggi `EndReached` → `ScheduleReconnect`.
  In 4: `Stopped` non richiesto → riconnessione; `_stoppedChannels` distingue già gli stop
  voluti. Da provare la sequenza di eventi quando un flusso RTSP cade (solo `Stopped`? `Error`
  e poi `Stopped`?) per non contare due tentativi.
- **Fine dell'esportazione** (`ClipExportService`): oggi `EndReached` = `Completed`. Va
  ridefinito e riprovato insieme alla regola «mai Stop dal thread degli eventi».
- **`set_media` apre il media** (riga 9): da provare che `player.Media = media` non apra una
  sessione RTSP prima del `Play` (conta per il tetto di sessioni dei dispositivi).
- **Finestre orfane**: «un Play su un `VideoView` distrutto fa aprire a VLC finestre proprie».
  [V] In 4 `set_hwnd(NULL)` imposta `window=any`; il comportamento va riprovato.
- **Posizione esatta in modo veloce** (`player.Time` + primo fotogramma): [V] in 4 esiste
  `WatchTime`, che dà tempi presi dall'uscita invece che dal demux (in 3 il tempo era aggiornato
  ogni 250 ms circa e in ritardo sull'uscita). Potrebbe migliorare la sincronia fra canali; non
  è necessario per migrare.
- **Memoria e thread per flusso** (250 MB e 40 thread per flusso principale), `--avcodec-threads=2`,
  `--network-caching`: tutte misure da rifare.

---

## 5. Cosa conviene fare già ora, con LibVLC 3

In ordine di utilità. Le stime sono per una persona che conosce il codice, prove a mano comprese.

### 5.1 Arresti asincroni con attesa esplicita, in un solo punto — media (1-2 giorni)

Un solo metodo di servizio, per esempio `Task StopAndWaitAsync(MediaPlayer, TimeSpan limite)`:
oggi esegue `Stop()` su un thread in background; domani chiamerà `Stop()`, controllerà il
valore di ritorno e aspetterà lo `Stopped` con un limite di tempo (per la trappola di
`StopAsync`, riga 10). Tutto il resto del codice aspetta quel `Task` e non sa quale dei due modi
c'è sotto.

Chiude anche il punto già segnato nelle note di progetto come «ancora da sistemare».

Dove:

- `PlaybackService`: `StopSessions`, `StopCore`, `Stop`, `PlayCore`, `SetRateCore`, `SeekCore`,
  `ResumeCore`, `Dispose` — i comandi diventano asincroni, lo `Stop` pubblico sincrono sparisce.
- `RecordingsView.xaml.cs`: `_playback.Stop()` chiamato dal thread dell'interfaccia in
  `StartPlayback` (riga 550 circa), `StopPlayback`, `TryStartMultiPlayback`; `_multi.Stop()` in
  `LeaveMultiMode` (blocca con `Task.WaitAll`); `ShutdownPlayback`.
- `MultiPlaybackService`: `Stop`, `StartSlots` (via la pausa fissa `SessionReleaseMs`).
- `CameraService`: `StopPlayer`, `StopAll`, `ScheduleReconnect`, `ProbeResolutionAsync`
  (`StopStreamAsync` è già fatto nel modo giusto).
- `ClipExportService.StopPlayer`, `FrameCapturePlayer.Dispose`.

### 5.2 Stato e fine del flusso come concetti nostri — piccola-media (1 giorno)

Un adattatore degli eventi del player che pubblica quattro esiti: *partito*, *finito da solo*,
*fermato da noi*, *errore*. Oggi li ricava da `Playing` / `EndReached` / `Stopped` /
`EncounteredError`; in 4 da `Playing` / `Stopped` (richiesto o no) / `EncounteredError`.
Insieme: un nostro `enum` di stato al posto di `VLCState`, e nessuna chiamata al player
dall'interno di un gestore (§4.7).

Dove:

- `CameraService.CreatePlayer` (i quattro gestori; `_stoppedChannels` è già metà del lavoro).
- `PlaybackService.EnsureInitialized` (gestori; spostare `_player.SetRate(Rate)` fuori dal
  gestore di `Playing`), e gli usi di `VLCState` in `IsPaused`, `IsActive`, `HasEnded`,
  `ResumeCore`, `StopSessions`.
- `ClipExportService.EnsureInitialized` e `StopPlayer` (`VLCState`).

### 5.3 Una sola fabbrica per `LibVLC`, `Media` e opzioni — piccola (mezza giornata)

Una classe (per esempio `VlcFactory`) che è l'unico posto dove compaiono `Core.Initialize`,
`new LibVLC(…)`, `new Media(…)` e i nomi delle opzioni. Metodi con il significato, non con
l'opzione: `CreateLiveMedia(url, audio, decodificaHardware)`, `CreateInputMedia(MediaInput,
memoriaTampone)`, `CreateExportMedia(…, percorso, muxer)`. Il giorno della migrazione
`new Media(libvlc, …)` → `new Media(…)` e `:avcodec-hw=none` → `:no-hw-dec` si cambiano in un
file invece che in sei.

Dove:

- Istanze: `CameraService.Initialize` (compresa la variabile `CAMELOTVIEW_VLC_ARGS`),
  `PlaybackService.CreateLibVlc`, `ClipExportService.EnsureInitialized`, costruttore di
  `FrameCaptureService` (che oggi non chiama `Core.Initialize` e conta su `App.OnStartup`),
  `App.OnStartup`.
- Media: `CameraService.StartStreamInternal` e `ProbeResolutionAsync`,
  `PlaybackService.StartNormal` e `StartFast`, `ClipExportService.Start`, costruttore di
  `FrameCapturePlayer`.

La raccomandazione di VideoLAN è una sola istanza `LibVLC` per applicazione (LVS-DOC,
`best_practices.md`); noi ne abbiamo fino a cinque (dal vivo, riproduzione singola, riproduzione
multipla, esportazione, cattura dei fotogrammi), con opzioni globali diverse. **Non conviene
unificarle adesso**: con LibVLC 3 `--vout=dummy`, `--aout=dummy` e `--no-audio` valgono per
istanza e il rischio di regressione è reale. Con la fabbrica diventa una decisione di una riga,
da prendere sulla 4.

### 5.4 Tempo e salto dietro due metodi — minima (1 ora)

`long GetTimeMs(player)` e `void SeekMs(player, ms)` accanto alla fabbrica.
Dove: `PlaybackService.PositionSeconds` (`_player.Time`) e `SeekCore` (`_player.Time = …`).
Evita l'errore silenzioso di un fattore 1000 (riga 14), che il compilatore non segnala.

### 5.5 Un solo controllo che incapsula `VideoView` — media (1 giorno, più le prove)

Un nostro controllo (per esempio `VideoSurface`) con dentro il `VideoView`, il contenuto
sovrapposto come proprietà e due metodi `Attach(…)` / `Detach()`. Le viste e le firme pubbliche
dei servizi smettono di nominare tipi di LibVLCSharp.

Dove:

- `CameraPanel.xaml` (1 `VideoView` con sovrapposizione) e `.xaml.cs` (`Initialize`, `Detach`,
  campo `_mediaPlayer`, alias `VlcMediaPlayer`).
- `RecordingsView.xaml` (5 `VideoView`) e `.xaml.cs` (campo `_multiVideos`; assegnazioni di
  `MediaPlayer` alle righe 124-125, 567, 578, 653, 677, 694 circa).
- Firme che espongono `MediaPlayer`: `CameraService.CreatePlayer` e `StartStream`,
  `PlaybackService.Player` e `EnsurePlayer`, `MultiPlaybackSlot.Player`.
- `MainWindow.xaml.cs`: `DestroyAllPanels`, `Window_Closing` (ciclo su `OwnedWindows`).

Per il primo tempo non serve (il `VideoView` non cambia): serve al secondo, dove permette di
sostituire l'interno con `Image` + `D3DImage` senza toccare le viste. Va riprovato tutto ciò
che passa per la sovrapposizione: clic, doppio clic, trascinamento, menu, tutto schermo,
chiusura.

### 5.6 Tracce e statistiche: quasi fatto — minima (1 ora)

`StreamCounters` (in `PerformanceTest.cs`) è già un tipo nostro, e `HasAudioTrack` e
`ProbeResolutionAsync` restituiscono già tipi nostri. Resta da raccogliere le tre letture in
funzioni private vicine fra loro (statistiche del media, presenza della traccia audio,
dimensione del video), così il giorno della migrazione si riscrivono tre funzioni.
Dove: `CameraService.GetStreamCounters`, `HasAudioTrack`, `ProbeResolutionAsync`.

### 5.7 Elenco di prove pronto da rilanciare — piccola (mezza giornata)

Il programma di prova fuori dal repository, già usato per x2/x4/x8 e per l'esportazione, con un
caso per ogni voce del §4. Il giorno in cui la 4 esce (o quando si vuole saggiare una notturna
in una cartella separata) dà la risposta in un'ora invece che in una settimana di sorprese.

---

## 6. Cosa non è stato verificato

1. **Nulla è stato eseguito.** Tutto il §2 viene dalla lettura dei sorgenti di `master`, che
   possono cambiare ancora prima del rilascio.
2. Che le notturne di LibVLC 4 per Windows contengano il modulo live555 (RTSP) e che il nostro
   uso di RTSP su TCP funzioni come oggi.
3. Tutti i comportamenti in esecuzione del §4: ritmo della sorgente personalizzata, crash con
   `--vout=dummy`, tempi dello stop e TEARDOWN, cadenza delle statistiche, traccia audio con
   `:no-audio`, sequenza di eventi alla caduta di un flusso, istantanea subito leggibile,
   apertura della sessione a `set_media`.
4. Che `:no-hw-dec` e `:dec-dev=none` funzionino come opzioni del singolo media.
5. La catena `sout` in MP4 su LibVLC 4 (file valido, indice `moov` alla chiusura).
6. La condivisione di un dispositivo Direct3D 11 fra più player: consentita dall'API, senza
   esempi né dichiarazioni di supporto; prestazioni e risparmio di memoria ignoti.
7. I dettagli del ponte Direct3D 11 → Direct3D 9Ex → `D3DImage` (tipo di maniglia condivisa,
   formati, sincronizzazione): noti dalla pratica, non verificati qui su una fonte.
8. I commenti delle segnalazioni di LibVLCSharp (n. 342, 607 e altre) e le discussioni del forum
   VideoLAN su Direct3D 11: non leggibili (accesso richiesto o protezione anti-bot).
9. Il pacchetto non ufficiale `LibVLC4Sharp.WPF`: vista solo la scheda.
10. Una data di rilascio: nessuna fonte ne indica una.
