"""CI smoke test for multi-branch and the platform (Sprint 5.1), run after the cloud smoke: a second branch with its own store, stock sent between
branches through goods in transit (with the receiving branch booking it in), the consolidated group report, guest memberships (plan, sign-up,
cash and gateway payments, the door), white-label branding, the public API (keys, scopes, availability, booking, member standing, daily figures),
signed webhooks delivered to a receiver on this machine, and finally a licence: installed, then enforcing its modules and limits."""
import base64, hashlib, hmac, http.server, json, sys, threading, time, urllib.error, urllib.parse, urllib.request, uuid
from datetime import date, timedelta

ROOT = "http://localhost:5000"
API = ROOT + "/api"
TOKEN = sys.argv[1]
U = lambda: str(uuid.uuid4())
today = date.today()
iso = lambda d: d.isoformat()
# Signed with the vendor key for CI only: group plan, 1 branch, every module except memberships, until 2030 (insights included).
CI_LICENCE = "OSL1.eyJpZCI6IkNJLTAwMDEiLCJjdXN0b21lciI6Ik9zYW1waW0gQ0kiLCJwbGFuIjoiZ3JvdXAiLCJpc3N1ZWQiOiIyMDI2LTEyLTAxIiwiZXhwaXJlcyI6IjIwMzAtMTItMzEiLCJncmFjZURheXMiOjE0LCJsaW1pdHMiOnsiYnJhbmNoZXMiOjEsInVzZXJzIjowLCJ0ZXJtaW5hbHMiOjB9LCJmZWF0dXJlcyI6WyJmcm9udGRlc2siLCJhY2NvdW50aW5nIiwicHJvY3VyZW1lbnQiLCJociIsInZlbmRvcnMiLCJtYWludGVuYW5jZSIsImV2ZW50cyIsImNybSIsIm9ubGluZSIsInBheW1lbnRzIiwiY2xvdWRIdWIiLCJwdWJsaWNBcGkiLCJ3aGl0ZUxhYmVsIiwiaW50ZWxsaWdlbmNlIiwiZGV2aWNlcyIsImF1dG9tYXRpb24iXX0.D4D-Oi9POxrHX2A12YIbuoOI53l1qDvRx28YlJXVjeSe_VvTxAqaP38P-yON8MJTUuxHo9Q8Zq7g2lzygCX5Ng"

def call(method, path, body=None, expect=None, token=None, headers=None, raw=False, form=None):
    h = {"Content-Type": "application/x-www-form-urlencoded" if form else "application/json", **(headers or {})}
    if token != "-": h["Authorization"] = f"Bearer {token or TOKEN}"
    data = urllib.parse.urlencode(form).encode() if form else None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(API + path, method=method, data=data, headers=h)
    try:
        with urllib.request.urlopen(req) as r:
            if raw: return r.status, r.headers.get("Content-Type"), r.read()
            text = r.read().decode()
            return json.loads(text) if text else None
    except urllib.error.HTTPError as e:
        text = e.read().decode()
        if expect == e.code:
            print(f"{method} {path} -> {e.code} as expected: {text[:160]}")
            return None
        print(f"{method} {path} -> {e.code}: {text}")
        raise

def wait(check, what, seconds=40):
    for _ in range(seconds * 2):
        v = check()
        if v: return v
        time.sleep(0.5)
    raise AssertionError("timed out waiting for " + what)

def user(name, role, branch):
    u = name + U()[:6]
    call("POST", "/users", {"username": u, "fullName": name, "password": "Smoke@12345", "pin": None, "email": None, "phone": None, "branchId": branch,
                            "allowedOutletIds": None, "roles": [role], "mustChangePassword": False})
    return call("POST", "/auth/login", {"username": u, "password": "Smoke@12345"}, token="-")["accessToken"]

lic = call("GET", "/platform/licence")
assert lic["status"] == "Trial" and lic["daysLeft"] > 0 and "memberships" in lic["features"] and lic["inUse"]["branches"] >= 1, lic

