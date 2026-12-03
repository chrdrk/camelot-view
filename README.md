<p align="center">
  <img src="CamelotView/docs/icon.png" width="128" alt="The Camelot View 101 icon: a castle with cameras in place of the cannons">
</p>

# Camelot View 101

*[Leggi in italiano](README.it.md)*

A Windows desktop viewer for Comelit IP video surveillance systems built on
antsvision hardware (tested on the **Comelit IPNVR116D** NVR). It shows live
multi-camera video from **IPCAM162B** cameras, reacts to the cameras' own motion events, and searches,
plays back and exports the recordings stored on the NVR. It runs on Windows 11.

> **Independent project.** Not affiliated with, endorsed by, or supported by
> Comelit Group S.p.A. or any other manufacturer. All trademarks belong to
> their respective owners and are used here only to identify compatible devices.

## Why this exists

Comelit's own Windows program for these devices is **Comelit View 100**. On the
system this project was written for, it runs on Windows 10 but not on
Windows 11. The web interface of
the devices still opens in a current browser for configuration, but live view
and playback need a plug-in (ActiveX or Flash) that no current browser runs.
The NVR and the cameras themselves still work perfectly well; what is missing
is a way to use them from a current PC. Comelit's current software, CCTV
Manager Pro, is made for its newer product lines and could not be connected to
this NVR.

This project fills that gap using open standards (RTSP, RTP, ONVIF) plus what
could be learned by observing how the devices talk on the local network. If you
own the same hardware, possibly sold under a different brand, it may work for
you too.

## What it does

- **Live view**: several cameras at once, switchable layouts, named layout
  presets, custom layouts built from a catalogue of shapes (uniform grids, or
  one or two large tiles with the others around them) with the camera of each
  tile chosen one by one, automatic reconnection, full-screen kiosk mode. Each channel can
  take its video and motion events straight from the camera instead of the
  NVR, so live view keeps working when the NVR is off.
- **Motion detection** from the events the cameras compute themselves (ONVIF
  metadata track relayed by the NVR), so the PC does no image analysis. A
  frame-comparison fallback is available for devices that publish no events.
- **Sound alert** when motion starts: a built-in sound or your own WAV file,
  with adjustable volume and a minimum interval between alerts.
- **Recordings**: search by day and channel with a timeline, playback with
  seek, also at x2, x4 and x8 speed, snapshots, and export of a clip to MP4
  without re-encoding.
- **Device page**: read-only view of the NVR's status and configuration
  (network, time, disks, channels, recording schedules, motion settings, users).
- **Housekeeping**: interface in English and Italian, first-run wizard, settings UI,
  start with Windows, scheduled daily exit with optional PC shutdown, log files, the NVR
  password stored encrypted for the current Windows user (DPAPI).

## Tested hardware

| Role | Device | Firmware |
|---|---|---|
| NVR | Comelit **IPNVR116D** (16 channels, OEM antsvision) | `V1.2.2_170928` |
| IP cameras | Comelit **IPCAM162B** (OEM antsvision) | `V3.1.20170907` |
| IP cameras | Comelit **IPCAM168A** (OEM antsvision) | `V3.0.20170209` |

Everything in this repository was developed and verified against this one
installation. It belongs to Comelit's **100 series**, the family served by the
*Comelit View 100* program (last release 2.0, May 2019), which according to
Comelit is not guaranteed to work on anything newer than Windows 7. Comelit
lists 67 models for it (recorders IPNVR1xx and AHDVR1xx, cameras
IPCAM1xx and IPPTZ1xx): that is the hardware this project is meant for.

How much of it is expected to work, in three levels:

- **Tested**: the three devices above.
- **Same interface in the firmware**: the recorders of the 2017-2018 line (models
  ending in D, E or F, and the AHDVR1xx). Their firmware packages contain the
  same web interface and video addresses; IPNVR125D ships the very same file as
  IPNVR116D. Compared on the files, not on real devices.
- **Live view only**: the 2015-2016 recorders (IPNVR104B, 108B, 116B, 116C, 125A).
  Same video addresses, but a different web interface: recordings and the device
  page are not expected to work.

With a recorder the camera model does not matter. Details and the full list are
in [COMPATIBILITY.md](CamelotView/COMPATIBILITY.md).

Live view should also work with any NVR or camera that serves H.264 over RTSP:
the app ships URL presets for Hikvision, Dahua, Reolink, Uniview, TP-Link,
Foscam, Axis and Vivotek, taken from the manufacturers' documentation and
**not tested on real hardware**. Recordings, the device page and automatic
channel discovery work only with the Comelit/antsvision NVR. See
[COMPATIBILITY.md](CamelotView/COMPATIBILITY.md).

## How it talks to the devices

| What for | Using | Whose it is |
|---|---|---|
| Live video | RTSP and RTP, H.264 video | Open standards; only the shape of the URLs is the vendor's |
| Motion events | ONVIF metadata track inside the RTSP stream | ONVIF standard |
| Recording search, Device page, channel list | The recorder's HTTP/JSON interface, the same one its web page uses | Vendor-specific, undocumented |
| Recording playback and export | RTSP | Standard; only the shape of the URLs is the vendor's |
| Fast playback and fast export | RTSP carrying the video in a vendor container (`AntsComb`) | Vendor-specific, undocumented |

The vendor-specific parts were worked out by observing the traffic between the
devices and their clients, and are described in
[docs/PROTOCOL.md](CamelotView/docs/PROTOCOL.md) so that anyone can check
or reuse them. The app **does not use** the protocol the recorder uses to pull
video from the cameras, nor the vendor's cloud link, and it **does not contact
any Internet service**: it only talks to the addresses you give it, on the
local network.

