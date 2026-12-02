# Migrating from LibVLC 3 / LibVLCSharp 3 to LibVLC 4 / LibVLCSharp 4

The map for moving Camelot View 101 to LibVLC 4. The migration is **not being done now**
(LibVLC 4 is still in preview): this document says what will change and where it lands in our
code.

**State of the code.** `Services/VlcEngine.cs` is the only file that creates LibVLC instances
and media, names the options, stops players and reads time, counters and tracks. Two tests in
`ArchitectureRulesTests` keep it that way: `new LibVLC(…)` or `new Media(…)` outside
`VlcEngine`, or a `.Stop()` on a player outside it, make them fail. On migration day rows 2-8,
10, 14-15, 18-19, 21 and 25 of the table in §2 are rewritten in that file (§5.1, §5.3, §5.4,
§5.6). Still spread across the code, and left for when they are needed because they touch
behavior and the interface: stream state and end of stream (rows 11-13, §5.2) and the
`VideoView`s in the views (row 26, §5.5). The namespace (row 1) changes in every file that
names LibVLCSharp.

**How it was done.** Reading the sources, nothing executed: neither LibVLC 4 nor LibVLCSharp 4
has been installed or tried. Every statement is marked:

- **[V]** verified by reading the indicated source (source code or official document);
- **[D]** deduced from what was read, not stated explicitly in a source;
- **[N]** not verified.

Versions read: LibVLCSharp branch `master` (last commit 2026-11-03) and branch `3.x`; VLC branch
`master` (last commit 2026-11-30) and branch `3.0.x`. The sites `code.videolan.org` and
`forum.videolan.org` reject automated reads (anti-bot protection): the sources were read from
the official mirrors on GitHub, the issue lists from GitLab's public API (without the comments,
which require login).

## Sources

| Code | Source |
|---|---|
| LVS-MP | `src/LibVLCSharp/MediaPlayer.cs`, master — https://github.com/videolan/libvlcsharp/blob/master/src/LibVLCSharp/MediaPlayer.cs |
| LVS-M | `src/LibVLCSharp/Media.cs`, master — https://github.com/videolan/libvlcsharp/blob/master/src/LibVLCSharp/Media.cs |
| LVS-MI | `src/LibVLCSharp/MediaInput.cs`, master — https://github.com/videolan/libvlcsharp/blob/master/src/LibVLCSharp/MediaInput.cs |
| LVS-EV | `src/LibVLCSharp/Events/MediaPlayerEventManager.cs` and `MediaPlayerCallbacks.cs`, master — https://github.com/videolan/libvlcsharp/tree/master/src/LibVLCSharp/Events |
| LVS-ST | `src/LibVLCSharp/Structures/MediaStats.cs`, `MediaTrack.cs`, `OutputCallbacks.cs`, master — https://github.com/videolan/libvlcsharp/tree/master/src/LibVLCSharp/Structures |
| LVS-CFG | `src/LibVLCSharp/MediaConfiguration.cs`, master — https://github.com/videolan/libvlcsharp/blob/master/src/LibVLCSharp/MediaConfiguration.cs |
| LVS-L | `src/LibVLCSharp/LibVLC.cs`, master — https://github.com/videolan/libvlcsharp/blob/master/src/LibVLCSharp/LibVLC.cs |
| LVS-WPF | `src/LibVLCSharp.WPF/VideoView.cs`, `ForegroundWindow.cs`, `README.md`, master — https://github.com/videolan/libvlcsharp/tree/master/src/LibVLCSharp.WPF |
| LVS-D3D | `samples/LibVLCSharp.CustomRendering.Direct3D11/Program.cs`, master — https://github.com/videolan/libvlcsharp/blob/master/samples/LibVLCSharp.CustomRendering.Direct3D11/Program.cs |
| LVS-DOC | `docs/libvlc_preview.md`, `versioning.md`, `best_practices.md`, `async_support.md`, master — https://github.com/videolan/libvlcsharp/tree/master/docs |
| LVS-3 | The same files on the `3.x` branch (`src/LibVLCSharp/Shared/…`) and `NEWS` — https://github.com/videolan/libvlcsharp/tree/3.x |
| VLC-MIG | `doc/libvlc/CHANGES-v3-to-v4.md` (official 3 → 4 guide) — https://github.com/videolan/vlc/blob/master/doc/libvlc/CHANGES-v3-to-v4.md |
| VLC-H | `include/vlc/libvlc_media_player.h`, `libvlc_media.h`, master — https://github.com/videolan/vlc/tree/master/include/vlc |
| VLC-LIB | `lib/media_player.c`, `lib/media.c`, `lib/video.c`, master and 3.0.x — https://github.com/videolan/vlc/tree/master/lib |
| VLC-PL | `include/vlc_player.h`, master — https://github.com/videolan/vlc/blob/master/include/vlc_player.h |
| VLC-MOD | Modules, master: `src/libvlc-module.c`, `modules/access/live555.cpp`, `modules/access/imem-access.c`, `modules/codec/avcodec/avcodec.c`, `modules/stream_filter/prefetch.c`, `modules/stream_out/standard.c`, `modules/video_chroma/d3d11_fmt.cpp`, `src/input/input.c` — https://github.com/videolan/vlc |
| VLC-SMP | `doc/libvlc/d3d11_player.cpp`, `d3d9_player.c` (official examples) — https://github.com/videolan/vlc/tree/master/doc/libvlc |
| VLC-NEWS | `NEWS`, master — https://github.com/videolan/vlc/blob/master/NEWS |
| MS-D3DI | "WPF and Direct3D9 interop" — https://learn.microsoft.com/dotnet/desktop/wpf/advanced/wpf-and-direct3d9-interoperation |
| FEED | Package indexes: nuget.org and https://f.feedz.io/videolan/preview/nuget/index.json |

Line numbers in the "Source" column refer to the external files at the versions above, not to
our code.

---

## 1. Release status and packages

- **LibVLC 4 is not released.** [V] VLC's `NEWS` still has the heading "Changes between
  3.0.x and 4.0.0-dev"; the repository only has the tags `4.0-dev` and `4.0.0-dev`.
  The latest stable release is 3.0.24. (VLC-NEWS)
