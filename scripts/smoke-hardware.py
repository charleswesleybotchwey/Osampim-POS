"""CI smoke test for hardware and integrations (Sprint 5.3), run after the insights smoke: a ZKTeco time clock calling in (refused until accepted), staff sent to it
as commands and confirmed, punches pushed twice (kept once) becoming a clock-in and a clock-out; room keys recorded for a stay, closed, and expiring at check-out;
a manager's rule on check-outs telling people and handing out a task; custom fields; till hardware settings; a product sold by weight."""
import json, sys, time, urllib.error, urllib.request, uuid
from datetime import date, datetime, timedelta, timezone

ROOT = "http://localhost:5000"
API = ROOT + "/api"
TOKEN = sys.argv[1]
U = lambda: str(uuid.uuid4())
today = date.today()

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

def clock(method, path, body=None, expect=200):
    """The clock's own calls: plain text, no login."""
    req = urllib.request.Request(ROOT + "/iclock" + path, method=method, data=None if body is None else body.encode(), headers={"Content-Type": "text/plain"})
    try:
        with urllib.request.urlopen(req) as r:
            code, text = r.status, r.read().decode()
    except urllib.error.HTTPError as e:
        code, text = e.code, e.read().decode()
    print(f"{method} /iclock{path} -> {code}: {text[:120]!r}")
    assert code == expect, (code, text)
    return text

def user(name, role):
    u = name + U()[:6]
    call("POST", "/users", {"username": u, "fullName": name, "password": "Smoke@12345", "pin": None, "email": None, "phone": None, "branchId": None,
                            "allowedOutletIds": None, "roles": [role], "mustChangePassword": False})
    return call("POST", "/auth/login", {"username": u, "password": "Smoke@12345"}, token="-")["accessToken"]

def wait_for(what, fn, seconds=30):
    for _ in range(seconds * 2):
        v = fn()
        if v: return v
        time.sleep(0.5)
    raise AssertionError(f"timed out waiting for {what}")

cashier = user("smoke.hw", "Cashier")

# ---------- time clocks ----------
SN = "SMK" + U()[:8].upper().replace("-", "")
clock("GET", "/cdata?SN=../etc/passwd&options=all", expect=400)
opts = clock("GET", f"/cdata?SN={SN}&options=all&pushver=2.4.1&language=69")
assert f"GET OPTION FROM: {SN}" in opts and "Realtime=1" in opts and "ATTLOGStamp=None" in opts, opts
clock("POST", f"/cdata?SN={SN}&table=ATTLOG&Stamp=1", "1\t2026-12-01 08:00:00\t0\t1\t0\t0\t0\n", expect=403)      # not accepted yet: the clock keeps it
assert clock("GET", f"/getrequest?SN={SN}") == "OK"
c = next(x for x in call("GET", "/devices/clocks") if x["serialNumber"] == SN)
assert c["status"] == "Pending" and c["online"] and c["lastIp"], c
call("GET", "/devices/clocks", expect=403, token=cashier)
c = call("POST", f"/devices/clocks/{c['id']}/accept")
assert c["status"] == "Active" and c["acceptedByName"], c
c = call("PUT", f"/devices/clocks/{c['id']}", {"name": "Smoke staff door", "branchId": c["branchId"], "lockToIp": True})
assert c["name"] == "Smoke staff door" and c["lockToIp"] and c["allowedIp"], c

H = "/hr"
emp = call("POST", f"{H}/employees", {"firstName": "Esi", "lastName": "Clocker", "otherNames": None, "gender": "Female", "dateOfBirth": "1995-05-05", "phone": "0244000222", "email": None,
    "address": "Osu", "emergencyContact": None, "ghanaCard": None, "ssnitNumber": "C223456789012", "department": "Front office", "position": "Receptionist", "employmentType": "Permanent",
    "hireDate": "2025-02-03", "basicSalary": 3000, "hourlyRate": 0, "payMethod": "Bank", "bankName": "GCB", "bankAccount": "1011229988", "momoNumber": None,
    "ssnitExempt": False, "nonResident": False, "annualLeaveDays": None, "userId": None, "payItems": []})
