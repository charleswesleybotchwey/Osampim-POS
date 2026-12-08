"""CI smoke test for housekeeping & laundry (Sprint 2.5): departure tasks from check-out, daily list, auto-assign, checklist, clean,
failed and passed inspection, DND and skip, minibar to the folio, guest laundry (express, cancel reversal), lost & found, linen flow."""
import json, sys, uuid, datetime, urllib.request, urllib.error

API = "http://localhost:5000/api"
TOKEN = sys.argv[1]
U = lambda: str(uuid.uuid4())
today = datetime.date.today()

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

board = call("GET", "/housekeeping/board")
assert board["rooms"], "no rooms"
# The front-desk smoke checked guests out: their rooms are dirty with a departure clean waiting.
departures = [r for r in board["rooms"] if r["task"] and r["task"]["kind"] == "Departure" and r["task"]["status"] == "Pending"]
assert departures, "check-out did not put the room on the cleaning list"
gen = call("POST", "/housekeeping/tasks/generate")
print("generated", gen, "| dirty", board["dirty"], "pending", board["pending"])
again = call("POST", "/housekeeping/tasks/generate")
assert again["total"] == 0, "generating twice must not duplicate tasks"

staff = call("GET", "/housekeeping/staff")
if staff:
    r = call("POST", "/housekeeping/tasks/auto-assign", {"userIds": [s["id"] for s in staff]})
    print("auto-assigned", r["assigned"], "to", [s["name"] for s in staff])
call("POST", "/housekeeping/tasks/auto-assign", {"userIds": []}, expect=400)

# Clean one departure room: checklist must be done first, then inspection (fail once, then pass).
t = departures[0]["task"]
room_id = departures[0]["roomId"]
t = call("POST", f"/housekeeping/tasks/{t['id']}/start")
assert t["status"] == "InProgress"
call("POST", f"/housekeeping/tasks/{t['id']}/cleaned", expect=400)
for item in t["items"]:
    t = call("POST", f"/housekeeping/tasks/{t['id']}/items/{item['id']}/toggle")
assert all(i["done"] for i in t["items"])
t = call("POST", f"/housekeeping/tasks/{t['id']}/cleaned")
assert t["status"] == "Cleaned", t["status"]
call("POST", f"/housekeeping/tasks/{t['id']}/inspect", {"passed": False, "note": None}, expect=400)
t = call("POST", f"/housekeeping/tasks/{t['id']}/inspect", {"passed": False, "note": "Hair in the shower"})
assert t["status"] == "Pending" and t["failCount"] == 1 and not any(i["done"] for i in t["items"])
assert next(r for r in call("GET", "/housekeeping/board")["rooms"] if r["roomId"] == room_id)["housekeeping"] == "Dirty"
t = call("POST", f"/housekeeping/tasks/{t['id']}/start")
for item in t["items"]:
    t = call("POST", f"/housekeeping/tasks/{t['id']}/items/{item['id']}/toggle")
t = call("POST", f"/housekeeping/tasks/{t['id']}/cleaned")
t = call("POST", f"/housekeeping/tasks/{t['id']}/inspect", {"passed": True, "note": "Good"})
assert t["status"] == "Passed"
call("POST", f"/housekeeping/tasks/{t['id']}/inspect", {"passed": True, "note": None}, expect=409)
assert next(r for r in call("GET", "/housekeeping/board")["rooms"] if r["roomId"] == room_id)["housekeeping"] == "Inspected"
print("room", t["roomNumber"], "cleaned, failed once, inspected")

# An in-house guest for DND, minibar and laundry
types = call("GET", "/frontdesk/room-types"); plans = call("GET", "/frontdesk/rate-plans")
std = next(x for x in types if x["code"] == "STD"); rack = next(p for p in plans if p["code"] == "RACK")
rid = U()
res = call("PUT", f"/frontdesk/reservations/{rid}", {"kind": "WalkIn", "source": "WalkIn", "newGuest": {"fullName": "Efua Housekeeping", "phone": "0200000001"},
    "rooms": [{"id": U(), "roomTypeId": std["id"], "ratePlanId": rack["id"], "arrival": today.isoformat(), "departure": (today + datetime.timedelta(days=3)).isoformat(),
               "adults": 1, "children": 0, "guestName": None, "overrides": None, "roomId": None}], "confirm": True})