# ---------- a second branch, and stock sent to it ----------
main = next(b for b in call("GET", "/branches") if b["isDefault"])
b2 = call("POST", "/branches", {"code": "SB2", "name": "Smoke Beach Annex", "address": None, "phone": None, "email": None, "isActive": True, "isDefault": False,
                                 "currency": "GHS", "timeZone": "Africa/Accra", "businessDayStart": None})
storeA = next(l for l in call("GET", "/inventory/locations") if l["kind"] == "MainStore" and l["branchId"] == main["id"])
storeB = call("POST", "/inventory/locations", {"code": "SB2-MAIN", "name": "Annex store", "kind": "MainStore", "outletId": None, "isDefault": True, "isActive": True, "branchId": b2["id"]})
item = call("POST", "/inventory/items", {"sku": "PLT-WATER", "name": "Voltic water 1.5L (branch test)", "group": "Drinks", "baseUnit": "bottle", "costing": "Average",
                                         "trackBatches": False, "trackExpiry": False, "productId": None, "barcode": None, "lastCost": 5, "isActive": True, "units": None, "reorderLevels": None})
call("POST", "/inventory/receipts", {"id": U(), "locationId": storeA["id"], "supplier": "Voltic", "reference": "PLT-1", "notes": None,
                                     "lines": [{"itemId": item["id"], "qty": 24, "unit": None, "unitCost": 5, "lot": None, "expiry": None}]})
others = call("GET", "/inventory/locations/other-branches", token=user("smoke.storeA", "Storekeeper", main["id"]))
assert any(l["id"] == storeB["id"] for l in others) and not any(l["branchId"] == main["id"] for l in others), others
t = call("POST", "/inventory/transfers", {"id": U(), "fromLocationId": storeA["id"], "toLocationId": storeB["id"], "notes": "Weekend stock for the annex",
                                          "lines": [{"itemId": item["id"], "qty": 6, "unit": None, "note": None}]})
assert t["interBranch"] and t["fromBranchId"] == main["id"] and t["toBranchId"] == b2["id"], t
annex = user("smoke.storeB", "Storekeeper", b2["id"])
call("POST", f"/inventory/transfers/{t['id']}/approve", expect=403, token=annex)       # the sending branch approves
call("POST", f"/inventory/transfers/{t['id']}/approve")
t = call("POST", f"/inventory/transfers/{t['id']}/issue", {"lines": None})
assert t["status"] == "Issued", t
assert any(x["id"] == t["id"] for x in call("GET", "/inventory/transfers?pageSize=200", token=annex)["items"]), "the receiving branch sees what is on its way"
t = call("POST", f"/inventory/transfers/{t['id']}/receive", {"lines": None, "notes": "All there"}, token=annex)
assert t["status"] == "Received" and t["lines"][0]["qtyReceived"] == 6, t
stockB = call("GET", f"/inventory/stock?locationId={storeB['id']}")
rows = stockB["items"] if isinstance(stockB, dict) else stockB
assert any(r["itemId"] == item["id"] and abs(r["qty"] - 6) < 0.001 for r in rows), rows
time.sleep(1)
call("POST", "/accounting/auto-post")
transit = []
for j in call("GET", "/accounting/journals?source=Stock&pageSize=200")["items"]:
    transit += [l for l in call("GET", f"/accounting/journals/{j['id']}")["lines"] if l["accountCode"] == "1240"]
assert len(transit) >= 2 and abs(sum(l["debit"] - l["credit"] for l in transit)) < 0.01 and any(l["debit"] == 30 for l in transit), transit
print("inter-branch transfer: out of", main["code"], "through goods in transit into", b2["code"])

# ---------- the group report ----------
g = call("GET", f"/reports/group?from={iso(today)}&to={iso(today)}")
assert {b["branchId"] for b in g["branches"]} >= {main["id"], b2["id"]}, g["branches"]
assert abs(g["totals"].get("sales.total", 0) - sum(b["metrics"].get("sales.total", 0) for b in g["branches"])) < 0.01, g["totals"]
status, ctype, csv = call("GET", f"/reports/group?from={iso(today)}&to={iso(today)}&format=csv", raw=True)
assert status == 200 and "csv" in ctype and b"Smoke Beach Annex" in csv, (status, ctype)
call("GET", f"/reports/group?from={iso(today - timedelta(days=100))}&to={iso(today)}", expect=400)
print("group report:", len(g["branches"]), "branches,", g["totals"].get("revenue.total"), "takings today")

