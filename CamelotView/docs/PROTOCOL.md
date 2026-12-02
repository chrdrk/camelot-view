# NVR / camera protocol — technical notes

Documentation of how the NVR and the cameras used by Camelot View 101 behave on the
network, derived from **traffic observation** and from querying the devices on the
local network. It is for anyone who wants to understand how the app talks to the
hardware, adapt it to other devices, or contribute specifications of different
models.

> **Nature of the specifications.** The transport layer is entirely based on
> **open standards** — RTSP (RFC 2326), RTP (RFC 3550), SDP (RFC 4566) and
> **ONVIF** (public specifications on [onvif.org](https://www.onvif.org)). The
> only proprietary parts are some firmware conventions (RTSP URL paths, ports,
> a quirk in the motion events): they are documented here as observation of the
> device's behavior, for interoperability purposes.
> No firmware content is included or redistributed.

---

## 1. Reference devices

| Role | Model / firmware |
|---|---|
| NVR | Comelit **IPNVR116D**, firmware `V1.2.2_170928` (OEM antsvision) |
| IP cameras | Comelit **IPCAM162B** (OEM antsvision), firmware `V3.1.20170907`, and **IPCAM168A**, firmware `V3.0.20170209` (each read on one camera) |

The NVR and the cameras are on the **same LAN** (not behind an isolated PoE
subnet). The cameras are standalone devices with their own IP, RTSP stream
and ONVIF service; the NVR aggregates them.

### Motion detection architecture

Motion detection is computed **on board each camera** (`smart_motion` engine
in the firmware), not by the NVR. The camera publishes its own events via
ONVIF; the NVR **receives them and re-exposes them** on its own channels. Motion
can therefore be read either directly from the camera or (as Camelot View 101
does) from the NVR, where it is already labeled per channel.

```
Camera  ──(ONVIF/RTSP)──►  NVR  ──(RTSP metadata)──►  client
  smart_motion                  aggregates/forwards             (app)
```

---

## 2. Port map

### NVR
| Port | Service |
|---|---|
| 80 | Web server `NVRDVRIPC` (HTTP) — **no** ONVIF `device_service` on this port (404) |
| 554 | RTSP (**Basic** auth) |
| 8081 | HTTPS (nginx) — web management interface |
| 8082 | ONVIF service (gSOAP): `/onvif/device_service` |
| UDP 3702 | WS-Discovery: answers the ONVIF search and declares port 8082 |

### Cameras
| Port | Service |
|---|---|
| 80 | Full ONVIF `device_service` + HTTP |
| 443 | HTTPS |
| 554 | RTSP (**Basic** auth) |

The NVR has an ONVIF service on port **8082**, not on 80 where one usually looks for it. It is found with the standard ONVIF search
(WS-Discovery, `Probe` request to `239.255.255.250:3702`), which both the NVR and
the cameras answer. The answers tell them apart like this:

| | NVR | Cameras |
|---|---|---|
| Declared address | `http://<ip>:8082/onvif/device_service` | `http://<ip>/onvif/device_service` |
| `Profile/…` scope | `Streaming` and **`G`** (recordings) | `Streaming` only |
| `name/…` scope | device name | name given to the camera |
| `type/…` scope | `video_encoder`, `audio_encoder`, `ptz`, `Network_Video_Transmitter` | the same: does not distinguish |

The commercial model does not appear (`hardware/…` is `1` on the NVR and repeats the name on the
cameras). `GetServices` on the NVR answers without credentials and lists, version 2.21:
Device, Network, Security, System, Media, PTZ, Imaging, Events, **Replay, Search,
Recording**. `GetSystemDateAndTime`, on the other hand, asks for credentials (401), against the standard.

Read-only test of 2026-11-30 on the NVR (firmware 1.2.2), with the credentials in the
message (WS-UsernameToken, password in digest form):

| Call | Outcome |
|---|---|
| `GetDeviceInformation` | answers: manufacturer `-`, model `1`, firmware `1.2.2`, plus a non-standard field `AntsDeviceGroup`. The commercial model is not here either |
| `GetRecordings` | answers: the recorded intervals of the **last 24 hours** of all channels, main stream only, video track only. Identifier `recording_<channel>_<stream>_<start>_<end>` (seconds since 1970, UTC) |
| `GetRecordingSummary` | empty answer |
| `FindRecordings` | empty answer, no search identifier |
| `FindEvents` with a time interval (topic `tns1:RecordingHistory/Recording/State`) + `GetEventSearchResults` + `EndSearch` | **works**: returns the recorded intervals in the requested period, cut at the start of the period. It ignored the filter on the recording (it answered for all channels) |
| `GetReplayUri` | answers with `rtsp://<ip>:554/recording?ch=…&stream=0&start=…&stop=…`: the same address as in §5b, with the times in the device's local time |

So a search of the recordings by period also exists through the standard
(`FindEvents`), and the playback address that the program builds by hand is the one
the device itself declares. Caveats: tested on a single period (the last 10 hours) and
without comparing the result with `frmFlashVideoQuery`; time zones are handled
inconsistently (the recording in progress appears to end one hour in the future, `EndSearch`
returns local time marked as UTC); one of the calls of the first test added
an entry to the online users, the event search did not (which one was not isolated). **Not
verified** whether recorders with a different firmware have the same service.

---

## 3. RTSP

### Authentication

**HTTP Basic**, not Digest. The challenge returned by the server is:

```
WWW-Authenticate: Basic realm="@"
```

Header to send:

```
Authorization: Basic <base64("username:password")>
```

### Stream URLs (antsvision firmware convention)

| Stream | URL |
|---|---|
| Main (H.264, ~1080p) | `rtsp://<ip>:554/ch{NN}.264` |
| Sub stream (H.264, ~360p) | `rtsp://<ip>:554/ch{NN}_sub.264` |

`{NN}` = 2-digit channel number (`01`, `02`, …). On single cameras the
channel is always `01`. Verified by querying a camera directly
(2026-11-26): same paths, same SDP with the metadata track, same
credentials as the NVR, and the motion events have the same format
(`tns1:VideoSource/MotionAlarm`, `State="true"`, `VideoSourceToken` always
`VideoSource01`). The event's `UtcTime` is not reliable: it is the camera's
local time, not UTC, and the firmware does not follow the switch between daylight saving
time and standard time even with NTP configured (at the end of November it was still one hour ahead).
A client must timestamp the events with its own clock. There is also a proprietary parameter `?MediaType=3`
observed in the traffic of the official app, but it is **not necessary**: the metadata
track is present without it too.

### Tracks (SDP)

The `DESCRIBE` of any `ch{NN}.264` returns **two** media: the video and
an ONVIF metadata track.

```
m=video 0 RTP/AVP 96
a=rtpmap:96 H264/90000
a=control:?ctype=video

m=application 0 RTP/AVP 106
a=rtpmap:106 vnd.onvif.metadata/90000
a=control:?ctype=app106
a=sendonly
```

To receive **only** the motion without downloading/decoding the video, do a
`SETUP` of the metadata track alone:

```
SETUP rtsp://<ip>:554/ch{NN}.264?ctype=app106 RTSP/1.0
Transport: RTP/AVP/TCP;unicast;interleaved=0-1
```

### Keep-alive

The `Session` header of the `SETUP` carries `timeout=60`. Without traffic the session
is closed after 60s: a periodic `GET_PARAMETER` (Camelot View 101 sends it
every 25s) is needed to keep it alive.

---

## 4. ONVIF metadata track (motion events)

### Transport

RTP over TCP **interleaved** (RFC 2326 §10.12). On the RTSP socket these alternate:

- **Interleaved frames**: `'$'` (0x24) + channel (1 byte) + length (2 bytes
  big-endian) + RTP packet. The metadata is on interleaved channel `0`.
- **RTSP responses** (e.g. acks of the `GET_PARAMETER`): they start with `RTSP/1.0`.

A client must **demultiplex** the two streams on the same socket.

The RTP payload (after the 12 bytes of standard header) is XML:
`<tt:MetadataStream>` documents.

### Event format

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

The program also reads the other form ONVIF provides for motion, the topic
`tns1:RuleEngine/CellMotionDetector/Motion` with the field `IsMotion` instead of `State`.
It **has never been seen** in the metadata track of the devices tested: it is read as the
standard describes it, with other firmwares in mind. Anyone who meets it on a real device is
asked to report it.

### ⚠ Firmware quirk: there is no "motion ended" event

Behavior **observed and verified**: the firmware sends repeated
`State="true"` events while motion is active, but **never sends**
`State="false"` when motion ends (in the captured traffic: 25 events, all
`true`, zero `false`). When motion stops, the track simply
stops transmitting.

Consequence for a client: it cannot wait for the transition to `false`. An
**auto-reset timeout** has to be implemented — if no new `true` arrives within N
seconds (Camelot View 101 uses 4s), motion is considered over.

Note: the `VideoSourceToken` (`VideoSource05`…) does not always match the RTSP
channel number. It is better to attribute the event to the **channel of the RTSP
session** (the session `ch03.264` concerns channel 3), not to the token in the document.

---

## 5. ONVIF SOAP (configuration, on the cameras)

The cameras expose a full ONVIF `device_service`:

```
POST http://<ip-camera>/onvif/device_service
Content-Type: application/soap+xml; charset=utf-8
```

Available services (namespaces in the response): `device`, `media`, `events`,
`imaging`, `ptz`, `analytics`.

### SOAP authentication

WS-UsernameToken with **PasswordDigest**:

```
Digest = Base64( SHA1( Nonce + Created + Password ) )
```

(`Created` in UTC ISO-8601 format, `Nonce` 16 random bytes, base64.)

### Reading the motion detection zone

The motion rule is an ONVIF `CellMotionDetector`. The token of the
analytics config is obtained from `GetProfiles` (e.g. `VideoAnalyticsCfg01`), then:

```
POST http://<ip-camera>/onvif/Analytics
<tan:GetRules>
  <tan:ConfigurationToken>VideoAnalyticsCfg01</tan:ConfigurationToken>
</tan:GetRules>
```

Response (real example):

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

- **`ActiveCells`** is a base64 bitmap of the grid of active cells (on the
  test device: 128 bits = 16×8 grid). A bit set to 1 = monitored cell.
  Decoding it tells exactly which portion of the image detects
  motion. It can be **rewritten** (via `ConfigureRules`/`ModifyRules`) to
  redefine the zone, without using the device's web interface.
- **`MinCount`** = minimum number of cells that must change to declare
  motion. `AlarmOnDelay`/`AlarmOffDelay` in milliseconds.

The camera's friendly name can be read from `GetScopes`
(`onvif://www.onvif.org/name/...`) or `GetDeviceInformation`.

---

## 5b. NVR HTTP/JSON API (configuration without plugin)

The NVR's web interface (port 80, and the same on 8081 HTTPS) is HTML +
jQuery talking to the firmware through JSON calls. The video plugin
(`<object type="application/x-rtspvideopluginv2">`, installer
`rtspvideoplugin2.0.exe` served by the device, NPAPI: no current browser
loads it) is used **only** for live preview, playback, local file browser and
drawing the zones (motion/privacy). All the configuration pages talk
to the API below, so they remain usable without the plugin too, and can be
replicated by a client.

### Transport and authentication

```
POST http://<ip-nvr>/digest/frm<Name>
Content-Type: application/json
{"Type": <int>, "Ch": <int>, "Data": { ... }}
```

(The web UI writes `/goform/frm…` and rewrites it to `/digest/frm…` on the client side.)

1. **HTTP Digest** (RFC 2617, MD5, `qop=auth`) on every request. Challenge
   observed: `realm="antsvision.com"`, `domain="::"`, `opaque`, `stale`.
   Note: the Python library `requests` does not handle this challenge; the
   Digest has to be computed by hand (see `tools/nvr_api_probe.py`).
2. **Login**: `frmUserLogin` with body `{"ip": "<ip>", "username": "…",
   "pwd": "<base64(password)>"}`. The response carries the headers **`S-HASH`,
   `X-HASH`, `C-HASH`**, to be sent back as headers on all subsequent
   requests (the web UI keeps them in `sessionStorage`).
3. Responses: `{"Result": 0, "Data": {...}}` on success,
   `{"Result": -1, "ErrorString": "..."}` on error.

### ⚠ Quirk: sessions accumulate, there is no logout

Every `frmUserLogin` adds an entry to `frmUserOnline` (list of online users)
and **no logout endpoint works**: `formLogoutCtrl` (used by the web UI
as a POST form) answers 404 both on `/goform/` and on `/digest/`. The entries do not
expire in the short term (entries from months earlier were observed). The limit
beyond which login is refused is not known. Rule for a client: **a single login per
operation**, session reuse, closing of the keep-alive socket.

### Verified endpoints (read-only)

| Endpoint | Body | Response (`Data`) |
|---|---|---|
| `frmUserLogin` | see above | `ChanNum`, `DVRType` (5=NVR, 3=IPC, 1=DVR), `SerialNumber`, `HttpPort`, `RTSPPort`, `RTMPPort`, `DVRPort`, `AlarmInPortNum`, `AlarmOutPortNum`, `SupportSmart`, `NVRIp[]`, `SupportZeroChNum` |
| `frmGetPreviewInfo` | `Type:0, Ch:0` | `Channels: [[name, flag, flag, flag], …]` — **real channel names** |
| `frmGetPlaybackInfo` | `Type:0, Ch:0` | `Channels: [[name, flag], …]` |
| `frmNetDevCFG` | `Type:0, Ch:0` | `NetChannelList: [{IP, VideoPort, ProtocolType, Mac, Description, UserName}, …]` — **camera associated with each channel** (empty IP = free channel); `Protocols` (0=Onvif, 1=I8, 21=I8H, 22=Rtsp, 25=SLINK) |
| `frmUserOnline` | `Type:0, Ch:0` | `LoginUserInfoList: [{UserName, LoginTime, LoginIP, IsLocal}]` |
| `frmUserRights_V2` | `Type:0, Ch:0` | array of permissions per channel |
| `frmMotionDetPara` | `Type:0, Ch:<n>` | `MotionDetetion{EnableHandleMotion, MotionSensitive, MotionHandleType}`, `MotionScope` (grid of **18 rows × 22 columns** of 0/1), `AlarmTime` (7 days × 8 time slots), `RelRecordChan`, `RelPreviewChan`, `RelSnapChan`, `PTZ` |
| `frmGetSmartInfo` | `Type:4` | `DiskInfo[]` (other `Type` → error) |
| `frmAlarmInPara` | `Type:0` | `AlarmInCount`, `AlarmOutCount` (Result -1 on the test device) |
| `frmGetHDInfo` | `Type:0, Ch:0` | `HDInfoList: [{HDNo, SataHasDisk, Capacity, FreeSpace (MB), HdStatus (6 = in use), HdRecordStatus}]`. ⚠ `HDNo` is 0 on the second bay too: number by position |
| `frmVideoPlanPara` | `Type:0, Ch:<1-based>` | `RecordMode` (0 none, 1 scheduled, 2 on alarm, 3 scheduled+alarm), `RecordSched` (7 days, **0 = Monday**, × 8 time slots `[hhStart, mmStart, hhEnd, mmEnd]`, `[0,0,0,0]` = empty slot), `PreRecordTime`, `RecordTime`. ⚠ **the response has no `Result` field**, only `Data` |
| `frmDevicePara` | `Type:0, Ch:0` | `DVRName`, `DVRID`, `DiskNum`, `SerialNumber`, `DVRType`, `ChanNum`, `HttpPort`, `HttpsPort`, `RTSPPort`, `AlarmInPortNum`, `AlarmOutPortNum`, `PtzType`, `SupportLocalRes[]`, `CurLocalRes` |
| `GetFactoryInfo` (without the `frm` prefix) | `Type:0, Ch:1` | `SoftwareVersion`, `VersionDescription`, and if present `HardwareVersion`, `SnType`, `WebSite`, `Phone`, `Copyright` |
| `frmNetWorkCap` | `Type:0, Ch:0` | `NetInterfaceCap: [["LAN1", "eth0"], …]` — logical name and **interface name** to pass to `frmNetSetting_multi` |
| `frmNetSetting_multi` | `Type:0, Ch:-1, Data:{"NetworkCardIdx": "eth0"}` | `DVRIP`, `DVRIPMask`, `GatewayIpAddr`, `MACAddr`, `UseDhcp`, `AutoGetDnsAddr`, `DnsServer1IpAddr`, `DnsServer2IpAddr`, `HttpPortNo`, `HttpsPort`, `RtspPort`, `RtmpPort`, `DvrPort`, `wOnvifPort`, `Ex*Port`, `DefaultRoute`, `EnableUPNP`, `EnablePPPOE`, `PPPoEUser`, `PPPoEPassword`, `PPPoEIP`. ⚠ `NetworkCardIdx` must be the **name** (`"eth0"`): with `0`, `"0"` or `"LAN1"` it answers `Result -1 "get local eth cfg fail !"` |
| `frmDeviceTimeCtrl` | `Type:0, Ch:1` | `Time: [year, month, day, hour, min, sec]` — current time of the device (`Type:1` **writes** the time) |
| `frmNetNtpPara` | `Type:0, Ch:1` | `EnableNTP`, `NTPServer`, `TimeInterval` (hours), `TimeZoneType`, `EnableBias`, `TimeOffsetMinute` |
| `mGetParaNetNtp` | `{ch:0, type:0, param:{ip, username, pwd}, data:{}}` | same fields as `frmNetNtpPara` (alternative endpoint of the old `net_ntp.asp` page, lowercase keys) |
| `frmGetTimeZoneCap` | `Type:0, Ch:1` | `TimeZone: [{TimeZoneType, TimeZoneDescribe}]` — 34 time zones, `TimeZoneType` 14 = UTC+00:00 |
| `frmDDSTPara` | `Type:0, Ch:1` | `EnableDST`, `DSTMode`, `DSTBias` (min), `BeginPoint`/`EndPoint` `{Month, WeekNo, WeekDate, Hour, Min}`, `BeginPointByTime`/`EndPointByTime` |
| `frmUserManage` | `Type:0, Ch:0` | `UserInfoList: [{UserName, Priority}]` — 0 administrator, 1 default, 2 operator, 3 normal user, 4 no permissions. No password. (`Type:1` modifies, `Type:2` **deletes**) |
| `frmNetDDNSPara` | `Type:0, Ch:0` | `EnableDDNS`, `HostIndex`, `ServerName`, `ServerPort`, `CheckIPIntervalTime`, `UserName`, `Password`, `DomainName`, `EmailAddress` — ⚠ **returns the password in clear text**: do not show it or log it |
| `frmGetDDNSServiceAbility` | `Type:0, Ch:0` | `ServiceList: [{Index, Describe, ServerName, ServerPort, CheckIPIntervalTime}]` |
| `frmEmailSetting` | `Type:0, Ch:0` | `SenderAddress`, `Password` (in clear text), `EnableSSL`, `SmtpServer`, `SmtpPort`, `RecvArray: [{RecvAddress}]`, `Attachment`, `EnableVerify`. There is no "e-mail enabled" flag: it is inferred from `SmtpServer` being set |

Notes:

- `ChanNum` is **25** on the IPNVR116D (16 physical channels plus virtual channels),
  but only the channels with `IP` set in `frmNetDevCFG` have a camera.
- `AlarmInPortNum` of the **login** is 29 on the IPNVR116D, while `frmDevicePara`
  reports 4 (the real number of terminals): use the one from `frmDevicePara`.
- The web UI writes `/goform/frmXxx` and `Auth_Request` rewrites the URL to
  `/digest/frmXxx` (`config.url.replace("goform","digest")` in `auth_request.js`).

**Not found**: no endpoint exposes the *name* of the commercial model or the
bootloader version number; `GetFactoryInfo` on the test device does not
return `HardwareVersion`, `SnType`, `WebSite`, `Phone` or `Copyright`
(the web UI hides them when they are missing). There is no **logout** endpoint
(`formLogoutCtrl` → 404 both on `/goform/` and on `/digest/`).

### Recording search (`frmFlashVideoQuery`) — verified

Body (schema different from the other endpoints, lowercase keys):

```json
{"type": 0, "content": [1, 3], "date": [2026, 9, 21], "condition": 0, "trig_type": 32767, "data": {}}
```

- `content`: **1-based** channels, at most 4 per request (limit of the web UI).
- `date`: `[year, month, day]` integers.
- `condition`: **0 = any type** among those in `trig_type`; 1 = all types
  together (with the full mask it finds nothing).
- `trig_type`: mask of the types (`0x1` continuous, `0x2` motion, `0x4` alarm,
  `0x8`…`0x4000` smart functions, `0x7FFF` everything).

Response (key `result`, lowercase):

```json
{"result": 0, "data": {"search_result": [
  {"ch": 0, "inquiry_type": 32767, "data": [[1, 0, 17307, 32767], [3, 17307, 17325, 32767], …]}
]}}
```

- `ch` is **0-based**.
- each element of `data` is `[type, start, end, requested_mask]` with start and
  end in **seconds since midnight** (end max 86399); `type` is the mask of the
  segment (1 continuous, 2 motion, 3 continuous+motion).
- `[[0, 0, 0, 0]]` = no recording that day.

Disks: `frmGetHDInfo` → `HDInfoList[{HDNo, SataHasDisk, Capacity, FreeSpace (MB),
HdStatus (6 = in use), HdRecordStatus}]`. Recording schedule: `frmVideoPlanPara`
(`Ch` 1-based) → `RecordMode`, `RecordSched` (7 days × 8 time slots `[hh, mm, hh, mm]`).

### Playback of recordings via RTSP — verified

Derived from the strings of the web plugin (`nprtspvideopluginv2.dll`, extracted with
`innoextract` from the Inno Setup installer `rtspvideoplugin2.0.exe`) and verified
with DESCRIBE/SETUP/PLAY and with LibVLC. **Basic** authentication, like the live view.

| URL | Payload | Notes |
|---|---|---|
| `rtsp://<ip>:554/recording?ch=<N>&stream=0&start=<T>&stop=<T>&rec_inquiry_type=32767` | `H264/90000` (PT 96) | **Used by the app**: plain H.264, `a=range:npt=0-<duration>`, seek with `PLAY Range: npt=<s>-` |
| `rtsp://<ip>:554/recording_comb?ch=…&stream=…&start=…&stop=…&rec_inquiry_type=…[&playback_mode=…]` | `AntsComb/90000` (PT 110) | **Used by the app for x2/x4/x8**: same video, in a proprietary container sent with no speed limit (format below) |
| `rtsp://<ip>:554/playback?ch=<N>&start=…&stop=…` | H264 + `pcmu/8000` | Range not interpreted (`npt=0-`); to be investigated for audio |
| `rtsp://<ip>:554/living_comb<NN><suffix>.264?MediaType=3` | `AntsComb/90000` (PT 110) + metadata | Combined live stream used by the original client (RTSP over interleaved TCP, embedded LibVLC 2.0.3/LIVE555). Same container as `recording_comb`, audio included (type 8 records). **Verified on the camera** (`living_comb01.264?MediaType=3`, 2026-11-27): SETUP on the `ctype=video` track, PLAY, video + G.711 audio. **On the recorder** the same day DESCRIBE answers 200 but the connection is closed at SETUP, on several channels, with two original clients connected: cause not clarified |
| `rtsp://<ip>:554/audioback/ch_<NN>/type_g711u` | — | Return audio (backchannel), not tested |

- `ch` is **1-based**; `stream` 0 = main, 1 = sub. The recorder
  keeps **both**: with `stream=1` you receive the recording at 640×360
  (about 0.8 Mbit/s against the 4-6 of the main one, frame rate around 15 fps).
- `start`/`stop`: **`yyyyMMddHHmmss`**, NVR local time. With this format
  the NVR answers `a=range:npt=0-<seconds>`; with other formats (ISO 8601, epoch)
  it accepts the DESCRIBE but does not compute the duration.
- `rec_inquiry_type`: same type mask as the search (`32767` = everything).
- The plugin also sends `Range: clock=yyyyMMddTHHmmss.fffZ-` and `Require:
  onvif-replay` (ONVIF replay): not necessary with the `recording` path.
- `Scale:`, `Speed:` and `Rate-Control:` are **ignored** on the `recording` path:
  the server always sends in real time (measured: 4 s of video in 4 s).
- `recording_comb`, instead, is sent **without bandwidth limitation** (measured
  up to 20 MB/s, i.e. 20-45× the real time of the main stream): this is how the
  plugin gets x2/x4/x8, decoding the AntsComb container locally.
  The app does the same (`AntsCombDemuxer`, `FastPlaybackSession`): see the format
  below. The pace is decided by the client: if it stops reading from the socket, TCP
  slows down the recorder, which resumes without errors (tested with 4 s pauses).
  If the configured URL template is not the antsvision one, the app falls back to the
  old "fast scan": it plays 2 s and skips ahead.
- LibVLC: recognizes duration and dimensions (1920×1080), seeking works, but
  `player.Time` does not advance during playback (the server does not update the
  time): the app estimates the position locally (seek offset + stopwatch).
- Each playback is **one RTSP session** (it counts towards the device limit):
  the app keeps only one and closes it with TEARDOWN on Stop and on view change.
  Switching from x1 to xN (or vice versa) closes the current session and opens one
  on the other path, from the same point.
- **Simultaneous playbacks** (measured on 2026-11-27 on the IPNVR116D, while
  other clients were connected): 8 `recording_comb` sessions together all start
  and receive data without slowing down (sub stream, read at the pace of a
  playback); the **ninth is refused by closing the connection at SETUP**,
  without an RTSP error code. Two sessions on the same channel are allowed, and
  also two on the main stream. It is not known whether the cap of 8 is per client or
  overall.

#### AntsComb container (RTP payload 110)

Derived by observing the `recording_comb` stream of an IPNVR116D (firmware 1.2.2)
and verified in two ways: the extracted H.264 decodes without errors (ffmpeg), and
the header of each record gives exactly the length of the data that follows
(one minute of recording consumed down to the last byte).

**RTP packet.** Standard header with the extension bit set (`0x90`), increasing sequence
number, timestamp always 0. The extension has profile `0xC4DB` and
length 4 words (16 bytes of data):

| Extension byte | Meaning |
|---|---|
| 0 | `0x40` first packet of a frame, `0x00` intermediate, `0x80` last (matches the RTP marker). A frame that fits in one packet has only `0x80` |
| 1-2 | observed `01 04`, not interpreted |
| 3-15 | zero |

Packets reach up to 32,768 bytes (well beyond the MTU: it is a TCP-only stream).

**Records.** With header and extension removed, the payloads laid end to end form a sequence
of records. Each record has a 36-byte header, **little-endian**:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | magic `00 00 01 AB`. If it is 0, the record is a filler of only 36 bytes (type 27), to be skipped |
| 4 | 4 | type. Main stream (`stream=0`): `1` key frame, `9` predicted. Sub stream (`stream=1`): `18` key, `19` predicted. `8` = **audio** (only if the camera sends a composite stream): 320 bytes of G.711 µ-law 8 kHz mono per record (40 ms), own numbering, time field at 8000 Hz, width/height fields meaningless |
| 8 | 4 | progressive frame number |
| 12 | 4 | recording time: seconds since 1970, **in the recorder's local time** (not UTC) |
| 16 | 4 | microseconds within the second |
| 20 | 4 | length of the data that follows |
| 24 | 2 + 2 | width, height |
| 28 | 4 | observed `8`, not interpreted |
| 32 | 4 | 90 kHz timestamp (3600 per frame at 25 fps) |

`length` bytes of **H.264 Annex B** follow (start code `00 00 00 01`); the
key frame carries SPS, PPS and SEI in front of the slice. The H.264 profile is
the one set on the camera (Baseline in the tests); no B-frames were seen. The stream starts from the key frame that precedes the requested
time and, in the tests, continued for less than one second beyond `stop`.

**The PLAY must be sent without `Range`.** With `Range: npt=0.000-` the recorder sends
the first 38 frames, then starts again from the first and sends them again identical (same progressive
number): on screen it would be a jump backwards of one and a half seconds at every
start. Without `Range` the stream starts only once. The app discards in any case the
frames whose progressive number does not exceed the last one already delivered.

In the first two seconds or so the recorder sends at a few times real time, then
ramps up to full rate: at x4 and x8 playback reaches full speed after that stretch.

Not observed (they might exist): record types other than those listed above.

**The session must be closed waiting for the recorder.** On this path the recorder
pushes data at maximum speed. If the socket is closed right after the `TEARDOWN`,
with data still arriving, the close goes out as a RESET and the `TEARDOWN` may not be
processed: the session stays counted until its timeout (about one minute). Measured:
16 sessions opened and closed this way in 25 seconds, and the recorder kept
accepting new ones (DESCRIBE/SETUP/PLAY 200) **without sending data any more**, until the
old ones expired. Remedy: after the `TEARDOWN` keep reading, discarding,
until the stream stops (250 ms of silence), and only then close. With this, 24
sessions in a row gave no problems.

**Frame rate.** The main stream is regular (3600 ticks per frame). The sub stream
is not: the observed steps alternate 3600 and 7200 ticks. To play it correctly
the timestamp of each frame is needed, not a fixed frame rate.

**Note for LibVLC users.** The app wraps the extracted H.264 in a minimal MPEG-TS
(`H264TsMuxer`: PAT, PMT, one PES per frame with the PTS taken from the 90 kHz timestamp)
and gives it to LibVLC as an application source (`libvlc_media_new_callbacks`) with
`:demux=ts`. With "bare" H.264 (`:demux=h264`) LibVLC works, but it has to invent a
fixed frame rate and **does not report the playback time**; with TS the time is exact,
and that is what makes it possible to keep several channels aligned. Moreover LibVLC regulates the reading
pace, pause and speed **only if the seek function is provided
as well**: without it, it treats the source as a live stream and reads everything at
maximum speed. A function that accepts only a seek to the point where
it already is is enough.

### Endpoints identified but not yet verified

From the web UI's JS: `frmDeviceReboot`, `frmDeviceParaV2` (cameras),
`frmPTZControl/Preset/Cruise/Track/Color`, `frmSaveData`/`frmModifyDevCfg`/`frmDoSearch` (IPC management,
**write**), `frmNetIPCPortMapping`, `frmDecoderPara`, `frmEvideoDdns`,
`frmZeroPara`, `frmNetAlarmDev`, `frmNetWifi`, `frmNet3G`, `frmAutoReboot`,
`frmAlarmIn`/`frmAlarmOut`/`frmAlarmException`, `frmBitRate`, `frmHDFormat`,
`frmUserRights`, `goform/upldForm` (firmware upload).

Tools: `tools/nvr_api_probe.py` performs login and the reads above, saving the
JSON dump. In the app: Settings → "NVR diagnostics" produces the same report
in the log folder, and the **Device** view (F4) shows read-only
device, disks, channels, recording schedules, motion, network/time/users and
open sessions — a single login per visit, reused by the "Refresh" button.

---

## 6. Standard vs proprietary — summary

| Element | Nature |
|---|---|
| RTSP / RTP / SDP / interleaving | IETF standard (RFC) |
| Metadata tracks, `MotionAlarm` topic, `CellMotionDetector`, analytics SOAP | **ONVIF** standard (public) |
| URL paths `ch{NN}.264`, `?ctype=app106`, `?MediaType=3`, `recording?…` | antsvision firmware convention |
| RTSP Basic auth with `realm="@"` | Firmware choice (legitimate but outside common practice) |
| NVR ONVIF service on port 8082 instead of 80 | NVR firmware choice |
| `/digest/frm*` API (JSON + Digest + S/X/C-HASH headers) | antsvision proprietary, observed from the web UI |
| `AntsComb` container (`recording_comb`, `living_comb`) | antsvision proprietary, derived by observing the stream (§5b) |
| Protocols between NVR and cameras (I8, I8H, SLINK) and cloud connection | antsvision proprietary: **not used** by the app and not described here |
| HTTP sessions that accumulate without logout | Firmware quirk |
| Absence of `State="false"` | Firmware quirk |

In practice: **90% is standard ONVIF/RTSP**; the rest is easy to
describe as above. That is why, once the map is understood, a generic
client talks to these devices without needing the official software.

---

## 7. Contributing other devices

If you use Camelot View 101 (or study its protocol) with a different NVR/camera,
a sheet like this one helps other users. What is needed:

1. **Brand, model, firmware version**.
2. **Open ports** (e.g. `nmap` or a simple TCP test on 80/554/8000/8081).
3. **RTSP paths** of the main and sub stream, and the **authentication** (Basic/Digest).
4. **SDP** of the `DESCRIBE` of a stream (it reveals whether there is a metadata track and
   with which `control`).
5. If there is ONVIF: output of `GetServices` and, for motion, `GetRules`.
6. Any **quirks** (like the absence of `State="false"` here).

See also [COMPATIBILITY.md](../COMPATIBILITY.md) for the RTSP URL presets of the
main manufacturers.

Diagnostic tool included: [`tools/test_motion_metadata.py`](../../tools/test_motion_metadata.py)
opens the metadata track of a channel and prints the events in real time.

---

## 8. Legal notes

- Everything above derives from **traffic observation** and from querying
  devices on one's own network, for **interoperability** purposes — an activity
  protected in the EU by Directive 2009/24/EC (art. 5-6).
- The trademarks mentioned (Comelit, antsvision, ONVIF, and the manufacturers in
  COMPATIBILITY.md) belong to their respective owners; they are used only for
  identification purposes. This project is not affiliated with or endorsed by them.
- Do **not** redistribute firmware files or other material covered by the
  manufacturer's copyright.