sync = call("POST", "/devices/staff/sync")
assert sync["clocks"] >= 1 and sync["queued"] >= 1, sync
me = next(s for s in call("GET", "/devices/staff") if s["employeeNumber"] == emp["number"])
pin = me["pin"]
assert pin, me
assert call("POST", "/devices/staff/sync")["pinsGiven"] == 0          # nobody new; commands already waiting are not queued twice
taken = next((s for s in call("GET", "/devices/staff") if s["active"] and s["employeeNumber"] != emp["number"] and s["pin"]), None)
if taken: call("PUT", f"/devices/staff/{emp['number']}/pin", {"pin": taken["pin"]}, expect=409)

# The clock collects commands a few at a time and reports each one.
seen, seqs = "", []
for _ in range(20):
    cmds = clock("GET", f"/getrequest?SN={SN}")
    if cmds == "OK": break
    batch = [int(l.split(":")[1]) for l in cmds.strip().split("\n")]
    assert clock("POST", f"/devicecmd?SN={SN}", "\n".join(f"ID={s}&Return=0&CMD=DATA" for s in batch)) == "OK"
    seen += cmds; seqs += batch
assert f"DATA UPDATE USERINFO PIN={pin}\tName=Esi Clocker" in seen, seen
done = call("GET", f"/devices/clocks/{c['id']}/commands")
assert seqs and all(x["status"] == "Done" for x in done if x["seq"] in seqs), done

# Two punches 3 h and 1 h ago (the clock's local time is the property's, Africa/Accra), and one by a number nobody has. Sent twice: kept once.
now = datetime.now(timezone.utc).replace(microsecond=0)
t1, t2 = now - timedelta(hours=3), now - timedelta(hours=1)
f = lambda t: t.strftime("%Y-%m-%d %H:%M:%S")
body = f"{pin}\t{f(t1)}\t0\t1\t0\t0\t0\n{pin}\t{f(t2)}\t1\t1\t0\t0\t0\n99999\t{f(t1)}\t0\t1\t0\t0\t0\n"
assert clock("POST", f"/cdata?SN={SN}&table=ATTLOG&Stamp=500", body) == "OK: 3"
assert clock("POST", f"/cdata?SN={SN}&table=ATTLOG&Stamp=500", body) == "OK: 3"
assert clock("POST", f"/cdata?SN={SN}&table=OPERLOG&Stamp=20", "USER PIN=1\tName=Someone\n") == "OK: 1"
assert "ATTLOGStamp=500" in clock("GET", f"/cdata?SN={SN}&options=all") and "OPERLOGStamp=20" in clock("GET", f"/cdata?SN={SN}&options=all")
days = {t1.date().isoformat(), t2.date().isoformat()}
punches = {p["id"]: p for d in days for p in call("GET", f"/devices/punches?day={d}") if p["clockName"] == "Smoke staff door"}.values()
outcomes = sorted(p["outcome"] for p in punches)
assert outcomes == ["recorded", "recorded", "unknown"], outcomes
att = call("GET", f"{H}/attendance?from={min(days)}&to={max(days)}&employeeId={emp['id']}")
assert len(att) == 1 and att[0]["method"] == "Biometric" and att[0]["clockOut"] and 115 <= att[0]["workedMinutes"] <= 125, att
assert next(x for x in call("GET", "/devices/clocks") if x["serialNumber"] == SN)["punchCount"] == 3

call("POST", f"/devices/clocks/{c['id']}/disable")
clock("POST", f"/cdata?SN={SN}&table=ATTLOG&Stamp=501", f"{pin}\t{f(now)}\t0\t1\n", expect=403)
call("DELETE", f"/devices/clocks/{c['id']}", expect=409)                   # it was used: punches are kept