# ---------- memberships ----------
M = "/memberships"
call("POST", f"{M}/plans", {"code": "GYM1", "name": "Gym monthly", "description": None, "price": 0, "joiningFee": 0, "periodMonths": 1, "visitsPerPeriod": 0, "benefits": None,
                            "isActive": True, "sortOrder": 0}, expect=400)
gym = call("POST", f"{M}/plans", {"code": "GYM1", "name": "Gym monthly", "description": "Gym and pool", "price": 250, "joiningFee": 50, "periodMonths": 1, "visitsPerPeriod": 0,
                                  "benefits": ["Gym", "Pool", "Gym"], "isActive": True, "sortOrder": 0})
assert gym["benefits"] == ["Gym", "Pool"], gym
mid = U()
m = call("POST", f"{M}/members", {"id": mid, "planId": gym["id"], "guestId": None, "fullName": "Adwoa Member-Smoke", "phone": "024 777 1000", "email": "adwoa.m@example.com",
                                  "startOn": None, "autoRenew": True, "notes": None})
assert call("POST", f"{M}/members", {"id": mid, "planId": gym["id"], "guestId": None, "fullName": "Adwoa Member-Smoke", "phone": None, "email": None, "startOn": None,
                                     "autoRenew": True, "notes": None})["member"]["number"] == m["member"]["number"], "joining is idempotent"
assert m["member"]["status"] == "Pending" and m["guestId"] and len(m["member"]["code"]) == 8 and len(m["invoices"]) == 1 and m["invoices"][0]["total"] == 300, m
code = m["member"]["code"]
door = call("POST", f"{M}/check-in", {"code": code, "facility": "Gym"})
assert not door["allowed"] and door["reason"] and door["visit"] is None, door
inv = m["invoices"][0]
cash = next(a for a in call("GET", f"{M}/accounts") if a["subType"] == "Cash")
call("POST", f"{M}/payments", {"id": U(), "invoiceId": inv["id"], "amount": 400, "accountId": cash["id"], "reference": None, "date": None}, expect=400)
m = call("POST", f"{M}/payments", {"id": U(), "invoiceId": inv["id"], "amount": 100, "accountId": cash["id"], "reference": None, "date": None})
assert m["member"]["status"] == "Pending" and m["member"]["balance"] == 200, m["member"]
pid = U()
m = call("POST", f"{M}/payments", {"id": pid, "invoiceId": inv["id"], "amount": 200, "accountId": cash["id"], "reference": None, "date": None})
m = call("POST", f"{M}/payments", {"id": pid, "invoiceId": inv["id"], "amount": 200, "accountId": cash["id"], "reference": None, "date": None})   # repeated: recorded once
assert m["member"]["status"] == "Active" and m["member"]["paidThrough"] and len(m["payments"]) == 2 and m["invoices"][0]["status"] == "Paid", m
door = call("POST", f"{M}/check-in", {"code": code.lower()[:4] + "-" + code.lower()[4:], "facility": "Gym"})
assert door["allowed"] and door["visit"] and door["visitsLeft"] is None, door
again = call("POST", f"{M}/check-in", {"code": m["member"]["number"], "facility": "Gym"})
assert again["allowed"] and again["warning"] == "Already checked in." and again["visit"]["id"] == door["visit"]["id"], again
call("POST", f"{M}/check-in", {"code": "ZZZZZZZZ", "facility": None}, expect=404)
fees = [l for j in call("GET", "/accounting/journals?source=MembershipPayment&pageSize=50")["items"] for l in call("GET", f"/accounting/journals/{j['id']}")["lines"] if l["accountCode"] == "4080"]
assert round(sum(l["credit"] for l in fees), 2) == 300, fees
# Renewing early raises the next period's invoice; paying it by the simulated gateway's card page records it by itself.
m = call("POST", f"{M}/members/{mid}/renew")
nxt = next(i for i in m["invoices"] if i["status"] == "Open")
assert nxt["total"] == 250 and nxt["joiningFee"] == 0 and nxt["periodFrom"] > m["invoices"][-1]["periodFrom"], m["invoices"]
call("POST", f"{M}/members/{mid}/renew", expect=409)
charge = call("POST", "/payments/charges", {"id": U(), "purpose": "Membership", "purposeId": nxt["id"], "purposeRef": nxt["number"], "amount": 250, "channel": "Link", "phone": None, "network": None})
qs = urllib.parse.parse_qs(urllib.parse.urlparse(charge["checkoutUrl"]).query)
call("POST", "/public/payments/simulated/pay", token="-", raw=True, form={"reference": qs["reference"][0]})   # no return address: the page just says paid
m = call("POST", f"{M}/invoices/{nxt['id']}/charges/{charge['id']}/check")
assert next(i for i in m["invoices"] if i["id"] == nxt["id"])["status"] == "Paid" and any(p["method"] == "Gateway" for p in m["payments"]), m
time.sleep(2)
assert len(call("GET", f"{M}/members/{mid}")["payments"]) == 3, "the gateway payment is recorded once (page and outbox)"
s = call("GET", f"{M}/summary")
assert s["active"] >= 1 and s["visitsToday"] >= 1 and s["collectedThisMonth"] >= 550, s  # before the renewal-run member below
# The renewal run (the hourly worker is off in CI): with 30 grace days, a member who started 28 days ago is near the end of their month,
# so the run raises the renewal invoice and queues one reminder; running again does neither twice.
call("PUT", "/settings", {"branchId": None, "values": {"memberships.grace_days": "30"}})
late = call("POST", f"{M}/members", {"id": U(), "planId": gym["id"], "guestId": None, "fullName": "Esi Renewal-Smoke", "phone": "024 777 2000", "email": None,
                                     "startOn": iso(today - timedelta(days=28)), "autoRenew": True, "notes": None})
