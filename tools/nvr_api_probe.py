#!/usr/bin/env python3
"""
READ-ONLY probe of the HTTP/JSON API of the Comelit/antsvision NVR.

Replicates the web UI login (HTTP Digest on /digest/frmUserLogin, then the
S-HASH / X-HASH / C-HASH headers on the following requests) and queries the
informational endpoints. It changes nothing on the device.

Usage:
    python nvr_api_probe.py <ip> [username] [password]
    python nvr_api_probe.py 192.168.1.100 admin password

Prints the JSON responses (truncated) on screen and saves the full dump to
nvr_api_probe_<ip>.json next to the script.
"""
import base64, hashlib, json, os, re, sys
import requests

if len(sys.argv) < 2:
    sys.exit(__doc__)
HOST = sys.argv[1]
USER = sys.argv[2] if len(sys.argv) > 2 else "admin"
PWD  = sys.argv[3] if len(sys.argv) > 3 else ""
BASE = f"http://{HOST}"

# Read-only endpoints observed in the web UI's JS (public/js/*.js, newie/js/*.js).
# (name, list of bodies to try)
READ_ONLY = [
    ("frmGetSmartInfo",    [{"Type": t, "Ch": 0, "Data": {}} for t in range(0, 8)]),
    ("frmGetPreviewInfo",  [{"Type": 0, "Ch": 0, "Data": {}}]),
    ("frmGetPlaybackInfo", [{"Type": 0, "Ch": 0, "Data": {}}]),
    ("frmUserRights_V2",   [{"Type": 0, "Ch": 0, "Data": {}}]),
    ("frmMotionDetPara",   [{"Type": 0, "Ch": c, "Data": {}} for c in range(0, 3)]),
    ("frmAlarmInPara",     [{"Type": 0, "Ch": 0, "Data": {}}]),
]

sess = requests.Session()
hashes = {}

# --- HTTP Digest implemented by hand (RFC 2617, qop=auth, MD5): the requests
#     library fails on this firmware's challenge, and this way the script
#     replicates exactly NvrApiService.BuildDigestAuthHeader of the C# project.
chal = {}
nc = 0

def md5(s): return hashlib.md5(s.encode()).hexdigest()

def parse_challenge(h):
    return dict(re.findall(r'(\w+)="([^"]*)"', h))

def digest_header(method, uri):
    global nc
    nc += 1
    cnonce = os.urandom(8).hex()
    ha1 = md5(f"{USER}:{chal['realm']}:{PWD}")
    ha2 = md5(f"{method}:{uri}")
    qop = chal.get("qop", "").split(",")[0]
    if qop:
        resp = md5(f"{ha1}:{chal['nonce']}:{nc:08x}:{cnonce}:{qop}:{ha2}")
    else:
        resp = md5(f"{ha1}:{chal['nonce']}:{ha2}")
    h = (f'Digest username="{USER}",realm="{chal["realm"]}",nonce="{chal["nonce"]}",uri="{uri}"')
    if qop:
        h += f',cnonce="{cnonce}",nc={nc:08x},qop={qop}'
    h += f',response="{resp}"'
    if "opaque" in chal:
        h += f',opaque="{chal["opaque"]}"'
    return h + ",algorithm=MD5"

def post(endpoint, body=None):
    uri = f"/digest/{endpoint}"
    hdr = {**hashes, "Content-Type": "application/json"}
    if chal:
        hdr["Authorization"] = digest_header("POST", uri)
    data = json.dumps(body) if body is not None else None
    r = sess.post(BASE + uri, data=data, headers=hdr, timeout=10)
    if r.status_code == 401 and "WWW-Authenticate" in r.headers:
        chal.clear(); chal.update(parse_challenge(r.headers["WWW-Authenticate"]))
        hdr["Authorization"] = digest_header("POST", uri)
        r = sess.post(BASE + uri, data=data, headers=hdr, timeout=10)
    return r

# --- login ---
login_body = {"ip": HOST, "username": USER,
              "pwd": base64.b64encode(PWD.encode()).decode() if PWD else ""}
r = post("frmUserLogin", login_body)
print(f"[login] HTTP {r.status_code}")
for h in ("S-HASH", "X-HASH", "C-HASH"):
    if h in r.headers:
        hashes[h] = r.headers[h]
print(f"[login] hash headers received: {list(hashes)}")
try:
    login = r.json()
except ValueError:
    print("[login] non-JSON response:", r.text[:300]); sys.exit(1)
print("[login] " + json.dumps(login, ensure_ascii=False)[:600])
if login.get("Result") != 0:
    print("[login] FAILED"); sys.exit(1)

dump = {"login": login}

# --- read endpoints ---
for name, bodies in READ_ONLY:
    dump[name] = []
    for body in bodies:
        try:
            r = post(name, body)
            try:
                data = r.json()
            except ValueError:
                data = {"_raw": r.text[:500]}
        except Exception as ex:
            data = {"_error": str(ex)}
        dump[name].append({"request": body, "http": r.status_code, "response": data})
        res = data.get("Result", "?") if isinstance(data, dict) else "?"
        short = json.dumps(data, ensure_ascii=False)
        print(f"[{name}] req={json.dumps(body)} -> HTTP {r.status_code} Result={res} "
              f"len={len(short)}\n    {short[:400]}")

out = os.path.join(os.path.dirname(os.path.abspath(__file__)), f"nvr_api_probe_{HOST}.json")
with open(out, "w", encoding="utf-8") as f:
    json.dump(dump, f, ensure_ascii=False, indent=2)
print(f"\nFull dump: {out}")

# --- clean shutdown: logout (like the web UI: form POST on formLogoutCtrl) and
#     closing of the keep-alive socket. The devices handle few simultaneous
#     sessions, so never leave connections hanging.
try:
    r = sess.post(f"{BASE}/digest/formLogoutCtrl",
                  headers={**hashes, "Authorization": digest_header("POST", "/digest/formLogoutCtrl"),
                           "Connection": "close"}, timeout=5)
    print(f"[logout] HTTP {r.status_code}")
except Exception as ex:
    print(f"[logout] error (ignored): {ex}")
finally:
    sess.close()