# ---------- a rule on check-outs (set up before the stay below leaves) ----------
cat = call("GET", "/automation/catalogue")
assert any(t["key"] == "stay.ended" for t in cat["triggers"]) and any(t["key"] == "key.lost" for t in cat["triggers"]), cat["triggers"]
admin_role = next(r["id"] for r in cat["roles"] if r["name"] == "Super Administrator")
rule = {"name": "Smoke: rooms freed", "branchId": None, "trigger": "stay.ended", "matchAll": True,
        "conditions": [{"field": "reason", "op": "eq", "value": "check-out"}, {"field": "guest", "op": "contains", "value": "Smoke Keys"}],
        "actions": [{"kind": "notify", "roleIds": [admin_role], "userIds": [], "title": "Room {room} free: {guest}", "body": "{guest} left ({reason}).", "severity": "info"},
                    {"kind": "task", "roleIds": [admin_role], "userIds": [], "title": "Inspect room {room}", "body": "", "dueHours": 2}],
        "active": True, "cooldownMinutes": 0}
call("POST", "/automation/rules", {**rule, "conditions": [{"field": "nights", "op": "gte", "value": "2"}]}, expect=400)     # stay.ended carries no nights
call("POST", "/automation/rules", {**rule, "actions": []}, expect=400)
call("POST", "/automation/rules", rule, expect=403, token=cashier)
r = call("POST", "/automation/rules", rule)
assert r["active"] and r["triggerLabel"] == "A guest leaves a room" and len(r["actions"]) == 2, r
tried = call("POST", "/automation/rules/test", {"rule": rule, "values": {"room": "101", "guest": "Smoke Keys Guest", "reason": "check-out"}})
assert tried["matches"] and any("Room 101 free: Smoke Keys Guest" in a for a in tried["actions"]), tried
assert not call("POST", "/automation/rules/test", {"rule": rule, "values": {"room": "101", "guest": "Smoke Keys Guest", "reason": "room move"}})["matches"]

# ---------- room keys ----------
FD = "/frontdesk"
call("PUT", "/settings", {"branchId": None, "values": {"frontdesk.checkin_requires_clean": "false"}})
std = next(t for t in call("GET", f"{FD}/room-types") if t["code"] == "STD")
rack = next(p for p in call("GET", f"{FD}/rate-plans") if p["code"] == "RACK")
rid = U()
res = call("PUT", f"{FD}/reservations/{rid}", {"kind": "WalkIn", "source": "WalkIn", "newGuest": {"fullName": "Smoke Keys Guest", "phone": "0200000111"}, "corporateAccountId": None,
    "rooms": [{"id": U(), "roomTypeId": std["id"], "ratePlanId": rack["id"], "arrival": today.isoformat(), "departure": (today + timedelta(days=2)).isoformat(),
               "adults": 1, "children": 0, "guestName": None, "overrides": None, "roomId": None}], "confirm": True})
stay = None
for room in [x for x in call("GET", f"{FD}/rooms") if x["roomTypeId"] == std["id"] and x["isActive"] and not x["isOccupied"] and not x.get("currentBlock")]:
    got = call("POST", f"{FD}/reservations/{rid}/check-in", {"rooms": [{"reservationRoomId": res["rooms"][0]["id"], "roomId": room["id"]}], "idType": "Ghana Card",
                                                             "idNumber": "GHA-999999999-1"}, expect=409)    # a room booked by someone else for these nights is refused: try the next
    if got: stay = got[0]; break