late = call("POST", f"{M}/payments", {"id": U(), "invoiceId": late["invoices"][0]["id"], "amount": 300, "accountId": cash["id"], "reference": None, "date": None})
assert late["member"]["status"] == "Active" and late["member"]["paidThrough"] <= iso(today + timedelta(days=7)), late["member"]
run = call("POST", f"{M}/run")
assert run["invoiced"] >= 1 and run["reminded"] >= 1, run
again = call("GET", f"{M}/members/{late['member']['id']}")
renewal = [i for i in again["invoices"] if i["status"] == "Open"]
assert len(renewal) == 1 and renewal[0]["reminderSentAt"] and renewal[0]["periodFrom"] > late["member"]["paidThrough"], again["invoices"]
call("POST", f"{M}/run")
assert len([i for i in call("GET", f"{M}/members/{late['member']['id']}")["invoices"] if i["status"] == "Open"]) == 1, "one renewal invoice only"
call("PUT", "/settings", {"branchId": None, "values": {"memberships.grace_days": "7"}})
cashier = user("smoke.cashier", "Cashier", None)
call("GET", f"{M}/members", expect=403, token=cashier)
desk = user("smoke.desk", "Receptionist", None)
assert call("POST", f"{M}/check-in", {"code": code, "facility": "Pool"}, token=desk)["allowed"] is True
print("memberships: joined, paid at the desk and online, let in at the door")

# ---------- Sprint 5.5: facilities, a gym-only plan, day passes, a facility attendant, deleting set-up ----------
fac = lambda code, name, dp, price: call("POST", f"{M}/facilities", {"code": code, "name": name, "description": None, "dayPassEnabled": dp, "dayPassPrice": price,
                                                                       "isActive": True, "sortOrder": 0, "staffIds": []})
call("POST", f"{M}/facilities", {"code": "BAD", "name": "Bad", "description": None, "dayPassEnabled": True, "dayPassPrice": 0, "isActive": True, "sortOrder": 0, "staffIds": []}, expect=400)
gymf, pool = fac("GYM", "Gym", True, 40), fac("POOL", "Swimming pool", False, 0)
plan = lambda code, name, ids: {"code": code, "name": name, "description": None, "price": 150, "joiningFee": 0, "periodMonths": 1, "visitsPerPeriod": 0, "benefits": None,
                                "isActive": True, "sortOrder": 5, "facilityIds": ids}