- **LibVLCSharp 4 is not released.** [V] `docs/versioning.md`: "LibVLC 4.x is the current
  nightly engine version. LibVLCSharp 4 support is underway". `docs/libvlc_preview.md`: "It is
  advised NOT TO use these builds in production". On nuget.org the latest version is 3.10.2
  (LibVLCSharp, LibVLCSharp.WPF) and 3.0.24 (VideoLAN.LibVLC.Windows). (LVS-DOC, FEED)
- **Preview packages.** [V] Same names as the stable packages, on a separate feed:
  `https://f.feedz.io/videolan/preview/nuget/index.json`.
  - `LibVLCSharp` and `LibVLCSharp.WPF`: `4.0.0-alpha-YYYYMMDD-NNNNN` (the latest seen:
    `4.0.0-alpha-20261104-10492`). `LibVLCSharp.WPF` targets `net461`,
    `netcoreapp3.1`, `net6.0-windows`: usable from `net10.0-windows`.
  - `VideoLAN.LibVLC.Windows`: `4.0.0-alpha-YYYYMMDD` (the latest seen: `4.0.0-alpha-20261110`).
- **The two previews have to come from the same period.** [D] The native API of LibVLC 4 is
  still changing: the event system (`libvlc_event_manager_t`) was removed from VLC's main
  branch at the end of June 2026, and LibVLCSharp `master` already calls the new
  `libvlc_media_player_new(instance, callback, opaque)`. A recent LibVLCSharp alpha with a
  LibVLC nightly older than that date cannot work. The Direct3D 11 sample in the LibVLCSharp
  repository still references `VideoLAN.LibVLC.Windows 4.0.0-alpha-20240819`: it is a
  reference that has fallen behind. (VLC-MIG, LVS-MP, LVS-D3D)
- **Versioning policy.** [V] LibVLCSharp N works only with LibVLC N; when 4 comes out the two
  branches will be maintained side by side, with the same package name. (LVS-DOC)
