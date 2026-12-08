"""CI smoke test for kitchen and bar (Sprint 2.4): send to kitchen, the kitchen screen flow, rush, voiding a sent item,
comps, a bar tab with a limit, happy hour pricing, product wastage and the staff/kitchen reports."""
import json, sys, uuid, urllib.request, urllib.error

API = "http://localhost:5000/api"
TOKEN = sys.argv[1]
U = lambda: str(uuid.uuid4())

def call(method, path, body=None, expect=None):
    req = urllib.request.Request(API + path, method=method, data=None if body is None else json.dumps(body).encode(),
                                 headers={"Authorization": f"Bearer {TOKEN}", "Content-Type": "application/json"})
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

outlets = call("GET", "/outlets")
rest = next(o for o in outlets if o["type"] == "Restaurant")
products = call("GET", "/catalogue/products?pageSize=100")
products = products["items"] if isinstance(products, dict) else products
active = [p for p in products if p["isActive"]]
food = next(p for p in active if (p.get("station") or "").lower() == "kitchen")
drink = next(p for p in active if (p.get("station") or "").lower() == "bar")
print("kitchen item", food["name"], "| bar item", drink["name"])

def body(lines, type_="Takeaway", **extra):
    b = {"outletId": rest["id"], "type": type_, "priceLevel": "Regular", "covers": 1, "discountType": "None", "discountValue": 0, "lines": lines, "customerName": "Kitchen test"}
    b.update(extra); return b

cfg = call("GET", "/kitchen/config")
assert cfg["lateMinutes"] >= cfg["warnMinutes"] > 0, cfg

# Ring up food and a drink and send: one ticket per station
oid, lf, ld = U(), U(), U()
lines = [{"id": lf, "productId": food["id"], "qty": 2, "notes": "well done"}, {"id": ld, "productId": drink["id"], "qty": 1}]
o = call("PUT", f"/orders/{oid}", body(lines))
assert all(l["sentQty"] == 0 for l in o["lines"]), o["lines"]
o = call("POST", f"/orders/{oid}/send", {"rush": False})
assert all(l["sentQty"] == l["qty"] for l in o["lines"]), o["lines"]
tickets = call("GET", f"/orders/{oid}/tickets")
assert sorted(t["station"] for t in tickets) == ["bar", "kitchen"], tickets
again = call("POST", f"/orders/{oid}/send", {"rush": False})
assert len(call("GET", f"/orders/{oid}/tickets")) == 2, "sending twice must not duplicate tickets"

kt = next(t for t in tickets if t["station"] == "kitchen")
assert kt["items"][0]["notes"] == "well done"
board = call("GET", f"/kitchen/tickets?outletId={rest['id']}&stations=kitchen")
assert any(t["id"] == kt["id"] for t in board) and all(t["station"] == "kitchen" for t in board)
stations = call("GET", f"/kitchen/stations?outletId={rest['id']}")
assert "kitchen" in stations and "bar" in stations, stations

call("POST", f"/kitchen/tickets/{kt['id']}/rush")
t = call("POST", f"/kitchen/tickets/{kt['id']}/status", {"status": "Preparing"})
assert t["status"] == "Preparing" and t["rush"] and t["startedAt"]
t = call("POST", f"/kitchen/tickets/{kt['id']}/items/{kt['items'][0]['id']}/toggle")
assert t["items"][0]["done"]
t = call("POST", f"/kitchen/tickets/{kt['id']}/status", {"status": "Ready"})
assert t["readyAt"]
t = call("POST", f"/kitchen/tickets/{kt['id']}/status", {"status": "Served"})
call("POST", f"/kitchen/tickets/{kt['id']}/status", {"status": "New"}, expect=409)
print("ticket", t["number"], "bumped through to", t["status"])

# A sent line cannot simply be removed; it is voided with a reason and the kitchen gets a void ticket
call("PUT", f"/orders/{oid}", body([lines[1]], version=o["version"]), expect=409)
o = call("GET", f"/orders/{oid}")
lines2 = [dict(lines[0], isVoided=True, voidReason="Guest changed mind"), dict(lines[1], qty=2)]
o = call("PUT", f"/orders/{oid}", body(lines2, version=o["version"]))
o = call("POST", f"/orders/{oid}/send", {"rush": True})
tickets = call("GET", f"/orders/{oid}/tickets")
assert any(t["isVoid"] and t["station"] == "kitchen" for t in tickets), tickets
assert any(not t["isVoid"] and t["station"] == "bar" and t["rush"] and t["items"][0]["qty"] == 1 for t in tickets), tickets
assert any(l["isVoided"] for l in o["lines"]), "voided line must stay on the bill"
# Saving again without the voided line keeps it for the audit trail; a fresh food line waits for the next send
lf2 = U()
o = call("PUT", f"/orders/{oid}", body([dict(lines[1], qty=2), {"id": lf2, "productId": food["id"], "qty": 1}], version=o["version"]))
assert any(l["isVoided"] for l in o["lines"])
assert next(l for l in o["lines"] if l["id"] == lf2)["sentQty"] == 0