gymonly = call("POST", f"{M}/plans", plan("GYMONLY", "Gym only", [gymf["id"]]))
assert gymonly["facilityIds"] == [gymf["id"]], gymonly
g = call("POST", f"{M}/members", {"id": U(), "planId": gymonly["id"], "guestId": None, "fullName": "Kojo Gym-Smoke", "phone": "024 777 3000", "email": None,
                                  "startOn": None, "autoRenew": True, "notes": None})
g = call("POST", f"{M}/payments", {"id": U(), "invoiceId": g["invoices"][0]["id"], "amount": 150, "accountId": cash["id"], "reference": None, "date": None})
gcode = g["member"]["code"]
call("POST", f"{M}/check-in", {"code": gcode, "facility": None}, expect=400)            # facilities exist now: say which one
no = call("POST", f"{M}/check-in", {"code": gcode, "facility": None, "facilityId": pool["id"]})
assert not no["allowed"] and "does not include" in no["reason"], no
yes = call("POST", f"{M}/check-in", {"code": gcode, "facility": None, "facilityId": gymf["id"]})
assert yes["allowed"] and yes["visit"]["facility"] == "Gym" and yes["facilityName"] == "Gym", yes
assert call("POST", f"{M}/check-in", {"code": code, "facility": None, "facilityId": pool["id"]})["allowed"], "a plan with no facilities listed covers them all"

dp = call("POST", f"{M}/day-passes", {"id": U(), "facilityId": gymf["id"], "fullName": "Walk-in Visitor", "phone": None, "validOn": None, "accountId": cash["id"], "reference": None})
assert dp["price"] == 40 and len(dp["code"]) == 8 and dp["usedAt"] is None, dp
call("POST", f"{M}/day-passes", {"id": U(), "facilityId": pool["id"], "fullName": "Pool Visitor", "phone": None, "validOn": None, "accountId": cash["id"], "reference": None}, expect=400)
wrong = call("POST", f"{M}/check-in", {"code": dp["code"], "facility": None, "facilityId": pool["id"]})
assert not wrong["allowed"] and wrong["member"] is None and "Gym" in wrong["reason"], wrong
inn = call("POST", f"{M}/check-in", {"code": dp["code"], "facility": None, "facilityId": gymf["id"]})
assert inn["allowed"] and inn["dayPass"]["usedAt"] and inn["member"] is None, inn
assert call("POST", f"{M}/check-in", {"code": dp["code"], "facility": None, "facilityId": gymf["id"]})["warning"] == "Already checked in."
call("POST", f"{M}/day-passes/{dp['id']}/void", {"reason": "test"}, expect=409)
dp2 = call("POST", f"{M}/day-passes", {"id": U(), "facilityId": gymf["id"], "fullName": "Changed Mind", "phone": None, "validOn": None, "accountId": cash["id"], "reference": None})
assert call("POST", f"{M}/day-passes/{dp2['id']}/void", {"reason": "Changed their mind"})["voidedAt"]
assert "cancelled" in call("POST", f"{M}/check-in", {"code": dp2["code"], "facility": None, "facilityId": gymf["id"]})["reason"]
dpj = [l for j in call("GET", "/accounting/journals?source=DayPass&pageSize=50")["items"] for l in call("GET", f"/accounting/journals/{j['id']}")["lines"] if l["accountCode"] == "4080"]
assert round(sum(l["credit"] for l in dpj), 2) == 80, dpj      # two passes sold (one later cancelled: reversed by a DayPassVoid entry)
assert len(call("GET", f"{M}/day-passes")) >= 2

# A pool attendant: checks people in at the pool only, sees no member records.
attu = "smoke.attendant" + U()[:6]
call("POST", "/users", {"username": attu, "fullName": "Smoke Pool Attendant", "password": "Smoke@12345", "pin": None, "email": None, "phone": None, "branchId": None,
                        "allowedOutletIds": None, "roles": ["Facility Attendant"], "mustChangePassword": False})
