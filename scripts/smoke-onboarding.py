"""CI smoke test for simpler set-up (Sprint 5.4), run after the hardware smoke: the set-up wizard is closed once accounts exist; a device
finds the server with a UDP broadcast, asks to join with its own key, is approved by a manager (a new till numbered automatically)
and signs in with that key; a declined or wrong-key request gets nothing; the server's addresses and update status are readable."""
import json, os, secrets, socket, sys, urllib.error, urllib.request, uuid

ROOT = "http://localhost:5000"
API = ROOT + "/api"
TOKEN = sys.argv[1]

def call(method, path, body=None, expect=None, token=None):
    h = {"Content-Type": "application/json"}
    if token != "-": h["Authorization"] = f"Bearer {token or TOKEN}"
    req = urllib.request.Request(API + path, method=method, data=None if body is None else json.dumps(body).encode(), headers=h)
    try:
        with urllib.request.urlopen(req) as r:
            text = r.read().decode()
            return json.loads(text) if text else None
    except urllib.error.HTTPError as e:
        text = e.read().decode()
        if expect == e.code:
            print(f"{method} {path} -> {e.code} as expected: {text[:160]}")
            return None
        print(f"{method} {path} -> {e.code}: {text}")
        raise

# ---- the wizard is shut once there are accounts ----
s = call("GET", "/setup", token="-")
assert s["needed"] is False, s
call("POST", "/setup", {"businessName": "Hijack Ltd", "fullName": "Eve", "username": "eve", "password": "Eve12345678", "pin": None, "setupCode": None}, expect=409, token="-")

# ---- finding the server ----
sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
sock.settimeout(3)
sock.sendto(b"OSAMPIM-DISCOVER-1", ("127.0.0.1", 5001))
found = json.loads(sock.recvfrom(2048)[0])
print("discovery:", found)
assert found["app"] == "osampim" and found["port"] == 5000 and found["id"], found
sock.sendto(b"hello", ("127.0.0.1", 5001))
try:
    sock.recvfrom(2048); raise AssertionError("answered a stranger")
except socket.timeout:
    pass

addr = call("GET", "/system/addresses")
print("addresses:", addr)
assert addr["port"] == 5000

# ---- a till asks to join and is approved ----
key = secrets.token_hex(16).upper()
ask = call("POST", "/terminals/join", {"deviceName": "Pool bar till", "platform": "windows", "deviceKey": key}, token="-")
assert len(ask["code"]) == 4, ask
again = call("POST", "/terminals/join", {"deviceName": "Pool bar till", "platform": "windows", "deviceKey": key}, token="-")
assert again["id"] == ask["id"], "asking twice made two requests"
assert call("POST", f"/terminals/join/{ask['id']}/status", {"deviceKey": key}, token="-")["status"] == "pending"
assert call("POST", f"/terminals/join/{ask['id']}/status", {"deviceKey": secrets.token_hex(16)}, token="-")["status"] == "expired"  # someone else's key learns nothing
pending = call("GET", "/terminals/join-requests")
assert any(r["id"] == ask["id"] and r["code"] == ask["code"] for r in pending), pending
call("GET", "/terminals/join-requests", expect=401, token="-")

outlets = call("GET", "/outlets")
t = call("POST", f"/terminals/join-requests/{ask['id']}/approve", {"outletId": outlets[0]["id"], "terminalId": None, "name": "Pool bar"})
print("approved as", t["code"], t["name"])
assert t["name"] == "Pool bar" and t["code"].startswith("T"), t
st = call("POST", f"/terminals/join/{ask['id']}/status", {"deviceKey": key}, token="-")
assert st["status"] == "approved" and t["code"] in st["terminal"], st
call("POST", f"/terminals/join-requests/{ask['id']}/approve", {"outletId": outlets[0]["id"]}, expect=404)

boot = json.loads(urllib.request.urlopen(f"{API}/terminals/bootstrap?deviceKey={key}").read())
assert boot["terminal"]["id"] == t["id"], boot["terminal"]
login = call("POST", "/auth/pin", {"username": "admin", "pin": "1234", "deviceKey": key, "deviceInfo": "smoke"}, token="-")
assert login["accessToken"], login
print("the new till signs in with its own key")

# ---- a second device: declined; a third replaces the first till ----
k2 = secrets.token_hex(16)
d = call("POST", "/terminals/join", {"deviceName": "Unknown phone", "platform": "android", "deviceKey": k2}, token="-")
call("POST", f"/terminals/join-requests/{d['id']}/decline", {})
assert call("POST", f"/terminals/join/{d['id']}/status", {"deviceKey": k2}, token="-")["status"] == "declined"
call("GET", f"/terminals/bootstrap?deviceKey={k2}", expect=404, token="-")

k3 = secrets.token_hex(16)
r3 = call("POST", "/terminals/join", {"deviceName": "New bar PC", "platform": "windows", "deviceKey": k3}, token="-")
same = call("POST", f"/terminals/join-requests/{r3['id']}/approve", {"outletId": outlets[0]["id"], "terminalId": t["id"]})
assert same["id"] == t["id"] and same["code"] == t["code"], same
call("GET", f"/terminals/bootstrap?deviceKey={key}", expect=404, token="-")  # the replaced device is out
assert json.loads(urllib.request.urlopen(f"{API}/terminals/bootstrap?deviceKey={k3}").read())["terminal"]["id"] == t["id"]

call("POST", "/terminals/join", {"deviceName": "Bad", "platform": "web", "deviceKey": "short"}, expect=400, token="-")

# ---- updates ----
u = call("GET", "/system/update")
print("update state:", {k: u[k] for k in ("current", "phase", "error", "canInstall")})
assert u["current"] and u["phase"] == "idle", u
call("POST", "/system/update/install", {}, expect=409)  # nothing to install
# ---- security audit (Dec 2026) ----
# A web page on another site cannot post the set-up form through the browser, even on the server PC itself.
req = urllib.request.Request(API + "/setup", method="POST", data=json.dumps({"businessName": "Hijack Ltd", "fullName": "Eve", "username": "eve",
    "password": "Eve12345678", "pin": None, "setupCode": None}).encode(), headers={"Content-Type": "application/json", "Origin": "https://evil.example", "Sec-Fetch-Site": "cross-site"})
try: urllib.request.urlopen(req); raise AssertionError("cross-site set-up was accepted")
except urllib.error.HTTPError as e: assert e.code == 403, e.code
print("cross-site set-up refused")
def headers(url):  # the web files may not be built into this run, so a 404 page still counts
    try:
        with urllib.request.urlopen(url) as r: return r.headers
    except urllib.error.HTTPError as e: return e.headers
h = headers(ROOT + "/health")
assert h["X-Content-Type-Options"] == "nosniff" and h["X-Frame-Options"] == "SAMEORIGIN", dict(h)
h = headers(ROOT + "/book")
assert h["X-Frame-Options"] is None and h["X-Content-Type-Options"] == "nosniff", dict(h)
print("security headers present (guest pages may be framed)")
print("onboarding smoke passed")

import runpy
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-shortstay.py"), run_name="__main__")
