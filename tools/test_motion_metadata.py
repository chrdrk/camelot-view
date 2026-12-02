#!/usr/bin/env python3
"""
Test della traccia metadata ONVIF dell'NVR Comelit (motion detection nativo).

Ogni stream RTSP dell'NVR (ch{NN}.264) espone, oltre al video H.264, una
traccia "application/vnd.onvif.metadata" su cui il motore smart_motion dell'NVR
pubblica gli eventi di movimento in tempo reale, gia' etichettati per canale.

Questo script apre la SOLA traccia metadata (nessun video, footprint minimo),
resta in ascolto e stampa gli eventi MotionAlarm man mano che arrivano.

Uso:
    python test_motion_metadata.py <ip> [canale] [secondi] [utente] [password]
    python test_motion_metadata.py 192.168.1.100 1 60      # canale 1, ascolta 60s

Mentre gira, cammina davanti alla telecamera del canale scelto: dovresti
vedere comparire gli eventi state=true (movimento) e state=false (fine).
"""
import socket, base64, re, time, sys

if len(sys.argv) < 2:
    sys.exit(__doc__)
HOST = sys.argv[1]
PORT = 554
channel = int(sys.argv[2]) if len(sys.argv) > 2 else 1
listen_seconds = int(sys.argv[3]) if len(sys.argv) > 3 else 30
USER = sys.argv[4] if len(sys.argv) > 4 else "admin"
PWD  = sys.argv[5] if len(sys.argv) > 5 else ""

base_url = f"rtsp://{HOST}:{PORT}/ch{channel:02d}.264"
auth = "Authorization: Basic " + base64.b64encode(f"{USER}:{PWD}".encode()).decode() + "\r\n"

sock = socket.create_connection((HOST, PORT), timeout=6)
_cseq = [0]

def rtsp(method, url, extra=""):
    _cseq[0] += 1
    sock.sendall(f"{method} {url} RTSP/1.0\r\nCSeq: {_cseq[0]}\r\n{auth}{extra}\r\n".encode())
    sock.settimeout(4)
    data = b""
    try:
        while b"\r\n\r\n" not in data:
            chunk = sock.recv(4096)
            if not chunk:
                break
            data += chunk
    except socket.timeout:
        pass
    return data.decode(errors="replace")

print(f"NVR {HOST} - canale {channel}")
rtsp("DESCRIBE", base_url)

# La traccia metadata ha control "?ctype=app106" (vedi SDP)
setup = rtsp("SETUP", base_url + "?ctype=app106",
             "Transport: RTP/AVP/TCP;unicast;interleaved=0-1\r\n")
m = re.search(r"Session:\s*([^\r\n;]+)", setup)
if not m:
    print("SETUP fallito:\n", setup[:300])
    sys.exit(1)
session = m.group(1).strip()

rtsp("PLAY", base_url, f"Session: {session}\r\n")
print(f"Sessione metadata attiva. Ascolto {listen_seconds}s - "
      f"muoviti davanti alla camera del canale {channel}...\n")

sock.settimeout(listen_seconds)
buf = b""
t0 = time.time()
events = 0
try:
    while time.time() - t0 < listen_seconds:
        chunk = sock.recv(8192)
        if not chunk:
            break
        buf += chunk
        for mm in re.finditer(rb"<tt:MetadataStream.*?</tt:MetadataStream>", buf, re.S):
            xml = mm.group(0).decode(errors="replace")
            topic = re.search(r"Topic[^>]*>([^<]+)<", xml)
            state = re.search(r'Name="State" Value="([^"]+)"', xml)
            src = re.search(r'Name="(?:VideoSourceToken|Source)" Value="([^"]+)"', xml)
            utc = re.search(r'UtcTime="([^"]+)"', xml)
            events += 1
            print(f"  [{utc.group(1) if utc else '?':<20}] "
                  f"{topic.group(1) if topic else '?':<28} "
                  f"src={src.group(1) if src else '?':<14} "
                  f"state={state.group(1) if state else '?'}")
        buf = buf[buf.rfind(b"<tt:MetadataStream") if b"<tt:MetadataStream" in buf else len(buf):]
except socket.timeout:
    pass
except KeyboardInterrupt:
    pass

rtsp("TEARDOWN", base_url, f"Session: {session}\r\n")
sock.close()
print(f"\nEventi ricevuti: {events}")
if events == 0:
    print("Nessun evento: o non c'e' stato movimento, o il motion e' disattivato "
          "per questo canale nelle impostazioni dell'NVR.")