att = call("POST", "/auth/login", {"username": attu, "password": "Smoke@12345"}, token="-")["accessToken"]
attid = next(o["id"] for o in call("GET", f"{M}/facilities/staff-options") if o["name"] == "Smoke Pool Attendant")
pool = call("PUT", f"{M}/facilities/{pool['id']}", {"code": "POOL", "name": "Swimming pool", "description": None, "dayPassEnabled": False, "dayPassPrice": 0, "isActive": True,
                                                     "sortOrder": 10, "staffIds": [attid]})
assert pool["staffIds"] == [attid], pool
d = call("GET", f"{M}/desk", token=att)
assert d["restricted"] and [f["id"] for f in d["facilities"]] == [pool["id"]] and d["canSell"] and not d["canManage"], d
assert call("POST", f"{M}/check-in", {"code": code, "facility": None}, token=att)["allowed"], "the attendant's only facility is used by itself"
call("POST", f"{M}/check-in", {"code": code, "facility": None, "facilityId": gymf["id"]}, token=att, expect=403)
call("POST", f"{M}/day-passes", {"id": U(), "facilityId": gymf["id"], "fullName": "X", "phone": None, "validOn": None, "accountId": cash["id"], "reference": None}, token=att, expect=403)
call("GET", f"{M}/members", token=att, expect=403)
call("GET", "/catalogue/products", token=att, expect=403)

# Deleting set-up: unused goes, used is switched off, and the code can be used again.
sauna = fac("SAUNA", "Sauna", False, 0)
call("PUT", f"{M}/plans/{gymonly['id']}", plan("GYMONLY", "Gym only", [gymf["id"], sauna["id"]]))
r = call("DELETE", f"/items/facility/{sauna['id']}")
assert r["result"] == "deleted", r
assert next(p for p in call("GET", f"{M}/plans") if p["id"] == gymonly["id"])["facilityIds"] == [gymf["id"]], "a deleted facility leaves the plans"
r = call("DELETE", f"/items/facility/{gymf['id']}")
assert r["result"] == "switched-off" and any("visits" in u["what"] for u in r["usedIn"]), r
assert not next(f for f in call("GET", f"{M}/facilities") if f["id"] == gymf["id"])["isActive"]
tmp = call("POST", f"{M}/plans", plan("TMPDEL", "Temporary", []))
assert call("DELETE", f"/items/membership-plan/{tmp['id']}")["result"] == "deleted"
assert call("POST", f"{M}/plans", plan("TMPDEL", "Temporary again", []))["code"] == "TMPDEL", "the code of a deleted plan can be used again"
assert call("DELETE", f"/items/membership-plan/{gymonly['id']}")["result"] == "switched-off"
call("DELETE", f"/items/facility/{pool['id']}", token=att, expect=403)
call("DELETE", f"/items/nothing/{U()}", expect=404)
print("facilities: gym-only plan, day passes, a pool attendant, delete or switch off")

# ---------- branding ----------
b = call("GET", "/branding", token="-")
assert b["productName"] == "Osampim POS" and b["logoUrl"] is None, b
png = base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==")
call("PUT", "/platform/branding", {"productName": "Smoke Hotels", "shortName": "Smoke", "logoDataUrl": "data:image/svg+xml;base64," + base64.b64encode(b"<svg/>").decode(),
                                   "removeLogo": False, "primaryColor": "#0E7490", "supportEmail": None, "supportPhone": None, "supportUrl": None, "showPoweredBy": False}, expect=400)
b = call("PUT", "/platform/branding", {"productName": "Smoke Hotels", "shortName": "Smoke", "logoDataUrl": "data:image/png;base64," + base64.b64encode(png).decode(),
                                       "removeLogo": False, "primaryColor": "#0E7490", "supportEmail": "help@smoke.example", "supportPhone": "030 222 0000", "supportUrl": None, "showPoweredBy": False})
assert b["productName"] == "Smoke Hotels" and b["logoUrl"] and not b["showPoweredBy"] and b["whiteLabel"], b
status, ctype, body = call("GET", b["logoUrl"].replace("/api", "", 1), token="-", raw=True)
assert status == 200 and ctype == "image/png" and body == png, (status, ctype)
call("PUT", "/platform/branding", {"productName": "x", "shortName": None, "logoDataUrl": None, "removeLogo": False, "primaryColor": None, "supportEmail": None,
                                   "supportPhone": None, "supportUrl": None, "showPoweredBy": True}, expect=403, token=desk)

