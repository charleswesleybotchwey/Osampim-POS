"""CI smoke test for Sprint 5.6, run after the onboarding smoke: day use (a room sold by the hour: start, extend, end, void, the cashier report),
returnable crates (received, returned, lost, deposits with the supplier) and the monthly tax worksheet from the books."""
import datetime, json, sys, urllib.error, urllib.request, uuid

API = "http://localhost:5000/api"
TOKEN = sys.argv[1]
U = lambda: str(uuid.uuid4())

def call(method, path, body=None, expect=None, token=None):
    h = {"Content-Type": "application/json", "Authorization": f"Bearer {token or TOKEN}"}
    req = urllib.request.Request(API + path, method=method, data=None if body is None else json.dumps(body).encode(), headers=h)
    try:
        with urllib.request.urlopen(req) as r:
            text = r.read().decode()
            if expect is not None: raise AssertionError(f"{method} {path} was accepted; expected {expect}")
            return json.loads(text) if text else None
    except urllib.error.HTTPError as e:
        text = e.read().decode()
        if expect == e.code:
            print(f"{method} {path} -> {e.code} as expected: {text[:160]}")
            return None
        print(f"{method} {path} -> {e.code}: {text}")
        raise

# ---------- day use ----------
D = "/frontdesk/day-use"
call("POST", f"{D}/packages", {"name": "All day", "hours": 24, "price": 100, "roomTypeId": None, "isActive": True, "sortOrder": 0}, expect=400)
rest = call("POST", f"{D}/packages", {"name": "Short rest (3 hours)", "hours": 3, "price": 150, "roomTypeId": None, "isActive": True, "sortOrder": 0})
more = call("POST", f"{D}/packages", {"name": "One more hour", "hours": 1, "price": 60, "roomTypeId": None, "isActive": True, "sortOrder": 1})
board = call("GET", D)
assert {p["id"] for p in board["packages"]} >= {rest["id"], more["id"]}, board["packages"]
free = [r for r in board["rooms"] if r["problem"] is None]
assert len(free) >= 2, board["rooms"]
room, other = free[0], free[1]
before = board["takenToday"]
start = lambda rm, **kw: {"id": U(), "roomId": rm["id"], "packageId": rest["id"], "guestName": "Kwesi Short", "phone": None, "idNumber": "GHA-000000000-1", "method": "Cash", "reference": None, "note": None, **kw}
if board["requireId"]: call("POST", D, start(room, idNumber=None), expect=400)
body = start(room)
s = call("POST", D, body)
assert s["state"] == "InUse" and s["total"] == 150 and s["number"].startswith("DU") and 170 <= s["minutesLeft"] <= 180, s
assert call("POST", D, body)["number"] == s["number"], "sending the same sale again changes nothing"
call("POST", D, start(room), expect=409)                                       # the room is occupied
assert room["id"] not in [r["id"] for r in call("GET", D)["rooms"]]
x = call("POST", f"{D}/{s['id']}/extend", {"id": U(), "packageId": more["id"], "method": "MobileMoney", "reference": "MM-1"})
assert x["total"] == 210 and len(x["charges"]) == 2 and 230 <= x["minutesLeft"] <= 240, x
e = call("POST", f"{D}/{s['id']}/end")
assert e["state"] == "Ended" and e["endedAt"], e
call("POST", f"{D}/{s['id']}/extend", {"id": U(), "packageId": more["id"], "method": "Cash", "reference": None}, expect=409)
back = next(r for r in call("GET", D)["rooms"] if r["id"] == room["id"])
assert back["housekeeping"] == "Dirty", back                                   # free again, and on the cleaning list
v = call("POST", D, start(other))
call("POST", f"{D}/{v['id']}/void", {"reason": " "}, expect=400)
assert call("POST", f"{D}/{v['id']}/void", {"reason": "Guest changed their mind"})["state"] == "Voided"
board = call("GET", D)
assert round(board["takenToday"] - before, 2) == 210 and not board["open"], board  # the voided sale is not in the takings
assert other["id"] in [r["id"] for r in board["rooms"]]
today = datetime.date.today()
cash = call("GET", f"/frontdesk/reports/cashier?from={(today - datetime.timedelta(days=1)).isoformat()}&to={(today + datetime.timedelta(days=2)).isoformat()}")
du = [l for l in cash["lines"] if l["kind"] == "Day use"]
assert round(sum(l["amount"] for l in du), 2) == 210 and {l["method"] for l in du} == {"Cash", "MobileMoney"}, cash
call("DELETE", f"{D}/packages/{more['id']}")
assert more["id"] not in [p["id"] for p in call("GET", f"{D}/packages")]
print("day use: sold, extended, ended, voided; in the cashier report")