rooms = call("GET", "/frontdesk/rooms")
free = next(r for r in rooms if r["roomTypeId"] == std["id"] and r["isActive"] and not r["isOccupied"] and r["housekeeping"] != "Dirty" and not r.get("currentBlock"))
stay = call("POST", f"/frontdesk/reservations/{rid}/check-in", {"rooms": [{"reservationRoomId": res["rooms"][0]["id"], "roomId": free["id"]}], "idType": "Ghana Card", "idNumber": "GHA-000000001-1"})[0]
folio_before = call("GET", f"/frontdesk/folios/{stay['folioId']}")["balance"]

call("PUT", f"/housekeeping/rooms/{free['id']}/dnd", {"on": True})
so = call("POST", "/housekeeping/tasks", {"id": U(), "roomId": free["id"], "kind": "Stayover", "priority": False, "notes": None})
call("POST", "/housekeeping/tasks", {"id": U(), "roomId": free["id"], "kind": "Touchup"}, expect=409)
call("POST", f"/housekeeping/tasks/{so['id']}/start", expect=409)
so = call("POST", f"/housekeeping/tasks/{so['id']}/skip", {"reason": "DND sign on door"})
assert so["status"] == "Skipped" and so["doNotDisturb"]
call("PUT", f"/housekeeping/rooms/{free['id']}/dnd", {"on": False})
so = call("POST", f"/housekeeping/tasks/{so['id']}/start")
assert so["status"] == "InProgress"
print("DND respected, stay-over skipped then started")

# Minibar
items = call("GET", "/housekeeping/minibar/items")
assert items, "sample minibar items were not seeded"
cid = U()
mb = call("POST", "/housekeeping/minibar/charges", {"id": cid, "roomId": free["id"], "lines": [{"itemId": items[0]["id"], "qty": 2}, {"itemId": items[1]["id"], "qty": 1}]})
expected = round(items[0]["price"] * 2 + items[1]["price"], 2)
assert abs(mb["total"] - expected) < 0.005, (mb["total"], expected)
again = call("POST", "/housekeeping/minibar/charges", {"id": cid, "roomId": free["id"], "lines": [{"itemId": items[0]["id"], "qty": 2}]})
assert again["id"] == cid and abs(again["total"] - expected) < 0.005
f = call("GET", f"/frontdesk/folios/{stay['folioId']}")
assert abs(f["balance"] - folio_before - expected) < 0.005, (f["balance"], folio_before, expected)
vacant = next(r for r in call("GET", "/housekeeping/board")["rooms"] if not r["occupied"])
call("POST", "/housekeeping/minibar/charges", {"id": U(), "roomId": vacant["roomId"], "lines": [{"itemId": items[0]["id"], "qty": 1}]}, expect=409)
cons = call("GET", "/housekeeping/minibar/consumption")
assert any(c["itemId"] == items[0]["id"] and c["qty"] >= 2 for c in cons), cons
print("minibar", mb["total"], "on folio")

# Guest laundry: express surcharge, charged on receipt; cancel reverses
prices = call("GET", "/laundry/prices")
shirt = next(p for p in prices if p["washPrice"])
lo = call("POST", "/laundry/orders", {"id": U(), "roomId": free["id"], "express": True, "notes": None,
                                      "lines": [{"itemName": shirt["name"], "service": "Wash", "qty": 3, "unitPrice": shirt["washPrice"], "note": None}]})
assert lo["expressCharge"] > 0 and abs(lo["total"] - lo["subtotal"] * 1.5) < 0.01, lo
bal = call("GET", f"/frontdesk/folios/{stay['folioId']}")["balance"]
assert abs(bal - folio_before - expected - lo["total"]) < 0.01, bal
for st in ["Processing", "Ready", "Delivered"]:
    lo = call("POST", f"/laundry/orders/{lo['id']}/status", {"status": st})
assert lo["status"] == "Delivered" and lo["deliveredAt"]
call("POST", f"/laundry/orders/{lo['id']}/status", {"status": "Cancelled"}, expect=409)
lo2 = call("POST", "/laundry/orders", {"id": U(), "roomId": free["id"], "express": False, "notes": "Bag 2",
                                       "lines": [{"itemName": "Dress", "service": "DryClean", "qty": 1, "unitPrice": 60, "note": "silk"}]})
