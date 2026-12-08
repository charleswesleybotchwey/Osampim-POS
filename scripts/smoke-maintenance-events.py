"""CI smoke test for maintenance and events (Sprint 3.5): asset register with acquisition, depreciation and disposal; tickets with photos, room blocking,
assignment, labour, spare parts from stores, outside costs, resolve and close; preventive schedules raised by the hour meter; fuel and property meters;
event venues and packages, venue clashes, quotation, deposit-gated confirmation, payments, expenses, the final invoice at the final head count,
cancellation with a fee and refunds — each checked against the general ledger."""
import json, sys, uuid, datetime, urllib.request, urllib.error, urllib.parse

API = "http://localhost:5000/api"
TOKEN = sys.argv[1]
U = lambda: str(uuid.uuid4())
today = datetime.date.today()
now = datetime.datetime.now(datetime.timezone.utc)
iso = lambda d: d.isoformat()
PNG = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="

def call(method, path, body=None, expect=None, token=None):
    req = urllib.request.Request(API + path, method=method, data=None if body is None else json.dumps(body).encode(),
                                 headers={"Authorization": f"Bearer {token or TOKEN}", "Content-Type": "application/json"})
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

def user(name, role):
    u = f"smoke.{name}" + U()[:6]
    call("POST", "/users", {"username": u, "fullName": f"Smoke {name.title()}", "password": "Smoke@12345", "pin": None, "email": None, "phone": None, "branchId": None,
                            "allowedOutletIds": None, "roles": [role], "mustChangePassword": False})
    me = call("POST", "/auth/login", {"username": u, "password": "Smoke@12345"}, token="-")
    return me["accessToken"], me["user"]["id"]

def tb():
    rows = call("GET", "/accounting/reports/trial-balance")
    return lambda code: next((round(r["debit"] - r["credit"], 2) for r in rows["rows"] if r["code"] == code), 0), rows

M = "/maintenance"
accounts = {a["code"]: a["id"] for a in call("GET", f"{M}/accounts")}
bank, cash = accounts["1020"], accounts["1010"]
tech_token, tech_id = user("tech", "Maintenance Officer")
recep_token, _ = user("recep", "Receptionist")

# ---------- asset register ----------
start = (today.replace(day=1) - datetime.timedelta(days=40)).replace(day=1)     # two months back
last_month = (today.replace(day=1) - datetime.timedelta(days=1)).replace(day=1)
dr0, _ = tb()
gen = call("POST", "/assets", {"code": "GEN-01", "name": "Standby generator 100 kVA", "category": "Generator", "location": "Plant room", "roomId": None, "serial": "PK100-778",
    "make": "Perkins", "model": "P100", "supplier": "Power Systems Ltd", "purchaseDate": iso(start), "cost": 60000, "salvageValue": 6000, "usefulLifeMonths": 60,
    "depreciationStart": None, "warrantyUntil": iso(today + datetime.timedelta(days=20)), "meterUnit": "hours", "isCritical": True, "notes": None, "paidFromAccountId": bank})
assert gen["monthlyDepreciation"] == 900 and gen["bookValue"] == 60000 and gen["underWarranty"], gen
call("POST", "/assets", {"code": "GEN-01", "name": "x", "category": "Generator", "location": None, "roomId": None, "serial": None, "make": None, "model": None, "supplier": None,
    "purchaseDate": iso(today), "cost": 1, "salvageValue": 0, "usefulLifeMonths": 0, "depreciationStart": None, "warrantyUntil": None, "meterUnit": None, "isCritical": False, "notes": None}, expect=409)
dr, _ = tb()
assert dr("1500") - dr0("1500") == 60000 and dr("1020") - dr0("1020") == -60000, (dr("1500"), dr0("1500"))