- **There is an unofficial package** `LibVLC4Sharp.WPF` on nuget.org (third-party author, MIT
  license, description: "WPF VideoView for LibVLC 4.x using libvlc_video_set_output_callbacks +
  D3DImage"). [V] only its existence and description; [N] quality and functioning. It can be
  useful as reading for the second phase (§3), not as a dependency.

**What the project references.** `CamelotView.csproj` references `LibVLCSharp` and
`LibVLCSharp.WPF` 3.10.2 and `VideoLAN.LibVLC.Windows` 3.0.24: the latest stable versions.
When reading LibVLCSharp's `NEWS`, use the one on the `3.x` branch: the one on `master`, under
the title "3.10.0", lists the breaking changes of 4 (events removed, times in microseconds),
which are not in the `3.x` branch. [V] (LVS-3)

---

## 2. What changes, use by use

Three changes run through everything (VLC-MIG §1):

1. **Namespace**: `LibVLCSharp.Shared` becomes `LibVLCSharp`. [V] (LVS-DOC)
2. **Times in microseconds** everywhere (previously milliseconds). [V] (VLC-MIG §5, LVS-MP)
3. **Asynchronous stop** and a new state model: `EndReached`, `VLCState.Ended` and
   `VLCState.Buffering` disappear. [V] (VLC-MIG §2.3 and §3, LVS-EV, LVS-M)

### Table: use in our code → what changes in 4 → source

| # | Use in our code | What changes in 4 | Source |
|---|---|---|---|
| 1 | `using LibVLCSharp.Shared;` in `VlcEngine`, `CameraService`, `PlaybackService`, `MultiPlaybackService`, `FastPlaybackSession`, `ClipExportService`, `FrameCaptureService`, `ExpectedFailures` (which catches `VLCException`); `LibVLCSharp.Shared.Core.Initialize()` only in `VlcEngine.Initialize`, called by `App.OnStartup` and by each `VlcEngine.Create…Instance`; alias `VlcMediaPlayer = LibVLCSharp.Shared.MediaPlayer` in `CameraPanel.xaml.cs`; `LibVLCSharp.WPF.VideoView[]` in `RecordingsView.xaml.cs` | The namespace is `LibVLCSharp`. `Core.Initialize(string? path = null)` stays, and throws `VLCException` if the major versions of LibVLC and LibVLCSharp do not match. **[V]** | LVS-DOC, `Core/Core.Desktop.cs` |
| 2 | `new LibVLC(string[] options)` (4 places, all in `VlcEngine`: `CreateLiveInstance`, `CreatePlaybackInstance`, `CreateExportInstance`, `CreateCaptureInstance`; used by `CameraService.Initialize`, `PlaybackService.CreateLibVlc` — also called by `MultiPlaybackService.Prepare` —, `ClipExportService.EnsureInitialized`, constructor of `FrameCaptureService`) | Same signature. The three-argument constructor disappears (we do not use it). `libvlc_new` fails with an unknown option: see row 3. **[V]** | LVS-L |
| 3 | Global options, in `VlcEngine.Create…Instance`: `--rtsp-tcp`, `--network-caching`, `--rtsp-frame-buffer-size`, `--quiet`, `--avcodec-threads`, `--no-audio`, `--no-video-title-show`, `--vout=dummy`, `--aout=dummy`; plus, for the live instance, whatever the `CAMELOTVIEW_VLC_ARGS` variable adds | They all still exist in the VLC `master` sources. **[V]** for the names; **[N]** that the modules (in particular live555 for RTSP) are compiled into the Windows nightlies. New: `--hw-dec` (boolean) and `--dec-dev`; `--stats-min-report-interval` (250 ms by default). In libvlc 4 on-screen text (OSD) is off by default. | VLC-MOD, VLC-NEWS |
| 4 | `new Media(libVlc, new Uri(url))` (`VlcEngine.CreateLiveMedia`, `CreateProbeMedia`, `CreateCaptureMedia`, `CreateRecordingMedia`, `CreateExportMedia`) | **Does not compile**: the first argument `LibVLC` has been removed. It becomes `new Media(new Uri(url), options…)`. **[V]** | LVS-M lines 168-227 |
| 5 | `new Media(libVlc, input, ":demux=ts", …)` (`VlcEngine.CreateFastRecordingMedia`, `CreateExportMedia`) | **Does not compile**: it becomes `new Media(MediaInput input, params string[] options)`. **[V]** | LVS-M line 224 |
| 6 | Media options, all in `VlcEngine.Create…Media` (with `media.AddOption` or as arguments of the `Media` constructor): `":rtsp-tcp"`, `":no-audio"`, `":demux=ts"`, `":network-caching=300"`, `":file-caching=300"`, `":prefetch-buffer-size=256"`, `":sout=…"` | `AddOption(string)` unchanged; the options still exist. **[V]** | LVS-M, VLC-MOD |
| 7 | `":avcodec-hw=none"` (`VlcEngine.CreateLiveMedia` when hardware decoding is off, `CreateProbeMedia`, `CreateCaptureMedia`) | **Compiles but no longer does anything**: `avcodec-hw` is declared obsolete ("removed since 4.0.0") and is ignored. CPU decoding is requested with `hw-dec` (`:no-hw-dec`) or `dec-dev` (`:dec-dev=none`). **[V]** the obsolescence and the existence of the new options; **[D]** that they work as a per-media option (the input reads `hw-dec` with `var_InheritBool`). LibVLCSharp `master`'s `MediaPlayer.EnableHardwareDecoding` also still produces `:avcodec-hw=…`: on LibVLC 4 it is therefore ineffective **[D]** (we do not use it). | `avcodec.c` line 127, `libvlc-module.c`, `src/input/input.c`, LVS-CFG |
| 8 | `":prefetch-read-size=32768"` (`VlcEngine.CreateFastRecordingMedia`) | Obsolete since 4.0.0: ignored. `prefetch-buffer-size` stays (16 MB by default). **[V]** | `prefetch.c` lines 552-555 |
| 9 | `new MediaPlayer(libVlc)` (`CameraService.CreatePlayer` and `ProbeResolutionAsync`, `PlaybackService.EnsureInitialized`, `ClipExportService.EnsureInitialized`, constructor of `FrameCapturePlayer`); `player.Media = media; player.Play()` (`CameraService.StartStreamInternal` and `ProbeResolutionAsync`, `FrameCapturePlayer.Start`); `player.Play(media)` (`PlaybackService.StartNormal` and `StartFast`, `ClipExportService.Start`); `player.Media = null` (`CameraService.StopPlayer`, `StopAll`) | They compile. Differences: (a) the `Media` *getter* returns a new object every time, which has to be released (we only use the *setter*); (b) `set_media` "opens the media without starting it" and is synchronous only when the player is stopped: if the player is still stopping, the change happens afterwards. **[V]** | LVS-MP lines 743-818, VLC-H lines 694-726, VLC-PL |
| 10 | Synchronous `player.Stop()`, only in `VlcEngine.StopAndWait`; callers: `CameraService.StopPlayer` (through `StopStreamAsync`), `StopAll`, `ScheduleReconnect`, `ProbeResolutionAsync`; `PlaybackService.StopSessions`; `ClipExportService.StopPlayer`; `FrameCapturePlayer.Dispose` | **Compiles but changes meaning.** `Stop()` returns `bool` and calls `libvlc_media_player_stop_async`: it returns immediately, the session closes later. To know when it has finished: `Task<bool> StopAsync()`, which waits for the `Stopped` event. **Pitfall read in the source**: `StopAsync` ignores the return value of `Stop()`; if the player was already stopped ("empty" stop, return -1) the event does not arrive and the `Task` never completes. The LibVLCSharp documentation cites RTSP streams precisely as a case in which to use `StopAsync`. **[V]** | LVS-MP lines 900-929, VLC-H lines 787-798, VLC-MIG §3 and §7.7, LVS-DOC `async_support.md` |
| 11 | Events `Playing`, `Paused`, `Stopped`, `EncounteredError` (handlers in `CameraService.CreatePlayer`, `PlaybackService.EnsureInitialized`, `ClipExportService.EnsureInitialized`) | They still exist, same signature. Internally they all come from a single state-change notification. New event `Stopping`. **[V]** | LVS-EV |
| 12 | Event `EndReached` (`CameraService.CreatePlayer` → `ScheduleReconnect`; `PlaybackService.EnsureInitialized` → its own `EndReached` event, or `Error` if the fast session dropped; `ClipExportService.EnsureInitialized` → `Completed`) | **Does not compile: removed.** At the end of the stream the player goes from `Stopping` to `Stopped`, as for a stop we requested. The native library communicates the reason (`error` / `eos` / `user`) with `on_media_stopping`, but LibVLCSharp `master` **does not expose it** (field left NULL: "not bridged"). So: "ended on its own" = a `Stopped` we did not request. **[V]** | LVS-MP (list of events, lines 3350-3647), LVS-EV (`MediaPlayerCallbacks.cs` line 102), VLC-H lines 208-265 |
| 13 | `VLCState.Buffering`, `VLCState.Ended` (`PlaybackService.IsActive`, `HasEnded`); `VLCState.NothingSpecial`, `Stopped`, `Paused`, `Playing`, `Opening`, `Error` (`PlaybackService.IsPaused`, `IsActive`, `HasEnded`, `ResumeCore`, `SeekCore`, `StopSessions`; `ClipExportService.StopPlayer`) | **Does not compile** for `Buffering` and `Ended`: removed. Remaining: `NothingSpecial`, `Opening`, `Playing`, `Paused`, `Stopped`, `Stopping` (new), `Error`. The numeric values have changed. After the end of the stream the state is `Stopped` **[D]**. | LVS-M lines 824-860, VLC-MIG §2.3 |
| 14 | `player.Time` read in milliseconds (`VlcEngine.GetTimeMs`, used by `PlaybackService.PositionSeconds`) | **Compiles and is off by a factor of 1000**: `Time` is now in microseconds. **[V]** | LVS-MP lines 1007-1011, VLC-MIG §5 |
| 15 | `player.Time = …` (`VlcEngine.SeekMs`, used by `PlaybackService.SeekCore`) | **Does not compile**: `Time` is read-only. Use `SetTime(long microseconds, bool fast = false)` or `SeekTo(TimeSpan, bool fast = false)`. `Position` has also become a read-only `double`, with `SetPosition`. **[V]** | LVS-MP lines 997-1036 |
| 16 | `player.SetRate(rate)` (`PlaybackService`: `Playing` handler, `SetRateCore`, `StartNormal`, `StartFast`) | Same name; returns `bool` instead of `int` (we do not use the value). **[V]** See §4.7 for the call made inside the `Playing` event. | LVS-MP line 1110 |
| 17 | `SetPause(bool)`, `Pause()`, `Play()`, `IsPlaying`, `CanPause`, `State` (`PlaybackService`) | Unchanged. **[V]** | LVS-MP |
| 18 | `player.AudioTrackDescription.Any(d => d.Id >= 0)` (`VlcEngine.HasAudioTrack`, used by `CameraService.HasAudioTrack`) | **Does not compile**: `AudioTrackDescription`, `AudioTrack`, `AudioTrackCount`, `SetAudioTrack` and the video and subtitle equivalents are removed. New API: `MediaTrackList? Tracks(TrackType)`, `SelectedTrack(TrackType)`, `Select(MediaTrack)`, `Unselect(TrackType)`. `MediaTrackList` is `IDisposable`, enumerable, with `Count`. The track identifier is a string. **[V]** | LVS-MP lines 2024-2185, LVS-ST |
| 19 | `media.Tracks.FirstOrDefault(t => t.TrackType == TrackType.Video)` and `videoTrack.Data.Video.Width` (`VlcEngine.VideoSizeFromTracks`, the fallback of `CameraService.ProbeResolutionAsync`) | **Does not compile**: `Media.Tracks` (array of structures) becomes `Media.TrackList(TrackType)`, which returns `MediaTrackList?`; `MediaTrack` is a class that has to be released. `Data.Video.Width/Height` stay. **[V]** | LVS-M line 513, LVS-ST |
| 20 | `probePlayer.Size(0, ref w, ref h)` (`CameraService.ProbeResolutionAsync`) | Same signature. The source of the value changes: no longer the video output but the **selected video track**; the first argument is ignored. **[V]** The moment at which it becomes available may change **[N]**. | LVS-MP line 1627, `lib/video.c` lines 159-177 |
| 21 | `media.Statistics` → `DisplayedPictures`, `LostPictures`, `DemuxCorrupted`, `DemuxDiscontinuity`, `DemuxReadBytes` (`VlcEngine.ReadCounters`, used by `CameraService.GetStreamCounters`) | The property stays; the integer fields become **`ulong`** (building `StreamCounters`, whose fields are `int` and `long`, does not compile without a conversion). `LatePictures` added; `SentPackets`, `SentBytes`, `SendBitrate` removed. **[V]** | LVS-ST, VLC-H `libvlc_media.h` lines 101-125 |
| 22 | `player.TakeSnapshot(0, path, 0, 0)` (`CameraService.TakeSnapshot`, `PlaybackService.TakeSnapshot`, also reached through `MultiPlaybackService.TakeSnapshot`) | Same signature. Added `TakeSnapshotAsync`, which waits for the `SnapshotTaken` event. The LibVLCSharp comment says the synchronous function "returns immediately": the `File.Exists` check made right after it in `CameraPanel.Snapshot_Click` and `RecordingsView.PlaybackSnapshot_Click` has to be re-tested. **[V]** the signature, **[N]** the behavior. | LVS-MP lines 1746-1792 |
| 23 | Subclass of `MediaInput` (`FastPlaybackSession.QueueInput`): `Open(out ulong)`, `Read(IntPtr, uint)`, `Seek(ulong)`, `Close()`, `CanSeek = true` | Class and signatures **identical** (only the namespace changes). Underneath, `libvlc_media_new_callbacks` takes a structure instead of four pointers: LibVLCSharp takes care of it. **[V]** | LVS-MI, LVS-M lines 270-278 and 673-753, VLC-MIG §4.5 |
| 24 | `SetVideoFormat("BGRA", w, h, pitch)` with `SetVideoCallbacks(Lock, null, Display)` (`FrameCapturePlayer`) and with `SetVideoCallbacks(Lock, null, null)` (`VlcDiscardOutput`, in `VlcEngine.cs`, used by `CameraService.ProbeResolutionAsync`) | Identical signatures and delegates; the native functions still exist and are not deprecated. In 4 `libvlc_video_set_callbacks` forces `dec-dev=none`, `vout=vmem`, `window=dummy` (in 3 it forced `avcodec-hw=none`): the `:avcodec-hw=none` of `CreateCaptureMedia` and `CreateProbeMedia` is already redundant today. **[V]** | LVS-MP lines 1543-1572 and 2886-2913, `lib/media_player.c` (3.0.x line 1103, master line 1164) |
| 25 | `:sout=#std{access=file,mux=mp4,dst=…}` (`VlcEngine.CreateExportMedia`; `mux=ts` when the file is `.ts`) | The `standard` module (alias `std`) and its options `access`, `mux`, `dst` exist; the mp4 muxer exists. **[V]** the existence; **[N]** that the chain behaves the same way (closing the file, writing the `moov` index). | `modules/stream_out/standard.c`, `modules/mux/mp4/mp4.c` |
| 26 | `<vlc:VideoView>` in `CameraPanel.xaml` (with overlaid content) and in `RecordingsView.xaml` (5 instances); `VideoView.MediaPlayer = …` (`CameraPanel.Attach` and `Detach`, `RecordingsView`); `LibVLCSharp.WPF.VideoView[]` | **Unchanged.** `VideoView.cs` and `ForegroundWindow.cs` on `master` are the same as on `3.x` except for the `using` line. Same XAML namespace, same mechanism (HWND + transparent overlay window). **[V]** by comparing the files; **[N]** the runtime behavior. | LVS-WPF |
| 27 | `player.Dispose()`, `media.Dispose()`, `libVLC.Dispose()` | Unchanged. The native destruction of the player calls `vlc_player_Delete` after removing the listeners. **[V]** That the RTSP TEARDOWN always goes out even with `Dispose` without waiting for `Stopped` is **[N]**. | `lib/media_player.c` lines 916-940 |

---

## 3. Video output

### 3.1 `VideoView` with HWND still exists: a two-phase migration is possible

[V] The `LibVLCSharp.WPF` package of 4 contains the same `VideoView` as 3 (same file, same
overlay window for the *airspace* problem, same `README`). `MediaPlayer.Hwnd` exists;
`libvlc_media_player_set_hwnd` exists. (LVS-WPF, LVS-MP line 985, VLC-H line 1574)

So:

- **First phase**: only the API changes (§2), the `VideoView`s stay as they are. Everything that
  today revolves around the overlay window and the HWND remains valid: in
  `MainWindow.Window_Closing` the detaching of the tiles and the loop over `OwnedWindows`;
  `CameraPanel.Detach` and `SetOverlayVisible`; `TileLifetime.Retire`, which detaches a tile's
  player only after its stream has stopped; the Win32 exception 1400 ignored on close
  (`App.xaml.cs`).
- **Second phase**: the video output is replaced with `SetOutputCallbacks`.

One difference to keep in mind already in the first phase: [V] in LibVLC 3 `set_hwnd` reset
`vout` and `avcodec-hw` on the player (`lib/media_player.c` 3.0.x, lines 1222-1223). **This is
why today the global `--vout=…` and `--avcodec-hw=dxva2` turn out to be ignored.** In `master`
`set_hwnd` only sets `window`: [D] in 4 a global `--vout` should take effect even with
`VideoView`.

[D] No memory saving is to be expected in the first phase: with the HWND each player still
creates its own decoding device ("internal decoder device" in `d3d11_fmt.cpp`).

### 3.2 How `SetOutputCallbacks` works with Direct3D 11

[V] Signature in LibVLCSharp (LVS-MP line 2269):

```
bool SetOutputCallbacks(VideoEngine engine, OutputSetup? outputSetup, OutputCleanup? outputCleanup,
    SetWindow? setWindow, UpdateOutput updateOutput, Swap swap, MakeCurrent makeCurrent,
    GetProcAddress? getProcAddress, FrameMetadata? metadata, OutputSelectPlane? selectPlane)
```

Available engines (`VideoEngine`): `Disable`, `OpenGL`, `OpenGLES2`, `D3D11`, `D3D9`, `Anw`
(Android). With `D3D11`
the library sets `vout=d3d11drawable`, `dec-dev=d3d11`, `window=wextern`; with `D3D9` it sets
`vout=direct3d9`, `dec-dev=d3d9`. (VLC-LIB `lib/media_player.c` lines 1218-1278)

Call sequence [V] (VLC-H lines 1023-1417, LVS-D3D, VLC-SMP):

1. **`OutputSetup`**: the application hands VLC an `ID3D11DeviceContext*` (and, if it wants, a
   mutex). The device is created by the application, with `D3D11_CREATE_DEVICE_VIDEO_SUPPORT`
   (needed for hardware decoding) and with multithread protection enabled. VLC uses **that**
   device both to decode and to render.
2. **`SetWindow`**: VLC hands the application the functions to call when the size of the area
   changes (`OutputResize`) and for the mouse.
3. **`UpdateOutput`**: VLC communicates the rendering width and height; the application creates
   the target texture and answers with the DXGI format and the color space.
4. **`MakeCurrent(true)`** → (**`SelectPlane`** for each plane) → VLC renders →
   **`MakeCurrent(false)`** → **`Swap`**: the frame is ready.
5. **`OutputCleanup`**: release. `OutputSetup` and `OutputCleanup` can be called more than
   once per playback.

Warning in the native documentation: "VLC will perform video rendering in its own thread and
at its own rate, You need to provide your own synchronisation mechanism".

In the official examples (C++ and C#) there are **two** devices: one belonging to the
application (with the window's swap chain) and one given to VLC; the texture is created by the
first with `D3D11_RESOURCE_MISC_SHARED | D3D11_RESOURCE_MISC_SHARED_NTHANDLE` and opened by the
second with `OpenSharedResource1`. [V]

### 3.3 What it takes to bring it into WPF

WPF does not render Direct3D 11: the only bridge to a Direct3D surface is `D3DImage`, which
accepts an `IDirect3DSurface9`. Requirements of `D3DImage` [V] (MS-D3DI):

- device created with `Direct3DCreate9Ex`, flags `D3DCREATE_MULTITHREADED` and
  `D3DCREATE_FPU_PRESERVE`, a dummy window as HWND;
- surface of render-target type, format `A8R8G8B8` or `X8R8G8B8`; with WDDM level 0 of a
  texture can be passed;
- `Lock` / `SetBackBuffer` / `AddDirtyRect` / `Unlock` on the UI thread;
- handling of `IsFrontBufferAvailableChanged` (screen lock, user switch): the surface has to be
  assigned again;
- **if WPF renders entirely in software, `D3DImage` shows nothing** (typical case: a Remote
  Desktop session) — for a surveillance program a fallback has to be decided;
- reduced performance if the image straddles two video cards.

Two routes, neither of them tried:

- **A. `D3D11` engine + surface shared with Direct3D 9Ex.** In `UpdateOutput` the target
  texture is created in BGRA format, shared; it is opened from the Direct3D 9Ex device and its
  level 0 is given to `D3DImage`. In `Swap` the `Lock`/`AddDirtyRect`/`Unlock` is queued to the
  UI thread. [N] Two details known from practice but not verified in this research: Direct3D
  9Ex opens only "old-style" shared handles (not the NT ones used by the examples), and
  between the two devices a `Flush` is needed before WPF reads the surface.
- **B. `D3D9` engine.** The official example `d3d9_player.c` already uses `Direct3DCreate9Ex`
  and a texture shared between the application's device and VLC's: the application's surface
  can be given directly to `D3DImage`, with no 11 → 9 bridge. [V] the example; [D] the hookup
  to `D3DImage`. Against: hardware decoding goes through DXVA2 (`dec-dev=d3d9`) instead of
  D3D11VA.

With either one, the video becomes an ordinary WPF image: [D] the overlay window, the
*airspace* problem and the closing tricks tied to owned windows disappear. It needs `unsafe`
code and a package of Direct3D declarations (the examples use `TerraFX.Interop.Windows`).

### 3.4 A single Direct3D 11 device for several players

[V] The API technically allows it: the application chooses which context to hand over in
`OutputSetup`, and nothing prevents giving the same one to several players. VLC derives the
device from the context (`GetDevice`) and also uses it for decoding. (`d3d11_fmt.cpp` lines
421-466 and 568-590)

[V] Constraint read in the source: if the application does not provide the mutex, **each
player creates its own** ("external ID3D11DeviceContext mutex not provided, using internal
one"). With a shared context, different mutexes do not exclude each other: [D] when sharing
the device, **the same mutex** has to be handed to all players and also used in the
application code that touches that context.

[D] Consequences: all players (rendering and decoding) queue up on the same context; with 6-9
streams at 25 frames per second the effect on performance has to be measured. The memory
saving is uncertain: the decoding surfaces (today 20 of 1920×1088 per stream) belong to the
decoder of each stream, not to the device.

[N] I found neither an example nor an official statement saying "several players on the same
device is supported". It has to be prototyped before counting on it.

### 3.5 Known problems

- [V] LibVLCSharp issue no. 607 (closed on 2023-03-30): `SetOutputCallbacks` threw
  `MarshalDirectiveException` for structures with `bool` fields. In `master` the delegates use
  pointers (`SetupDeviceConfig*`, `RenderConfig*`) and require `unsafe` code. [N] the
  discussion of the issue (the comments cannot be read without logging in).
- [V] `master` commit of 2026-10-22: the video format cleanup function
  (`libvlc_video_cleanup_cb`) was declared with the wrong signature and "crashed the process
  whenever a cleanup callback was set". It indicates that the less-used parts of 4's interop
  are still settling.
- [V] Issue no. 342 (2020, closed): it asked precisely for `set_output_callbacks` + `D3DImage`
  in WPF. [N] the maintainers' answer.
- [V] There is no official WPF control based on `SetOutputCallbacks`: neither in the
  `LibVLCSharp.WPF` package nor among the samples (the only Direct3D 11 sample is a WinForms
  window). The work in §3.3 is entirely ours.
- [V] Among the open issues with the "LibVLCSharp 4" milestone there is no. 122, "Raise event
  user callbacks from different thread": events still arrive from the LibVLC thread (see §4.7).

---

## 4. Behaviors to re-verify

For each one: what we know today (from the code and from what has been observed with
LibVLC 3), what the sources of 4 say, what to test.

### 4.1 Read pace of a `MediaInput` source declared seekable

Today: `FastPlaybackSession.QueueInput` sets `CanSeek = true` because without a seek function
LibVLC reads everything at full speed; the only seek it accepts is to the point where it
already is.
[V] The cause is in `modules/access/imem-access.c`: `STREAM_CAN_PAUSE` and
`STREAM_CAN_CONTROL_PACE` answer "yes" only if the `seek` function exists. **In `master` the
logic is identical**, and LibVLCSharp passes the `seek` function only if `CanSeek` is true.
To test: exact x2/x4/x8, pause, and that the `Seek` "to the point where we already are" is
still enough (LibVLC 4 might attempt different seeks on opening). Also to re-test: read-ahead
without `prefetch-read-size` (row 8 of the table): it keeps the read-ahead short, so as not to
download minutes of stream from the recorder.

### 4.2 `--vout=dummy` crashing on stop

Today: a player that reads a stream without showing it gets a memory output instead
(`VlcDiscardOutput` for the resolution probe, the callbacks of `FrameCapturePlayer`), because
with LibVLC 3 `--vout=dummy` crashes on stop. The export instance
(`VlcEngine.CreateExportInstance`) passes `--vout=dummy`, but with `sout` the video output is
not created.
[V] The `dummy` module still exists (`modules/video_output/vdummy.c`). [N] The crash: it is
runtime behavior, nothing can be derived from the sources. To re-test; meanwhile the rule
stays.

### 4.3 Stop from the UI thread

Today: the native `Stop()` blocks, and if the video output is being created the wait becomes
circular (Stop waits for the video output, the video output waits for the window, that is
the UI thread). `VlcEngine.StopAndWait` avoids it: from the UI thread it has a pool thread run
`Stop()` and waits for it with a wait that lets messages between windows through. Live view
does not wait on the UI thread at all (`CameraService.StopStreamAsync`). The playback commands,
instead, are synchronous, and some run on the UI thread: in `RecordingsView`,
`StartPlaybackAsync`, `StopPlayback`, `StartTogetherAsync`, `LeaveTogether`,
`ShutdownPlayback` and the seek at x1 (which reopens the session when going back before its
start); the long ones go through `RecordingPlaybackViewModel.RunCommandAsync`, which runs them
on the pool.

[V] In 4 `Stop()` no longer blocks. [D] The risk, however, moves rather than disappears:
`StopAndWait` will have to wait for `Stopped`, and whoever waits for it synchronously on the
UI thread (`StopAsync().Wait()`) recreates the same circular wait if closing the video output
needs the window. The rule becomes: **never wait for `Stopped` on the UI thread**, unless the
wait lets the window messages through as today's does, re-tested on 4.
Consequences for the code, all [D]:

- `CameraService.StopStreamAsync` → `StartStream` waits for the stop `Task` of the same channel
  before opening the new session. If `StopAndWait` returned as soon as `Stop()` does, that
  `Task` would complete **before** the TEARDOWN: duplicate sessions on the same channel,
  exactly what the mechanism has to prevent.
- `PlaybackService.StopSessions` uses `_transition` to ignore the events of the internal stop:
  with the asynchronous stop, `Stopped` arrives when `_transition` is already back to false,
  and the interface receives a spurious "stopped". Also, `Stop()` immediately followed by
  `Play(media)` no longer guarantees the order (row 9 of the table).
- `MultiPlaybackService.StartSlots` closes all the sessions and then waits a fixed
  `SessionReleaseMs` (200 ms): it has to be tied to the real `Stopped`.
- `ClipExportService.StopPlayer`: the MP4 is complete only once the muxer is closed; `Complete`
  reads the file size after `StopPlayer`, which in 4 has to mean after `Stopped`.

To test: time between `Stop()` and `Stopped`, and that the TEARDOWN is on the wire before
`Stopped`.

### 4.4 Counters updated once a second, `ReadBytes` at zero with RTSP

[V] In 3.0.x the statistics are recomputed every 250 ms (`src/input/input.c`, fixed value); in
`master` the interval is the `stats-min-report-interval` option, 250 ms by default. I did not
find in the sources the cause of the roughly one-second cadence observed in the app.
[D] `ReadBytes` probably stays at zero: live555 is still a module that reads the network by
itself, without going through the layer that counts the bytes read (this is why
`VlcEngine.ReadCounters` takes `DemuxReadBytes`).
To test with the performance test: actual cadence, `DemuxReadBytes`, noise-floor threshold for
lost frames (today 2%, `PerformanceTest.LostBorderlinePercent`), and whether the new
`LatePictures` is worth using. The fields are `ulong` (row 21).

### 4.5 `:no-audio` per media

Today: every live channel except the one being listened to is opened with `:no-audio`
(`VlcEngine.CreateLiveMedia`), and LibVLC lists the audio track anyway: this is how
`VlcEngine.HasAudioTrack` tells `CameraPanel` whether to show the audio button.
[V] The `audio` option still exists. [N] Whether with `:no-audio` the track still appears in
`player.Tracks(TrackType.Audio)`: to test; if it does not appear, the detection has to be
redone (for example with a null selection instead of `:no-audio`: `Unselect(TrackType.Audio)`).

### 4.6 Global `--vout` option ignored

[V] Explained and bound to change: see §3.1. To test: global `--vout=…` and `--dec-dev=…` with
`VideoView`, which in 4 would make possible the comparisons between video outputs that are
impossible today. Beware of the flip side: [D] in 4 the `--vout=dummy` of the export instance
(`VlcEngine.CreateExportInstance`) would take effect also on a player attached to an HWND, if
that instance were ever shared.

### 4.7 Calls to the player from inside an event

[V] In 4 the events are called **with the player lock held** ("All callbacks are called
with the player locked", `vlc_player.h`), and the libvlc functions take the same lock
(for example `libvlc_media_player_set_rate`). LibVLCSharp forwards the events directly, without
switching thread. [D] A call to the player from inside an event handler deadlocks.
There is one case in our code: `PlaybackService.EnsureInitialized`, handler of `Playing`, calls
`_player.SetRate(Rate)`. The other handlers already go through `Task.Run` or do not touch the
player.

### 4.8 Other points

- **End of the live stream and reconnection** (row 12). Today `EndReached` → `ScheduleReconnect`.
  In 4: unrequested `Stopped` → reconnection; `_stoppedChannels` already tells intended stops
  apart. To test: the sequence of events when an RTSP stream drops (only `Stopped`? `Error`
  and then `Stopped`?), so as not to count two attempts.
- **End of the export** (`ClipExportService`): today `EndReached` = `Completed`. It has to be
  redefined and re-tested together with the rule "never Stop from the event thread"
  (`ClipExportService.Complete` runs the stop on the pool).
- **`set_media` opens the media** (row 9): to test that `player.Media = media` does not open an
  RTSP session before `Play` (it matters for the devices' session cap).
- **Orphan windows**: a `Play` on a player whose `VideoView` is gone makes VLC open windows of
  its own (`CameraService._stoppedChannels`, `TileLifetime.Retire`).
  [V] In 4 `set_hwnd(NULL)` sets `window=any`; the behavior has to be re-tested.
- **Exact position in fast mode** (`VlcEngine.GetTimeMs` + `FastPlaybackSession.FirstFrameTime`,
  in `PlaybackService.PositionSeconds`): [V] in 4 there is `WatchTime`, which gives times taken
  from the output instead of from the demux (in 3 the time was updated about every 250 ms and
  lagged behind the output). It could improve the synchronization between channels; it is not
  needed to migrate.
- **Memory and threads per stream** (250 MB and 40 threads per main stream), `--avcodec-threads=2`,
  `--network-caching`: all measurements to be redone.

---

## 5. Preparation with LibVLC 3

Steps §5.1, §5.3, §5.4 and §5.6 are in the code; §5.2, §5.5 and part of §5.1 and §5.7 remain.
The estimates are for what remains, for one person who knows the code, manual testing included.

### 5.1 Stops in a single place

**In the code.** Every stop goes through `VlcEngine.StopAndWait(MediaPlayer)`, which returns
once the session is closed (TEARDOWN sent) and, from the UI thread, has a pool thread run the
native `Stop()` (§4.3). On migration day only its body changes: call `Stop()`, check the
return value (an "empty" stop never raises `Stopped`, row 10) and wait for `Stopped` with a
timeout. Its callers do not see which of the two ways is underneath.

**Still to do — medium (1-2 days)**, needed only if the re-test of §4.3 shows that waiting for
`Stopped` on the UI thread deadlocks: an asynchronous counterpart of `StopAndWait`, and playback
commands that never wait on the UI thread.

Where:

- `PlaybackService`: `StopSessions`, `StopCore`, `Stop`, `PlayCore`, `SetRateCore`, `SeekCore`,
  `ResumeCore`, `Dispose` — the commands become asynchronous, the synchronous public `Stop`
  disappears.
- `RecordingsView.xaml.cs`: the calls made on the UI thread — `_playback.Stop()` in
  `StartPlaybackAsync`, `StopPlayback` and `StartTogetherAsync`; `_playback.Play` in
  `StartPlaybackAsync`; `_playback.Seek` at x1 in `PositionBar_SeekRequested` and `ScanTick`;
  `_multi.Prepare` in `StartTogetherAsync`; `_multi.Stop()` in `LeaveTogether`;
  `ShutdownPlayback`.
- `MultiPlaybackService`: `Stop` (which disposes the channels' services in parallel and waits
  for all of them), `Prepare`, `StartSlots` (drop the fixed pause `SessionReleaseMs`).
- `ClipExportService.Stop`, which `ShutdownPlayback` reaches on the UI thread through `Dispose`.

`CameraService` needs nothing: its stops already run off the UI thread (`StopStreamAsync`,
`ScheduleReconnect`, `Dispose` from the closing teardown, `ProbeResolutionAsync` from the
resolution detection). `FrameCapturePlayer` has no video window, so the circular wait of §4.3
does not concern it.

### 5.2 Stream state and end of stream as our own concepts — small-medium (1 day)

An adapter of the player events that publishes four outcomes: *started*, *ended on its own*,
*stopped by us*, *error*. Today it derives them from `Playing` / `EndReached` / `Stopped` /
`EncounteredError`; in 4 from `Playing` / `Stopped` (requested or not) / `EncounteredError`.
Along with it: our own state `enum` instead of `VLCState`, and no calls to the player from
inside a handler (§4.7).

Where:

- `CameraService.CreatePlayer` (the four handlers; `_stoppedChannels` is already half the work).
- `PlaybackService.EnsureInitialized` (handlers; move `_player.SetRate(Rate)` out of the
  `Playing` handler), and the uses of `VLCState` in `IsPaused`, `IsActive`, `HasEnded`,
  `ResumeCore`, `SeekCore`, `StopSessions`.
- `ClipExportService.EnsureInitialized` and `StopPlayer` (`VLCState`).

### 5.3 A single place for `LibVLC`, `Media` and options

**In the code.** `VlcEngine` is the only place where `Core.Initialize`, `new LibVLC(…)`,
`new Media(…)` and the option names appear:

- `Initialize()` (called by `App.OnStartup` and by each method below);
- instances: `CreateLiveInstance(extraOptions)` (the options of the `CAMELOTVIEW_VLC_ARGS`
  variable, read by `CameraService.Initialize`), `CreatePlaybackInstance`,
  `CreateExportInstance`, `CreateCaptureInstance`;
- media, named after the meaning and not the option: `CreateLiveMedia(libVlc, url, audio,
  hardwareDecoding)`, `CreateProbeMedia`, `CreateCaptureMedia`, `CreateRecordingMedia`,
  `CreateFastRecordingMedia(libVlc, MediaInput)`, `CreateExportMedia(libVlc, url, fastInput,
  mux, outputPath)`.

On migration day `new Media(libVlc, …)` → `new Media(…)`, `:avcodec-hw=none` → `:no-hw-dec`
and the removal of `:prefetch-read-size` are changed in this one file; the `libVlc` parameter
of the media methods becomes unnecessary.

VideoLAN's recommendation is a single `LibVLC` instance per application (LVS-DOC,
`best_practices.md`); we have up to five (live view, single playback, multiple playback,
export, frame capture), with different global options. **It is not worth unifying them now**:
with LibVLC 3 `--vout=dummy`, `--aout=dummy` and `--no-audio` apply per instance and the risk
of regression is real. On 4 the decision is taken in `VlcEngine`, together with ownership:
today each service disposes the instance it was given.

### 5.4 Time and seek behind two methods

**In the code.** `VlcEngine.GetTimeMs(player)` and `VlcEngine.SeekMs(player, ms)`, used by
`PlaybackService.PositionSeconds` and `SeekCore`. On migration day they convert from and to
microseconds, which avoids the silent factor-of-1000 error (row 14) that the compiler does not
report.

### 5.5 A single control that wraps `VideoView` — medium (1 day, plus testing)

Our own control (for example `VideoSurface`) containing the `VideoView`, the overlaid content
as a property, and two methods `Attach(…)` / `Detach()`. The views and the public signatures
of the services stop naming LibVLCSharp types.

Where:

- `CameraPanel.xaml` (1 `VideoView`, `VideoPlayer`, with the overlay `OverlayGrid`) and
  `.xaml.cs` (`Attach`, `Detach`, `SetOverlayVisible`, field `_mediaPlayer`, alias
  `VlcMediaPlayer`).
- `RecordingsView.xaml` (5 `VideoView`s: `PlaybackVideo`, `MultiVideo0`-`MultiVideo3`) and
  `.xaml.cs` (field `_multiVideos`; assignments of `MediaPlayer` in `ShutdownPlayback`,
  `StartPlaybackAsync`, `StopPlayback`, `StartTogetherAsync`, `LeaveTogether`).
- Signatures that expose `MediaPlayer`: `CameraService.CreatePlayer` and `StartStream`,
  `PlaybackService.Player` and `EnsurePlayer`, `MultiPlaybackSlot.Player`.
- `MainWindow.xaml.cs`: `Window_Closing` (detaching the tiles, loop over `OwnedWindows`);
  `TileLifetime` (`Retire`: stop, then detach).

It is not needed for the first phase (the `VideoView` does not change): it is needed for the
second, where it allows replacing the inside with `Image` + `D3DImage` without touching the
views. Everything that goes through the overlay has to be re-tested: click, double click,
drag, menu, full screen, closing.

### 5.6 Tracks and statistics in one place

**In the code.** `StreamCounters` (in `PerformanceTest.cs`) is our own type, and the three
reads sit next to each other in `VlcEngine`: `ReadCounters` (media statistics), `HasAudioTrack`
(presence of the audio track), `VideoSizeFromTracks` (video size from the tracks). On
migration day those three functions are rewritten (rows 18, 19, 21). The other size read,
`probePlayer.Size(…)` in `CameraService.ProbeResolutionAsync`, keeps its signature (row 20).

### 5.7 Tests to re-run

**In the repository.** The interface tests (`CamelotView.UiTests`) start the real program, with
LibVLC, against a fake recorder on 127.0.0.1, and drive live view, layouts and recordings
(playback at x1 and in fast mode, seeks, several cameras together, export, snapshot). At every
close the driver checks that the program exited by itself with code 0, that every RTSP session
received its TEARDOWN (and that after a fast playback the client read until the recorder fell
silent), and that no LibVLC video window was left outside the tiles. On migration day they are
the first check of the stop, of the fast source, of export and snapshot, and of the orphan
windows.

**Still to do — small (half a day).** What the fake recorder does not reproduce has to be tried
on real devices: a written list with one case for each item in §4 (see §6, point 3). With the
list ready, a nightly tried in a separate folder gives the answer in an hour instead of a week
of surprises.

---

## 6. What has not been verified

1. **Nothing has been run.** All of §2 comes from reading the `master` sources, which may
   still change before the release.
2. That the LibVLC 4 nightlies for Windows contain the live555 module (RTSP) and that our
   use of RTSP over TCP works as it does today.
3. All the runtime behaviors in §4: pace of the custom source, crash with `--vout=dummy`, stop
   timing and TEARDOWN, statistics cadence, audio track with `:no-audio`, sequence of events
   when a stream drops, snapshot readable right away, session opened at `set_media`.
4. That `:no-hw-dec` and `:dec-dev=none` work as per-media options.
5. The `sout` chain to MP4 on LibVLC 4 (valid file, `moov` index on close).
6. Sharing a Direct3D 11 device among several players: allowed by the API, with no examples
   or statements of support; performance and memory saving unknown.
7. The details of the Direct3D 11 → Direct3D 9Ex → `D3DImage` bridge (type of shared handle,
   formats, synchronization): known from practice, not verified here against a source.
8. The comments on the LibVLCSharp issues (no. 342, 607 and others) and the VideoLAN forum
   discussions on Direct3D 11: not readable (login required or anti-bot protection).
9. The unofficial package `LibVLC4Sharp.WPF`: only its listing page was seen.
10. A release date: no source gives one.