assert stay, "no free standard room to check in to"
call("PUT", "/settings", {"branchId": None, "values": {"frontdesk.checkin_requires_clean": "true"}})
K = "/devices/keys"
assert any(s["stayId"] == stay["id"] and s["activeKeys"] == 0 for s in call("GET", f"{K}/in-house"))
sk = call("GET", f"{K}/stay/{stay['id']}")
assert sk["roomNumber"] == room["number"] and sk["encode"]["room"] == room["number"] and len(sk["encode"]["until"]) == 16 and sk["encode"]["guest"] == "Smoke Keys Guest", sk
call("POST", f"{K}/stay/{stay['id']}", {"method": "Manual", "cards": [{"cardNumber": "X"}], "terminal": None}, expect=403, token=cashier)
call("POST", f"{K}/stay/{stay['id']}", {"method": "Magic", "cards": [{"cardNumber": None}], "terminal": None}, expect=400)
call("POST", f"{K}/stay/{stay['id']}", {"method": "Manual", "cards": [{"cardNumber": "SMK-A1"}, {"cardNumber": "SMK-A1"}], "terminal": None}, expect=400)
keys = call("POST", f"{K}/stay/{stay['id']}", {"method": "Manual", "cards": [{"cardNumber": "SMK-A1"}, {"cardNumber": "SMK-A2"}, {"cardNumber": None}], "terminal": "FD1"})
assert len(keys) == 3 and all(k["status"] == "Active" and k["roomNumber"] == room["number"] for k in keys), keys
call("POST", f"{K}/stay/{stay['id']}", {"method": "Manual", "cards": [{"cardNumber": None}] * 6, "terminal": None}, expect=409)         # 8 working keys at most
call("POST", f"{K}/{keys[0]['id']}/close", {"status": "Lost", "reason": None}, expect=400)
lost = call("POST", f"{K}/{keys[0]['id']}/close", {"status": "Lost", "reason": "Left in a taxi"})
assert lost["status"] == "Lost" and lost["closedByName"], lost
assert call("POST", f"{K}/{keys[1]['id']}/close", {"status": "Returned", "reason": None})["closedReason"] == "Handed back"
call("POST", f"{K}/{keys[1]['id']}/close", {"status": "Voided", "reason": "again"}, expect=409)
assert next(s for s in call("GET", f"{K}/in-house") if s["stayId"] == stay["id"])["activeKeys"] == 1

# Check out: the folio is settled first, then the remaining key stops counting as a working key.
call("POST", f"{FD}/stays/{stay['id']}/check-out", {}, expect=409)
folio = call("GET", f"{FD}/folios/{stay['folioId']}")
call("POST", f"{FD}/folios/{stay['folioId']}/payments", {"id": U(), "amount": folio["balance"], "method": "Cash", "reference": None})
call("POST", f"{FD}/stays/{stay['id']}/check-out", {})
left = wait_for("the last key to expire", lambda: next((k for k in call("GET", f"{K}/stay/{stay['id']}")["keys"] if k["id"] == keys[2]["id"] and k["status"] == "Expired"), None))
assert "checked out" in left["closedReason"], left
log = call("GET", f"{K}?from={today.isoformat()}&to={today.isoformat()}")
assert {k["status"] for k in log if k["stayId"] == stay["id"]} == {"Lost", "Returned", "Expired"}, log

# The rule acted on the check-out: a notice and a task for administrators, once.
title = f"Room {room['number']} free: Smoke Keys Guest"
notice = wait_for("the rule's notice", lambda: next((m for m in call("GET", "/inbox?take=50")["items"] if m["title"] == title), None))
assert notice["body"] == "Smoke Keys Guest left (check-out)." and notice["readAt"] is None, notice
task = wait_for("the rule's task", lambda: next((t for t in call("GET", "/inbox/tasks") if t["title"] == f"Inspect room {room['number']}"), None))
assert task["status"] == "Open" and not task["overdue"] and task["ruleName"] == "Smoke: rooms freed", task
call("POST", f"/inbox/tasks/{task['id']}/done", {"note": "x" * 600}, expect=400)
assert call("POST", f"/inbox/tasks/{task['id']}/done", {"note": "Inspected, all fine"})["status"] == "Done"
call("POST", f"/inbox/tasks/{task['id']}/done", {"note": None}, expect=409)
call("POST", f"/inbox/tasks/{task['id']}/done", {"note": None}, expect=403, token=cashier)
runs = call("GET", f"/automation/rules/{r['id']}/runs")
assert len(runs) == 1 and runs[0]["outcome"] == "Done", runs
call("POST", f"/inbox/{notice['id']}/read")
assert all(m["readAt"] for m in call("GET", "/inbox?take=50")["items"] if m["id"] == notice["id"])
call("POST", f"/inbox/{notice['id']}/read", token=cashier, expect=404)          # someone else's notice
assert call("GET", "/inbox", token=cashier)["unread"] == 0
call("POST", "/inbox/read-all")
assert call("GET", "/inbox")["unread"] == 0
off = call("POST", f"/automation/rules/{r['id']}/active?on=false")
assert not off["active"]
call("DELETE", f"/automation/rules/{r['id']}")