prev = call("GET", f"/assets/depreciation/preview?year={last_month.year}&month={last_month.month}")
line = next(l for l in prev["lines"] if l["assetId"] == gen["id"])
assert line["amount"] == 1800 and line["months"] == 2, line                       # two months caught up
run = call("POST", "/assets/depreciation", {"year": last_month.year, "month": last_month.month})
assert run["total"] >= 1800, run
call("POST", "/assets/depreciation", {"year": last_month.year, "month": last_month.month}, expect=409)
call("POST", "/assets/depreciation", {"year": today.year + 1, "month": 1}, expect=400)
dr, _ = tb()
assert dr("6150") - dr0("6150") == run["total"] and dr("1510") - dr0("1510") == -run["total"]

# ---------- tickets ----------
rooms = [r for r in call("GET", f"{M}/rooms") if not r["isOccupied"]]
assert rooms, "the front desk smoke created rooms"
techs = call("GET", f"{M}/technicians")
assert any(t["id"] == tech_id for t in techs), techs
ticket = None
for room in rooms:
    tid = U()
    body = {"id": tid, "title": "AC leaking water onto the carpet", "description": "Guest reported dripping from the split unit.", "category": "Air conditioning", "priority": "Urgent",
            "location": None, "roomId": room["id"], "assetId": None, "blockRoom": True, "blockUntil": iso(today + datetime.timedelta(days=2)), "assignTo": tech_id,
            "photos": [{"name": "leak.png", "contentType": "image/png", "data": PNG}]}
    try:
        ticket = call("POST", f"{M}/tickets", body)
        break
    except urllib.error.HTTPError as e:
        if e.code != 409: raise
assert ticket, "no room could be blocked"
s = ticket["summary"]
assert s["number"].startswith("MT") and s["status"] == "Assigned" and s["roomBlocked"] and s["photos"] == 1 and s["assignedToName"] == "Smoke Tech", s
assert call("POST", f"{M}/tickets", body)["summary"]["id"] == ticket["summary"]["id"], "creating the same ticket twice is a replay"
# a receptionist reports a fault but cannot block rooms or manage tickets
call("POST", f"{M}/tickets", {"id": U(), "title": "Lobby bulb out", "description": None, "category": "Electrical", "priority": "Low", "location": "Lobby", "roomId": None,
                              "assetId": None, "blockRoom": False, "blockUntil": None, "assignTo": None, "photos": None}, token=recep_token)
call("POST", f"{M}/tickets", {"id": U(), "title": "x", "description": None, "category": "Electrical", "priority": "Low", "location": None, "roomId": rooms[0]["id"],
                              "assetId": None, "blockRoom": True, "blockUntil": None, "assignTo": None, "photos": None}, token=recep_token, expect=403)
mine = call("GET", f"{M}/tickets", token=recep_token)
assert len(mine) == 1 and mine[0]["title"] == "Lobby bulb out", mine
call("POST", f"{M}/tickets/{ticket['summary']['id']}/status", {"status": "InProgress", "note": None}, token=recep_token, expect=403)
photo = ticket["photoList"][0]
assert call("GET", f"{M}/tickets/{s['id']}") ["photoList"][0]["id"] == photo["id"]