# Comp the drink
before = o["total"]
o = call("POST", f"/orders/{oid}/lines/{ld}/comp", {"reason": "Birthday"})
cl = next(l for l in o["lines"] if l["id"] == ld)
assert cl["compReason"] == "Birthday" and cl["lineTotal"] == 0 and o["total"] < before, cl
call("POST", f"/orders/{oid}/lines/{ld}/comp", {"reason": "  "}, expect=400)
paid = call("POST", f"/orders/{oid}/pay", {"payments": [{"id": U(), "method": "Card", "amount": o["total"], "reference": "RRN-K"}]})
paid = paid.get("order", paid) if isinstance(paid, dict) else paid
assert len(call("GET", f"/orders/{oid}/tickets")) == 5, "paying sends what is left (kitchen.send_on_pay)"
print("comp ok; bill", o["number"], "paid", o["total"])

# Bar tab with a limit
call("PUT", f"/orders/{U()}", body([{"id": U(), "productId": drink["id"], "qty": 1}], "Tab", tableName=None), expect=400)
tid = U()
tab = call("PUT", f"/orders/{tid}", body([{"id": U(), "productId": drink["id"], "qty": 1}], "Tab", tableName=None, customerName="Yaw", tabLimit=round(max(p["amount"] for p in drink["prices"]) * 3, 2) if drink["prices"] else 100))
assert tab["type"] == "Tab" and tab["tabLimit"], tab
call("PUT", f"/orders/{tid}", body([{"id": U(), "productId": drink["id"], "qty": 40}], "Tab", tableName=None, customerName="Yaw", tabLimit=tab["tabLimit"], version=tab["version"]), expect=409)
print("tab", tab["number"], "limit", tab["tabLimit"])

# Happy hour on the drink's category, all day every day
hh = call("POST", "/happy-hours", {"outletId": None, "name": "Smoke HH", "days": 127, "startTime": "00:00:00", "endTime": "23:59:59", "discountPct": 50, "categoryIds": [drink["categoryId"]], "isActive": True})
assert hh["activeNow"], hh
hid = U()
h = call("PUT", f"/orders/{hid}", body([{"id": U(), "productId": drink["id"], "qty": 1}, {"id": U(), "productId": food["id"], "qty": 1}], "Takeaway", tableName=None))
dl = next(l for l in h["lines"] if l["productId"] == drink["id"]); fl = next(l for l in h["lines"] if l["productId"] == food["id"])
assert dl["promoName"] == "Smoke HH" and dl["discountValue"] == 50 and not fl["promoName"], h["lines"]
call("DELETE", f"/happy-hours/{hh['id']}")
assert all(x["id"] != hh["id"] for x in call("GET", "/happy-hours"))
call("POST", f"/orders/{hid}/void", {"reason": "smoke"})
print("happy hour priced", dl["name"], "at", dl["lineTotal"])

# Wastage of a sellable product (needs a recipe or linked stock item; sample data may have neither)
w = call("POST", "/inventory/wastage", {"id": U(), "outletId": rest["id"], "productId": drink["id"], "productName": drink["name"], "qty": 1, "kind": "Breakage", "reason": "Dropped tray"}, expect=400)
print("wastage", "recorded" if w else "rejected (no recipe in sample data)")

staff = call("GET", "/reports/sales/staff")
assert staff and any(s["comps"] >= 1 for s in staff), staff
times = call("GET", "/reports/sales/kitchen")
assert any(t["station"] == "kitchen" and t["tickets"] >= 1 for t in times), times
print("staff rows", len(staff), "| kitchen stations", [t["station"] for t in times])
print("kitchen smoke test passed")

# Housekeeping & laundry (Sprint 2.5) run next with the same token.
import os, runpy
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-housekeeping.py"), run_name="__main__")