# ---------- custom fields ----------
F = "/automation"
call("POST", f"{F}/fields", {"entity": "room", "label": "View", "type": "choice", "options": ["Pool"], "sort": 0, "active": True}, expect=400)
fld = call("POST", f"{F}/fields", {"entity": "room", "label": "View " + U()[:4], "type": "choice", "options": ["Pool", "Garden", "Street"], "sort": 1, "active": True})
num = call("POST", f"{F}/fields", {"entity": "room", "label": "Bed length " + U()[:4], "type": "number", "options": [], "sort": 2, "active": True})
assert fld["key"].startswith("view_") and fld["options"] == ["Pool", "Garden", "Street"], fld
assert any(x["id"] == fld["id"] for x in call("GET", f"{F}/fields?entity=room", token=cashier))       # definitions are readable by all
call("PUT", f"{F}/values/room/{room['id']}", {"values": {fld["id"]: "Sea"}}, expect=400)
call("PUT", f"{F}/values/room/{room['id']}", {"values": {fld["id"]: "Pool"}}, expect=403, token=cashier)
call("GET", f"{F}/values/room/{room['id']}", expect=403, token=cashier)
v = call("PUT", f"{F}/values/room/{room['id']}", {"values": {fld["id"]: "garden", num["id"]: "2,100.5"}})
got = {x["fieldId"]: x["value"] for x in v["fields"]}
assert got[fld["id"]] == "Garden" and got[num["id"]] == "2100.5" and v["canEdit"], v
v = call("PUT", f"{F}/values/room/{room['id']}", {"values": {num["id"]: ""}})
assert {x["fieldId"]: x["value"] for x in v["fields"]}[num["id"]] is None
call("PUT", f"{F}/fields/{num['id']}", {"entity": "room", "label": num["label"], "type": "text", "options": [], "sort": 2, "active": False})   # no values left: may change type
call("PUT", f"{F}/fields/{fld['id']}", {"entity": "room", "label": fld["label"], "type": "text", "options": [], "sort": 1, "active": True}, expect=409)

# ---------- till hardware and weighed products ----------
terms = call("GET", "/terminals")
if terms:
    t = terms[0]
    req = {"outletId": t["outletId"], "code": t["code"], "name": t["name"], "isActive": t["isActive"], "receiptPrinter": t["receiptPrinter"], "allowOffline": t["allowOffline"]}
    call("PUT", f"/terminals/{t['id']}", {**req, "hardware": {"scalePort": "COM3 & del", "scaleBaud": 9600, "scaleProtocol": "continuous", "customerScreen": False, "lockEncoder": False}}, expect=400)
    hw = {"labelPrinter": "TCP:10.0.0.9", "labelLanguage": "tspl", "labelWidthMm": 50, "labelHeightMm": 30, "scalePort": "COM3", "scaleBaud": 9600, "scaleProtocol": "request-w",
          "polePort": None, "poleBaud": None, "customerScreen": True, "lockEncoder": False}
    saved = call("PUT", f"/terminals/{t['id']}", {**req, "hardware": hw})
    assert saved["hardware"]["scalePort"] == "COM3" and saved["hardware"]["customerScreen"] and saved["hardware"]["labelLanguage"] == "tspl", saved
    call("PUT", f"/terminals/{t['id']}", {**req, "hardware": t.get("hardware")})

p = call("GET", "/catalogue/products?pageSize=1")["items"][0]
save = {k: p[k] for k in ["sku", "name", "shortName", "kind", "categoryId", "description", "imageUrl", "station", "trackStock", "taxExempt", "isActive", "isSoldOut", "sortOrder",
                          "barcodes", "outletIds", "prices", "modifierGroupIds"]}
assert call("PUT", f"/catalogue/products/{p['id']}", {**save, "soldByWeight": True})["soldByWeight"] is True
assert call("PUT", f"/catalogue/products/{p['id']}", {**save, "soldByWeight": p.get("soldByWeight", False)})["soldByWeight"] is False

print("hardware and integrations smoke test passed")

# Sprint 5.4: simpler set-up
import os, runpy
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-onboarding.py"), run_name="__main__")