tid = s["id"]
t = call("POST", f"{M}/tickets/{tid}/status", {"status": "InProgress", "note": None}, token=tech_token)
assert t["summary"]["status"] == "InProgress" and t["startedAt"], t["summary"]
t = call("POST", f"{M}/tickets/{tid}/work", {"minutes": 90, "labourCost": 150, "note": "Cleared the condensate drain, replaced the hose"}, token=tech_token)
item = next(i for i in call("GET", f"{M}/stock/items?search=ACC-RICE") if i["sku"] == "ACC-RICE")
loc = call("GET", f"{M}/stock/locations")[0]
pid = U()
t = call("POST", f"{M}/tickets/{tid}/parts", {"id": pid, "locationId": loc["id"], "itemId": item["id"], "qty": 1}, token=tech_token)
t = call("POST", f"{M}/tickets/{tid}/parts", {"id": pid, "locationId": loc["id"], "itemId": item["id"], "qty": 1}, token=tech_token)
assert len(t["parts"]) == 1 and t["parts"][0]["stockDocumentNumber"].startswith("ISS") and t["partsCost"] > 0, t["parts"]
cid = U()
t = call("POST", f"{M}/tickets/{tid}/costs", {"id": cid, "description": "Refrigerant top-up by contractor", "amount": 400, "paidFromAccountId": cash})
t = call("POST", f"{M}/tickets/{tid}/costs", {"id": cid, "description": "Refrigerant top-up by contractor", "amount": 400, "paidFromAccountId": cash})
assert t["externalCost"] == 400 and t["labourMinutes"] == 90, t
dr, _ = tb()
assert dr("6040") - dr0("6040") == 400, dr("6040")
call("POST", f"{M}/tickets/{tid}/close", {"reopen": False, "note": None}, expect=409)        # not resolved yet
call("POST", f"{M}/tickets/{tid}/resolve", {"resolution": ""}, token=tech_token, expect=400)
t = call("POST", f"{M}/tickets/{tid}/resolve", {"resolution": "Drain cleared, unit regassed, tested 2 hours"}, token=tech_token)
assert t["summary"]["status"] == "Resolved" and not t["summary"]["roomBlocked"], t["summary"]
t = call("POST", f"{M}/tickets/{tid}/close", {"reopen": True, "note": "Still dripping slightly"})
assert t["summary"]["status"] == "InProgress"
t = call("POST", f"{M}/tickets/{tid}/resolve", {"resolution": "Re-sealed the tray"}, token=tech_token)
t = call("POST", f"{M}/tickets/{tid}/close", {"reopen": False, "note": "Checked with the guest"})
assert t["summary"]["status"] == "Closed" and any(l["kind"] == "Part" for l in t["log"]) and len(t["log"]) >= 8, [l["kind"] for l in t["log"]]
call("POST", f"{M}/tickets/{tid}/work", {"minutes": 10, "labourCost": 0, "note": "x"}, token=tech_token, expect=409)

# ---------- fuel, meter-driven preventive maintenance, property meters ----------
sched = call("POST", f"{M}/schedules", {"assetId": gen["id"], "title": "Generator 250-hour service", "instructions": "Oil, oil filter, fuel filter, coolant check", "category": "Generator",
    "priority": "High", "everyDays": 90, "everyMeter": 250, "nextDue": iso(today + datetime.timedelta(days=60)), "assignedTo": tech_id, "isActive": True})
assert not sched["due"], sched
f1 = call("POST", f"{M}/fuel", {"id": U(), "assetId": gen["id"], "date": iso(today - datetime.timedelta(days=5)), "litres": 150, "unitPrice": 14, "meter": 1000, "supplier": "GOIL",
    "paidFromAccountId": cash, "note": None})
assert f1["amount"] == 2100 and f1["posted"], f1
f2 = call("POST", f"{M}/fuel", {"id": U(), "assetId": gen["id"], "date": iso(today), "litres": 200, "unitPrice": 14.5, "meter": 1260, "supplier": "GOIL", "paidFromAccountId": cash, "note": None})
assert f2["consumption"] == round(200 / 260, 3), f2
call("POST", f"{M}/fuel", {"id": U(), "assetId": gen["id"], "date": iso(today), "litres": 10, "unitPrice": 14.5, "meter": 900, "supplier": None, "paidFromAccountId": None, "note": None}, expect=400)
dr, _ = tb()
assert dr("6030") - dr0("6030") == 2100 + 2900, dr("6030")
assert next(x for x in call("GET", f"{M}/schedules") if x["id"] == sched["id"])["due"], "1,260 hours run since the schedule started"
gen_r = call("POST", f"{M}/schedules/generate")
assert gen_r["created"] >= 1, gen_r
pm = next(x for x in call("GET", f"{M}/tickets?assetId={gen['id']}") if x["preventive"])
assert pm["assignedToName"] == "Smoke Tech" and pm["status"] == "Assigned", pm
assert call("POST", f"{M}/schedules/generate")["created"] == 0, "no second ticket while one is open"
dash = call("GET", f"{M}/dashboard")
assert dash["open"] >= 2 and dash["warrantiesEnding"] >= 1, dash