## Requirements

- Windows 11, 64-bit, where it is developed and tested. It is expected to run on
  Windows 10 as well, but that is untested, and Microsoft no longer supports .NET on
  Windows 10.
- The NVR reachable on the local network, with a user name and password.

## Download and run

Download `CamelotView-<version>-win-x64.zip` from the
[Releases](https://github.com/chrdrk/camelot-view/releases) page, extract it wherever
you like and start `CamelotView.exe` in the `CamelotView` folder. Nothing is installed
and nothing else is needed: the package carries the .NET runtime and the video
libraries.

On first start a wizard asks for the NVR address and credentials. Settings are
kept in `%LocalAppData%\CamelotView\config.json`, logs in
`%LocalAppData%\CamelotView\logs`: they are outside the program folder, so a newer
version extracted anywhere finds them.

- **The program is not signed.** The first time, Windows may show "Windows protected
  your PC": choose "More info", then "Run anyway". To check that the file is the one
  published here, compare the output of
  `certutil -hashfile CamelotView-<version>-win-x64.zip SHA256` with the `.sha256`
  file next to the zip.
- **To remove it**: if you turned on "Start Camelot View 101 when you sign in to
  Windows", turn it off in Settings first (it is a shortcut that points to the program
  folder); then delete the folder. Settings and logs go away by deleting
  `%LocalAppData%\CamelotView`; snapshots and clips are yours and stay in
  `Pictures\CamelotView` and `Videos\CamelotView`.
- **If you move the folder**, turn that same setting off and on again, so that the
  shortcut points to the new place.

The licenses of the libraries inside the package are in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Build from source

It needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and
nothing else.

```
git clone https://github.com/chrdrk/camelot-view.git
cd camelot-view
dotnet build CamelotView/CamelotView.sln -c Release
CamelotView\CamelotView\bin\Release\net10.0-windows\CamelotView.exe
```

The package of the Releases page is made with
`dotnet publish CamelotView/CamelotView/CamelotView.csproj -p:PublishProfile=win-x64`,
which writes the zip and its SHA-256 in `artifacts/release`.

| Key | Action |
|---|---|
| F1 / F2 / F3 / F4 / F5 | Live / Recordings / Settings / Device / Layouts |
| Ctrl+1 … Ctrl+9 | In live view, the layouts of the bar, in their order |
| F11 | Full screen on and off |
| Esc | Leave full screen |

Start directly in full screen with `--fullscreen` (or `--kiosk`). With `--verbose` the log
file also carries the detail needed to investigate a problem. `--config <file>` uses
another configuration file instead of the usual one; if the file does not exist the
first-run wizard starts. `--log-dir <folder>` writes the log files there instead of the
usual folder. `--output-dir <folder>` saves exports (recordings list, clips) and snapshots
there under their default names, without the "Save as" dialog and without copying to the
clipboard. `--lang <en|it>` sets the interface language for that start, whatever Settings
say (`--lang auto` follows Windows).

## Good to know

- **The interface is in English and Italian.** It follows the Windows display language;
  Settings → "Startup and exit" → "Interface language" picks one, from the next start. The
  technical documentation is in English.
- **Few simultaneous connections.** These devices accept only a handful of RTSP
  sessions at a time (about five). The app runs as a single instance and always
  closes its sessions on exit; other clients connected at the same time count
  against the same limit.
- **Use it on a network you trust.** The devices authenticate RTSP with Basic
  authentication, so the credentials cross the network unencrypted.
- **The app only reads from the NVR.** It never changes the device
  configuration.
- **Not there yet**: more than one NVR, cameras with credentials different
  from the NVR's, audio in recordings.

## Documentation

- [docs/PROTOCOL.md](CamelotView/docs/PROTOCOL.md): how the devices
  communicate (RTSP, the ONVIF metadata track used for motion, the NVR's
  HTTP/JSON interface, ports, firmware quirks), and what is standard versus
  vendor-specific.
- [COMPATIBILITY.md](CamelotView/COMPATIBILITY.md): RTSP URL presets by
  manufacturer.
- [tools/](tools/): two read-only Python diagnostic scripts, one that prints
  motion events from a channel's metadata track and one that queries the NVR's
  HTTP interface.

## Contributing

Reports from other devices are the most useful contribution: brand, model,
firmware version, RTSP paths and what works or does not. The checklist is at the
end of [docs/PROTOCOL.md](CamelotView/docs/PROTOCOL.md). Before posting
logs or network captures, remove passwords, serial numbers and public IP
addresses.

If you work on the code, [CLAUDE.md](CLAUDE.md) has the project structure and
the technical rules that must not be broken (the devices' session limit, how
video streams are stopped, tests and build warnings). The same file serves as
instructions for coding assistants.

## Legal notes

- The protocol notes come from observing network traffic and querying devices
  on the author's own network, for the purpose of interoperability. No firmware
  or other manufacturer material is included in this repository, and none
  should be contributed.
- Comelit, antsvision, ONVIF and the other names mentioned are trademarks of
  their respective owners, used only to identify the devices.
- Video playback uses [LibVLC](https://www.videolan.org/vlc/libvlc.html) and
  [LibVLCSharp](https://github.com/videolan/libvlcsharp), both under the
  LGPL 2.1 or later.
- The view models use the
  [.NET Community Toolkit](https://github.com/CommunityToolkit/dotnet) (MVVM), under the
  MIT licence.

## License

[MIT](LICENSE). It covers the code and the documentation of this repository.
LibVLC and LibVLCSharp are downloaded as NuGet packages when building and keep
their own licence (see the legal notes above).