# ---------- webhooks to a receiver on this machine ----------
got = []
class Hook(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        body = self.rfile.read(int(self.headers["Content-Length"]))
        got.append((dict(self.headers), body))
        self.send_response(500 if b'"ping"' in body and len(got) == 1 else 200); self.end_headers()
    def log_message(self, *a): pass
srv = http.server.HTTPServer(("127.0.0.1", 9099), Hook)
threading.Thread(target=srv.serve_forever, daemon=True).start()
call("POST", "/platform/webhooks", {"name": "Bad", "url": "ftp://x", "events": ["order.closed"], "active": True}, expect=400)
call("POST", "/platform/webhooks", {"name": "Bad", "url": "http://127.0.0.1:9099/hook", "events": ["nope"], "active": True}, expect=400)
hook = call("POST", "/platform/webhooks", {"name": "Smoke receiver", "url": "http://127.0.0.1:9099/hook", "events": ["reservation.changed", "membership.changed", "membership.payment"], "active": True})
secret, hid = hook["secret"], hook["webhook"]["id"]
assert secret.startswith("whsec_") and "secret" not in json.dumps(call("GET", "/platform/webhooks"))
call("POST", f"/platform/webhooks/{hid}/test")
call("POST", "/platform/webhooks/run")
d = call("GET", f"/platform/webhooks/{hid}/deliveries")
assert d[0]["event"] == "ping" and d[0]["status"] == "Pending" and d[0]["attempts"] == 1 and d[0]["lastStatusCode"] == 500, d   # the receiver failed the first time
call("POST", f"/platform/webhooks/deliveries/{d[0]['id']}/retry")
call("POST", "/platform/webhooks/run")
assert call("GET", f"/platform/webhooks/{hid}/deliveries")[0]["status"] == "Sent"
headers, body = got[-1]
sig = dict(p.split("=", 1) for p in headers["X-Osampim-Signature"].split(","))
assert hmac.compare_digest(sig["v1"], hmac.new(secret.encode(), (sig["t"] + ".").encode() + body, hashlib.sha256).hexdigest()), headers
assert headers["X-Osampim-Event"] == "ping" and abs(int(sig["t"]) - time.time()) < 120
m2 = call("POST", f"{M}/members", {"id": U(), "planId": gym["id"], "guestId": None, "fullName": "Kofi Hook-Smoke", "phone": None, "email": "kofi.h@example.com",
                                   "startOn": None, "autoRenew": False, "notes": None})
call("POST", f"{M}/payments", {"id": U(), "invoiceId": m2["invoices"][0]["id"], "amount": 300, "accountId": cash["id"], "reference": "W1", "date": None})
time.sleep(1)
call("POST", "/platform/webhooks/run")
events = [json.loads(bd) for _, bd in got]
assert any(e["event"] == "membership.payment" and e["data"]["number"] == m2["member"]["number"] for e in events), events
assert any(e["event"] == "membership.changed" and e["data"]["status"] == "Active" and e["data"]["number"] == m2["member"]["number"] for e in events), events
print("webhooks:", len(got), "deliveries signed and received")

# ---------- the public API ----------
call("POST", "/platform/api-keys", {"name": "x", "scopes": ["everything"], "branchId": None, "expiresOn": None}, expect=400)
k = call("POST", "/platform/api-keys", {"name": "Smoke website", "scopes": ["rooms.read", "reservations.read", "reservations.write", "reports.read", "memberships.read"],
                                        "branchId": None, "expiresOn": None})
key = k["secret"]
assert key.startswith("osp_") and len(key) == 36 and k["key"]["prefix"] == key[:16], k
V = lambda method, path, body=None, expect=None, key=key: call(method, "/v1" + path, body, expect, token="-", headers={"Authorization": "Bearer " + key} if key else None)
V("GET", "/me", expect=401, key=None)
V("GET", "/me", expect=401, key=key[:-2] + "xx")
me = call("GET", "/v1/me", token="-", headers={"X-Api-Key": key})
assert me["name"] == "Smoke website" and "rooms.read" in me["scopes"], me
V("GET", "/outlets", expect=403)                                   # no catalogue.read
rt = V("GET", "/room-types")
assert rt["roomTypes"] and rt["ratePlans"], rt
arr, dep = today + timedelta(days=45), today + timedelta(days=47)
av = V("GET", f"/availability?arrival={iso(arr)}&departure={iso(dep)}&adults=2")
offer = next(o for o in av["offers"] if o["available"] > 0)
rid = U()
bk = V("POST", "/reservations", {"reservationId": rid, "arrival": iso(arr), "departure": iso(dep), "rooms": [{"roomTypeId": offer["roomTypeId"], "ratePlanId": offer["ratePlanId"], "adults": 2, "children": 0}],
                                 "guest": {"fullName": "Api Booker-Smoke", "phone": "024 888 1000", "email": "api.booker@example.com", "nationality": None}, "specialRequests": "From the website", "eta": None})
assert bk["reservationId"] == rid and bk["number"], bk
view = V("GET", f"/reservations/{rid}")
assert view["number"] == bk["number"] and view["guestName"] == "Api Booker-Smoke", view
V("GET", f"/reservations/{U()}", expect=404)
st = V("GET", f"/members/{code}")
assert st["mayEnter"] and st["status"] == "Active" and st["number"] == m["member"]["number"], st
daily = V("GET", f"/reports/daily?from={iso(today - timedelta(days=1))}&to={iso(today)}")
assert len(daily["days"]) == 2 and not any(k_.startswith("now.") for k_ in daily["days"][1]["metrics"]), daily
V("GET", f"/reports/daily?from={iso(today - timedelta(days=40))}&to={iso(today)}", expect=400)
def booked():
    call("POST", "/platform/webhooks/run")
    return any(json.loads(bd)["event"] == "reservation.changed" and json.loads(bd)["data"]["reservationId"] == rid for _, bd in got)
wait(booked, "the API booking to reach the webhook")
assert call("GET", "/platform/api-keys")[0]["lastUsedAt"]
call("POST", f"/platform/api-keys/{k['key']['id']}/revoke")
V("GET", "/me", expect=401)
print("public API: keys, scopes, booking and member standing ok")

# ---------- the licence ----------
call("PUT", "/platform/licence", {"licence": "OSL1.bm90IGEgbGljZW5jZQ.AAAA"}, expect=400)
tampered = CI_LICENCE.split(".")
tampered[1] = tampered[1][:-4] + ("AAAA" if tampered[1][-4:] != "AAAA" else "BBBB")
call("PUT", "/platform/licence", {"licence": ".".join(tampered)}, expect=400)
call("PUT", "/platform/licence", {"licence": CI_LICENCE}, expect=403, token=desk)
lic = call("PUT", "/platform/licence", {"licence": CI_LICENCE})
assert lic["status"] == "Active" and lic["customer"] == "Osampim CI" and lic["limits"]["branches"] == 1 and "memberships" not in lic["features"], lic
call("POST", f"{M}/plans", {"code": "SPA", "name": "Spa", "description": None, "price": 100, "joiningFee": 0, "periodMonths": 1, "visitsPerPeriod": 4, "benefits": None, "isActive": True, "sortOrder": 1}, expect=402)
assert call("GET", f"{M}/plans"), "reading stays open"
call("POST", "/branches", {"code": "SB3", "name": "Too many", "address": None, "phone": None, "email": None, "isActive": True, "isDefault": False,
                           "currency": "GHS", "timeZone": "Africa/Accra", "businessDayStart": None}, expect=402)
assert any(b["id"] == b2["id"] for b in call("GET", "/branches")), "branches over the limit keep working"
assert call("GET", "/branding", token="-")["productName"] == "Smoke Hotels"    # white label is in this licence
lic = call("GET", "/platform/licence")
assert lic["inUse"]["branches"] == 2 and lic["licenceInstalledByName"], lic
print("platform smoke test passed")
import os, runpy
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-intelligence.py"), run_name="__main__")