meter = call("POST", f"{M}/meters", {"name": "ECG main meter", "kind": "Electricity", "unit": None, "rate": 1.2, "initialReading": 5000, "isActive": True})
r1 = call("POST", f"{M}/readings", {"id": U(), "meterId": meter["id"], "date": iso(today), "reading": 5400, "rollover": None, "note": None})
assert r1["units"] == 400 and r1["cost"] == 480, r1
call("POST", f"{M}/readings", {"id": U(), "meterId": meter["id"], "date": iso(today), "reading": 5300, "rollover": None, "note": None}, expect=400)

# ---------- disposal ----------
call("POST", f"/assets/{gen['id']}/dispose", {"date": iso(today), "proceeds": 50000, "accountId": bank, "reason": "Sold on upgrade"}, expect=409)   # open service ticket
call("POST", f"{M}/tickets/{pm['id']}/resolve", {"resolution": "Serviced at 1,260 h"}, token=tech_token)
sc = next(x for x in call("GET", f"{M}/schedules") if x["id"] == sched["id"])
assert sc["lastMeter"] == 1260 and sc["lastDone"] == iso(today) and not sc["due"], sc
hist = call("GET", f"/assets/{gen['id']}")
assert len(hist["tickets"]) == 1 and len(hist["fuel"]) == 2 and hist["depreciation"][0]["amount"] == 1800, hist
before, _ = tb()
gone = call("POST", f"/assets/{gen['id']}/dispose", {"date": iso(today), "proceeds": 50000, "accountId": bank, "reason": "Sold on upgrade"})
assert gone["status"] == "Disposed" and gone["accumulatedDepreciation"] == 1800, gone
dr, _ = tb()
assert dr("1500") - dr0("1500") == 0 and dr("1510") - dr0("1510") == 0, (dr("1500"), dr("1510"))
assert dr("4260") - before("4260") == 8200, dr("4260")                          # book value 58,200 sold for 50,000

# ---------- events ----------
E = "/events"
hall = call("POST", f"{E}/venues", {"code": "HALL", "name": "Grand Hall", "capacitySeated": 250, "capacityStanding": 400, "hourlyRate": 500, "halfDayRate": 1800, "fullDayRate": 3000,
    "bufferMinutes": 60, "isActive": True, "notes": None})
garden = call("POST", f"{E}/venues", {"code": "GARDEN", "name": "Garden", "capacitySeated": 120, "capacityStanding": 200, "hourlyRate": 300, "halfDayRate": 1000, "fullDayRate": 1800,
    "bufferMinutes": 30, "isActive": True, "notes": None})
pkg = call("POST", f"{E}/packages", {"name": "Classic wedding", "kind": "Wedding", "description": "Buffet, soft drinks, decor", "minimumGuests": 100, "isActive": True, "items": [
    {"category": "Catering", "description": "Wedding buffet", "qty": 1, "unitPrice": 150, "perGuest": True},
    {"category": "Beverage", "description": "Soft drinks and water", "qty": 1, "unitPrice": 50, "perGuest": True},
    {"category": "Decor", "description": "Hall decoration", "qty": 1, "unitPrice": 5000, "perGuest": False}]})
