# Changelog

All notable changes to this project are listed here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow
[Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.1.1] - 2026-12-10

### Fixed
- With two monitors at different scales (for example 150% and 100%) the bar of a tile, with
  name, state and buttons, could be drawn in another point of the window or disappear, and
  take the clicks of what was under it. It now stays over its video.
- On a monitor at a scale different from the main one, the menu of a tile (right click) was
  drawn at the scale of the main monitor: one and a half times too large at 100% next to
  150%, while its submenu had the right size.

## [0.1.0] - 2026-12-03

First public version. What the program does at this point:

### Live view
- Several cameras at once, with selectable layouts that can be saved by name,
  single-camera view with return to the previous layout, full screen and kiosk start.
- "Layouts" page: custom layouts built from a catalogue of shapes (uniform grids, and one
  or two large tiles with the others around them, for normal and wide screens), with the
  camera of each tile chosen one by one. The page also decides which layouts sit in the
  live bar (up to six, the others under "More") and in which order; Ctrl+1…9 switches
  between them. Any layout can be deleted, the built-in ones too, except the last one
  left; deleted built-in layouts come back with "Restore built-in layouts". When the
  layout on screen is deleted, the live view shows the first one of the bar.
- Automatic reconnection; every RTSP session is closed with TEARDOWN on exit.
- Changing layout or swapping two tiles keeps the streams that stay on screen: only the
  cameras that enter or leave the view are connected or disconnected.
- Enlarging one camera keeps the other streams open in the background for a minute, so
  going back to the previous layout shows them at once.
- Per-channel choice between the recorder and a direct connection to the camera.
- Main or secondary stream chosen automatically from the size of the tile.
- Audio listening on one channel at a time, when the stream carries audio.

### Motion
- Motion events read from the ONVIF metadata track of the devices
  (`MotionAlarm`/`State`, and `CellMotionDetector`/`IsMotion` as the standard
  describes it), with a frame-comparison fallback.
- Optional sound alert, built-in or from a WAV file, with volume and minimum interval.

### Recordings
- Search by day and channel with a timeline, list of intervals, CSV export.
- Playback with seek and snapshots, at normal speed and at x2, x4 and x8.
- Up to four channels played together, kept in sync.
- Export of a clip to MP4 without re-encoding.
- The position bar and the day bar can be read and driven by screen readers.
- `--output-dir <folder>` saves exports and snapshots there under their default names,
  without the "Save as" dialog and without copying to the clipboard.

### Recorder
- Read-only Device page: network, time, disks, channels, recording schedules,
  motion settings, users.
- First-run wizard and connection test that say why a connection fails, check the
  video addresses and judge the firmware version.
- "Refresh from recorder" brings in cameras added, removed or renamed on the
  recorder without redoing the configuration.

### Languages
- The interface is in English and Italian. It follows the Windows display language;
  Settings → "Startup and exit" → "Interface language" picks one, and `--lang <en|it>`
  on the command line wins over both. A change takes effect at the next start.
- Counts agree with their noun in both languages ("1 camera", "2 cameras"; "1 telecamera",
  "2 telecamere").
- Exported files follow the interface language: the recordings list CSV (column names,
  recording types, file name `recordings-<day>.csv` or `registrazioni-<day>.csv`) and the
  NVR diagnostics report (`nvr-diagnostics-<time>.txt` or `diagnostica-nvr-<time>.txt`).

### Configuration
- Settings are written to a temporary file and then swapped in, keeping the previous file
  as a backup (`config.json.bak`): a power cut while saving no longer loses them. A file
  that cannot be read is recovered from the backup and set aside (`config.json.broken-…`),
  never overwritten. The file carries the version of its format.

### Diagnostics
- Performance test that tells apart frames lost on this PC from data that did not
  arrive from the recorder, cameras or network.
- Log files, crash handler, recorder diagnostics report. The log holds no passwords, serial
  numbers or physical addresses of the devices: it can be attached to a report as it is.

### Package
- A zip for 64-bit Windows with the .NET runtime and the video libraries inside: it is
  extracted and started, nothing is installed. Settings live outside the program folder.

### Known limits
- One recorder per configuration; cameras connected directly use the recorder's
  credentials.
- No audio in recordings.
- A clip is exported one row of the list at a time: an interval chosen by hand cannot be
  exported yet.
- The executable is not signed.
- Developed and tested on a single installation: see "Tested hardware" in the README.