lo2 = call("POST", f"/laundry/orders/{lo2['id']}/status", {"status": "Cancelled"})
assert lo2["status"] == "Cancelled"
assert abs(call("GET", f"/frontdesk/folios/{stay['folioId']}")["balance"] - bal) < 0.01, "cancelled laundry not reversed"
call("POST", "/laundry/orders", {"id": U(), "roomId": vacant["roomId"], "express": False, "notes": None, "lines": [{"itemName": "Shirt", "service": "Press", "qty": 1, "unitPrice": 12, "note": None}]}, expect=409)
print("laundry", lo["number"], lo["total"], "delivered;", lo2["number"], "cancelled and reversed")

# Lost and found
li = call("POST", "/housekeeping/lost-found", {"foundOn": None, "roomId": departures[0]["roomId"], "place": None, "description": "Black phone charger", "category": "Electronics",
                                              "foundBy": "Smoke attendant", "storedAt": "HK office shelf 2", "guestName": None, "contactPhone": None, "notes": None})
assert li["number"].startswith("LF") and li["roomNumber"], li
call("POST", "/housekeeping/lost-found", {"roomId": None, "place": None, "description": "Umbrella", "category": "Other", "foundBy": "X"}, expect=400)
li = call("POST", f"/housekeeping/lost-found/{li['id']}/return", {"returnedTo": "Owner in person", "contactPhone": "0244000000", "note": None})
assert li["status"] == "Returned"
call("POST", f"/housekeeping/lost-found/{li['id']}/dispose", {"note": "x"}, expect=409)
li2 = call("POST", "/housekeeping/lost-found", {"roomId": None, "place": "Pool deck", "description": "Sunglasses", "category": "Accessories", "foundBy": "Lifeguard", "storedAt": None})
li2 = call("POST", f"/housekeeping/lost-found/{li2['id']}/dispose", {"note": "Unclaimed after 90 days, donated"})
assert li2["status"] == "Disposed"
assert any(x["id"] == li["id"] for x in call("GET", "/housekeeping/lost-found?search=charger"))
print("lost & found", li["number"], "returned;", li2["number"], "disposed")

# Linen flow
summary = call("GET", "/laundry/linen/summary")
assert summary, "sample linen types were not seeded"
sheet = summary[0]
s = call("POST", "/laundry/linen/movements", {"id": U(), "linenTypeId": sheet["linenTypeId"], "kind": "Issue", "qty": 10, "fromState": None, "note": None})
assert s["floors"] == sheet["floors"] + 10 and s["store"] == sheet["store"] - 10
s = call("POST", "/laundry/linen/movements", {"id": U(), "linenTypeId": sheet["linenTypeId"], "kind": "Soiled", "qty": 6, "fromState": None, "note": None})
s = call("POST", "/laundry/linen/movements", {"id": U(), "linenTypeId": sheet["linenTypeId"], "kind": "Laundered", "qty": 5, "fromState": None, "note": None})
call("POST", "/laundry/linen/movements", {"id": U(), "linenTypeId": sheet["linenTypeId"], "kind": "Discard", "qty": 1, "fromState": "Laundry", "note": None}, expect=400)
s = call("POST", "/laundry/linen/movements", {"id": U(), "linenTypeId": sheet["linenTypeId"], "kind": "Discard", "qty": 1, "fromState": "Laundry", "note": "Torn"})
assert s["laundry"] == sheet["laundry"] and s["discarded"] == sheet["discarded"] + 1, s
call("POST", "/laundry/linen/movements", {"id": U(), "linenTypeId": sheet["linenTypeId"], "kind": "Issue", "qty": s["store"] + 1, "fromState": None, "note": None}, expect=409)
assert call("GET", f"/laundry/linen/movements?typeId={sheet['linenTypeId']}")
print("linen", sheet["name"], "store", s["store"], "floors", s["floors"], "laundry", s["laundry"])

# Check the guest out: room goes on the list as a departure and DND is cleared
bal = call("GET", f"/frontdesk/folios/{stay['folioId']}")["balance"]
call("POST", f"/frontdesk/folios/{stay['folioId']}/payments", {"id": U(), "amount": bal, "method": "Cash", "reference": None, "note": None})
call("POST", f"/frontdesk/stays/{stay['id']}/check-out", {})
r = next(r for r in call("GET", "/housekeeping/board")["rooms"] if r["roomId"] == free["id"])
assert r["housekeeping"] == "Dirty" and not r["doNotDisturb"] and r["task"]["kind"] == "Departure", r
assert call("GET", "/housekeeping/checklists")
print("housekeeping smoke test passed")

# Accounting (Sprint 3.1) runs next with the same token.
import os, runpy
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-accounting.py"), run_name="__main__")