assert pkg["pricePerGuest"] == 200 and pkg["fixedPrice"] == 5000, pkg
st, en = now - datetime.timedelta(hours=2), now + datetime.timedelta(hours=5)
wid = U()
def wedding(guests=200, lines=None, venues=None):
    return {"id": wid, "title": "Mensah–Owusu wedding reception", "kind": "Wedding", "clientName": "Kofi Mensah", "clientPhone": "0244111222", "clientEmail": None,
            "clientCompany": None, "clientTin": None, "guests": guests, "startAt": st.isoformat(), "endAt": en.isoformat(), "notes": None, "packageId": pkg["id"], "discount": 0,
            "venues": venues if venues is not None else [{"venueId": hall["id"], "startAt": st.isoformat(), "endAt": en.isoformat(), "layout": "Banquet rounds"}],
            "lines": lines, "staff": [{"name": "Banquet team (6)", "role": "Waiters", "userId": None, "hours": 8, "cost": 1200}], "instalments": None}
call("PUT", f"{E}/{wid}", wedding(guests=60), expect=400)                       # below the package minimum
call("PUT", f"{E}/{wid}", wedding(guests=500), expect=400)                      # beyond the hall
ev = call("PUT", f"{E}/{wid}", wedding())
assert ev["summary"]["status"] == "Enquiry" and ev["subtotal"] == 45000 and len(ev["lines"]) == 3, (ev["subtotal"], ev["lines"])
lines = [{"category": l["category"], "description": l["description"], "qty": l["qty"], "unitPrice": l["unitPrice"], "perGuest": l["perGuest"]} for l in ev["lines"]]
lines.append({"category": "Venue", "description": "Grand Hall, full day", "qty": 1, "unitPrice": 3000, "perGuest": False})
ev = call("PUT", f"{E}/{wid}", wedding(lines=lines))
assert ev["subtotal"] == 48000 and round(ev["net"] + ev["taxTotal"], 2) == ev["summary"]["total"], ev
total = ev["summary"]["total"]
avail = call("GET", f"{E}/availability?start={urllib.parse.quote(st.isoformat())}&end={urllib.parse.quote(en.isoformat())}")
assert next(a for a in avail if a["venueId"] == hall["id"])["free"] and next(a for a in avail if a["venueId"] == hall["id"])["suggestedCharge"] == 3000

ev = call("POST", f"{E}/{wid}/quote")
assert ev["summary"]["status"] == "Quoted" and ev["quoteValidUntil"] and len(ev["instalments"]) == 2, ev["instalments"]
# another event wanting the hall at the same time can be an enquiry but cannot be quoted
oid = U()
other = dict(wedding(), id=oid, title="Clash party", kind="Party", packageId=None, guests=80,
             lines=[{"category": "Catering", "description": "Snacks", "qty": 1, "unitPrice": 40, "perGuest": True}],
             venues=[{"venueId": hall["id"], "startAt": (en + datetime.timedelta(minutes=30)).isoformat(), "endAt": (en + datetime.timedelta(hours=3)).isoformat(), "layout": None}])
other["startAt"], other["endAt"] = other["venues"][0]["startAt"], other["venues"][0]["endAt"]
call("PUT", f"{E}/{oid}", other)
call("POST", f"{E}/{oid}/quote", expect=409)                                     # inside the hall's one-hour buffer
other["venues"][0]["venueId"] = garden["id"]
call("PUT", f"{E}/{oid}", other)
assert call("POST", f"{E}/{oid}/quote")["summary"]["status"] == "Quoted"

call("POST", f"{E}/{wid}/confirm", {"waiveDeposit": False, "note": None}, expect=409)  # no deposit yet
deposit = ev["summary"]["depositRequired"]
before, _ = tb()
pay = U()
ev = call("POST", f"{E}/{wid}/payments", {"id": pay, "amount": deposit, "accountId": bank, "date": None, "reference": "MOMO-DEP-1"})
ev = call("POST", f"{E}/{wid}/payments", {"id": pay, "amount": deposit, "accountId": bank, "date": None, "reference": "MOMO-DEP-1"})
assert ev["summary"]["paid"] == deposit and ev["payments"][0]["kind"] == "Deposit" and ev["summary"]["depositMet"], ev["summary"]
ev = call("POST", f"{E}/{wid}/confirm", {"waiveDeposit": False, "note": None})
assert ev["summary"]["status"] == "Confirmed", ev["summary"]
dr, _ = tb()
assert dr("2320") - before("2320") == -deposit, dr("2320")
ev = call("POST", f"{E}/{wid}/expenses", {"id": U(), "date": iso(today), "category": "Equipment", "description": "Chair covers hired", "amount": 2000, "paidFromAccountId": cash})
assert ev["profit"]["expenses"] == 2000 and ev["profit"]["staffCost"] == 1200, ev["profit"]