# ---------- returnable crates ----------
R = "/inventory/returnables"
crate = call("POST", R, {"code": "CR24", "name": "Crate of 24", "depositValue": 20, "isActive": True, "sortOrder": 0})
call("POST", R, {"code": "cr24", "name": "Again", "depositValue": 20, "isActive": True, "sortOrder": 0}, expect=409)
mv = lambda kind, qty, dep, sup="Guinness Ghana": {"id": U(), "containerId": crate["id"], "supplier": sup, "kind": kind, "quantity": qty, "depositAmount": dep, "date": None, "reference": None, "note": None}
call("POST", f"{R}/movements", mv("Returned", 1, 0), expect=400)                # nothing here yet
got = call("POST", f"{R}/movements", mv("Received", 10, 200))
call("POST", f"{R}/movements", mv("Returned", 4, 80, "guinness ghana"))
lost = call("POST", f"{R}/movements", mv("Lost", 1, 0))
call("POST", f"{R}/movements", mv("Returned", 20, 0), expect=400)
call("POST", f"{R}/movements", mv("Lost", 1, 20), expect=400)
b = call("GET", R)
g = next(x for x in b["balances"] if x["containerId"] == crate["id"])
assert (g["supplier"], g["holding"], g["depositWithSupplier"], g["depositForHolding"], g["lostValue"], g["difference"]) == ("Guinness Ghana", 5, 120, 100, 20, 20), g
call("POST", f"{R}/movements/{got['id']}/void", expect=409)                     # some have already gone back
assert call("POST", f"{R}/movements/{lost['id']}/void")["voided"]
assert next(x for x in call("GET", R)["balances"] if x["containerId"] == crate["id"])["holding"] == 6
print("returnables: received, returned, lost; deposits with the supplier add up")

# ---------- the month's taxes from the books ----------
t = call("GET", f"/accounting/reports/tax-return?year={today.year}&month={today.month}")
assert t["output"] and all(round(l["opening"] + l["charged"] - l["cleared"], 2) == l["closing"] for l in t["output"] + t["input"]), t
assert round(t["outputCharged"], 2) == round(sum(l["charged"] for l in t["output"]), 2) and t["revenue"] > 0, t
call("GET", f"/accounting/reports/tax-return?year={today.year}&month=13", expect=400)
print(f"tax worksheet: {t['outputCharged']} charged, {t['inputClaimable']} to claim, {t['netOwed']} owed")
# ---------- codes the system makes up (set-up needs only names) ----------
a = call("POST", R, {"code": "", "name": "Fifty litre keg", "depositValue": 350, "isActive": True, "sortOrder": 0})
b2 = call("POST", R, {"code": None, "name": "Fifty litre keg", "depositValue": 350, "isActive": True, "sortOrder": 0})
assert a["code"] == "FIFTLK" and b2["code"] == "FIFTLK2", (a, b2)
rt = call("GET", "/frontdesk/room-types")[0]
have = {r["number"] for r in call("GET", "/frontdesk/rooms")}
room = call("POST", "/frontdesk/rooms", {"number": "", "roomTypeId": rt["id"], "floor": 7, "building": None, "features": None, "isActive": False})
assert room["number"] == "701" and room["number"] not in have, room
again = call("POST", "/frontdesk/rooms", {"number": None, "roomTypeId": rt["id"], "floor": 7, "building": None, "features": None, "isActive": False})
assert again["number"] == "702", again
print("codes: returnables and room numbers made by the system")
# ---------- how the server is reached (Settings > System) ----------
ra = call("GET", "/system/remote-access")
assert ra["kind"] == "onsite" and ra["address"] is None and isinstance(ra["local"], list), ra
assert ra["tailscale"]["on"] is False and (ra["tailscale"]["installed"] or ra["tailscale"]["address"] is None), ra
print("remote access: an on-site server says so, with Tailscale off")
print("short stay smoke test passed")