# final invoice at 180 guests
before, _ = tb()
ev = call("POST", f"{E}/{wid}/invoice", {"finalGuests": 180})
assert ev["summary"]["status"] == "Invoiced" and ev["summary"]["invoiceNumber"].startswith("EVI") and ev["subtotal"] == 180 * 200 + 5000 + 3000, (ev["subtotal"], ev["summary"])
final = ev["summary"]["total"]
dr, _ = tb()
assert dr("2320") - before("2320") == deposit, "deposits applied"
assert dr("1130") - before("1130") == round(final - deposit, 2), (dr("1130") - before("1130"), final - deposit)
assert dr("4070") - before("4070") == -ev["net"], (dr("4070") - before("4070"), ev["net"])
call("POST", f"{E}/{wid}/payments", {"id": U(), "amount": round(final - deposit + 100, 2), "accountId": bank, "date": None, "reference": None}, expect=400)
ev = call("POST", f"{E}/{wid}/payments", {"id": U(), "amount": round(final - deposit, 2), "accountId": bank, "date": None, "reference": "TRF-BAL"})
assert ev["summary"]["balance"] == 0 and ev["payments"][-1]["kind"] == "Payment", ev["summary"]
assert ev["profit"]["revenue"] == ev["net"] and ev["profit"]["profit"] == round(ev["net"] - 3200, 2), ev["profit"]
dr, _ = tb()
assert dr("1130") - before("1130") == 0
call("PUT", f"{E}/{wid}", wedding(), expect=409)                                 # invoiced events are final

# cancellation with a fee, then refunds
ev = call("POST", f"{E}/{oid}/payments", {"id": U(), "amount": 1000, "accountId": cash, "date": None, "reference": None})
before, _ = tb()
call("POST", f"{E}/{oid}/cancel", {"reason": "Client postponed", "fee": 1500}, expect=400)
ev = call("POST", f"{E}/{oid}/cancel", {"reason": "Client postponed", "fee": 400})
assert ev["summary"]["status"] == "Cancelled" and ev["profit"]["revenue"] == 400
call("POST", f"{E}/{oid}/payments", {"id": U(), "amount": -700, "accountId": cash, "date": None, "reference": None}, expect=400)
ev = call("POST", f"{E}/{oid}/payments", {"id": U(), "amount": -600, "accountId": cash, "date": None, "reference": "Refund"})
assert ev["summary"]["paid"] == 400 and ev["payments"][-1]["kind"] == "Refund"
dr, rows = tb()
assert dr("4060") - before("4060") == -400 and dr("2320") - before("2320") == 1000, (dr("4060") - before("4060"), dr("2320") - before("2320"))
assert round(rows["totalDebit"], 2) == round(rows["totalCredit"], 2)

cal = call("GET", f"{E}/calendar?from={iso(today - datetime.timedelta(days=1))}&to={iso(today + datetime.timedelta(days=1))}")
assert any(c["eventId"] == wid and c["venue"] == "Grand Hall" for c in cal) and not any(c["eventId"] == oid for c in cal), cal
d = call("GET", f"{E}/dashboard")
assert d["depositsHeld"] >= 0, d
print("maintenance and events smoke test passed")

import os, runpy
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-statements.py"), run_name="__main__")
