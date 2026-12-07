"""CI smoke test for the front desk. Sprint 2.1: quote, book, deposit, calendar, cancel. Sprint 2.2: walk-in check-in, folio charges,
POS room charge, night audit, payment, check-out, company billing and the cashier report. Uses the sample rooms (Seed:SampleRooms)."""
import json, sys, time, uuid, datetime, urllib.request, urllib.error

BASE = "http://localhost:5000/api/frontdesk"
TOKEN = sys.argv[1]

def call(method, path, body=None, expect=None, base=None):
    req = urllib.request.Request((base or BASE) + path, method=method, data=None if body is None else json.dumps(body).encode(),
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

types = call("GET", "/room-types")
plans = call("GET", "/rate-plans")
assert types and plans, "sample rooms were not seeded"
std = next(t for t in types if t["code"] == "STD")
rack = next(p for p in plans if p["code"] == "RACK")
arrival = datetime.date.today() + datetime.timedelta(days=7)
departure = arrival + datetime.timedelta(days=3)
room = {"roomTypeId": std["id"], "ratePlanId": rack["id"], "arrival": arrival.isoformat(), "departure": departure.isoformat(), "adults": 2, "children": 0}
quote = call("POST", "/quote", {"rooms": [room]})
print("quote", quote["total"], "deposit", quote["depositRequired"], "taxes", quote["taxTotal"])
assert len(quote["rooms"][0]["nights"]) == 3

rid = str(uuid.uuid4())
res = call("PUT", f"/reservations/{rid}", {"kind": "Individual", "source": "Phone", "newGuest": {"fullName": "Kwame Mensah", "phone": "0244000000"},
                                           "rooms": [dict(room, id=str(uuid.uuid4()), guestName=None, overrides=None, roomId=None)], "confirm": False})
print("booked", res["number"], res["status"], res["totalAmount"])
assert res["status"] == "Tentative" and res["totalAmount"] == quote["total"]
res = call("POST", f"/reservations/{rid}/deposits", {"id": str(uuid.uuid4()), "amount": res["depositRequired"], "method": "Cash"})
assert res["status"] == "Confirmed", res["status"]
cal = call("GET", f"/calendar?from={arrival.isoformat()}&days=5")
assert any(b["reservationId"] == rid for b in cal["bookings"])
print("calendar ok; available standard on arrival:", next(t for t in cal["roomTypes"] if t["code"] == "STD")["available"][0])
preview = call("GET", f"/reservations/{rid}/cancellation")
res = call("POST", f"/reservations/{rid}/cancel", {"reason": "CI smoke test"})
print("cancelled", res["status"], "fee", res["cancellationFee"], "preview", preview["fee"])
assert res["status"] == "Cancelled"
print("reservations ok")

# ---------- Sprint 2.2: front office ----------
U = lambda: str(uuid.uuid4())
today = datetime.date.today()
API = "http://localhost:5000/api"

def walk_in(name, kind="WalkIn", corporate=None, nights=2):
    rid = U()
    line = {"id": U(), "roomTypeId": std["id"], "ratePlanId": rack["id"], "arrival": today.isoformat(), "departure": (today + datetime.timedelta(days=nights)).isoformat(),
            "adults": 1, "children": 0, "guestName": None, "overrides": None, "roomId": None}
    r = call("PUT", f"/reservations/{rid}", {"kind": kind, "source": "WalkIn", "newGuest": {"fullName": name, "phone": "0200000000"}, "corporateAccountId": corporate,
                                             "rooms": [line], "confirm": True})
    return r

def clean_room():
    rooms = call("GET", "/rooms")
    return next(r for r in rooms if r["roomTypeId"] == std["id"] and r["isActive"] and not r["isOccupied"] and r["housekeeping"] != "Dirty" and not r.get("currentBlock"))

def folio(fid): return call("GET", f"/folios/{fid}")

biz = call("GET", "/business-date")
print("business date", biz)
res = walk_in("Ama Owusu")
res = call("POST", f"/reservations/{res['id']}/deposits", {"id": U(), "amount": 200, "method": "Cash"})
room = clean_room()
call("POST", f"/reservations/{res['id']}/check-in", {"rooms": [{"reservationRoomId": res["rooms"][0]["id"], "roomId": room["id"]}], "idType": "Ghana Card"}, expect=400)
stays = call("POST", f"/reservations/{res['id']}/check-in", {"rooms": [{"reservationRoomId": res["rooms"][0]["id"], "roomId": room["id"]}], "idType": "Ghana Card", "idNumber": "GHA-123456789-0"})
stay = stays[0]
print("checked in", stay["roomNumber"], stay["folioNumber"], "balance", stay["balance"])
assert stay["balance"] == -200, stay
f = call("POST", f"/folios/{stay['folioId']}/charges", {"id": U(), "kind": "Extra", "description": "Laundry", "quantity": 2, "unitPrice": 25, "taxInclusive": True})
assert f["balance"] == -150, f["balance"]
bad = f["postings"][-1]
f = call("POST", f"/folios/{stay['folioId']}/postings/{bad['id']}/reverse", {"id": U(), "reason": "smoke: wrong room"})
assert f["balance"] == -200, f["balance"]

# POS bill charged to the room (posted to the folio by the outbox handler)
pos_rooms = call("GET", "/pos/rooms", base=API)
assert any(r["folioId"] == stay["folioId"] for r in pos_rooms), pos_rooms
outlets = call("GET", "/outlets", base=API)
products = call("GET", "/catalogue/products?pageSize=20", base=API)
products = products["items"] if isinstance(products, dict) else products
if outlets and products:
    oid = U()
    outlet = next((o for o in outlets if o["type"] in ("Restaurant", "Bar")), outlets[0])
    order = call("PUT", f"/orders/{oid}", {"outletId": outlet["id"], "type": "DineIn", "priceLevel": "Regular", "covers": 1, "discountType": "None", "discountValue": 0,
                                           "lines": [{"id": U(), "productId": products[0]["id"], "qty": 1}]}, base=API)
    order = call("POST", f"/orders/{oid}/pay", {"payments": [{"id": U(), "method": "RoomCharge", "amount": order["total"], "folioId": stay["folioId"]}]}, base=API)
    assert order["status"] == "Closed", order["status"]
    for _ in range(30):
        f = folio(stay["folioId"])
        if any(p["kind"] == "Pos" for p in f["postings"]): break
        time.sleep(1)
    else:
        raise AssertionError("room charge never reached the folio")
    print("room charge posted", order["number"], order["total"], "balance", f["balance"])
    call("POST", f"/orders/{oid}/refunds", {"id": U(), "method": "Cash", "reason": "smoke", "restockItems": False, "amount": order["total"]}, expect=409, base=API)
else:
    print("no outlet/products seeded; POS room charge skipped")

# Night audit for the business date
preview = call("GET", "/night-audit/preview")
print("audit preview", preview)
assert preview["canRun"], preview
report = call("POST", "/night-audit/run")
print("audit", report["businessDate"], "sold", report["roomsSold"], "/", report["roomsAvailable"], "occ", report["occupancy"], "ADR", report["adr"], "room revenue", report["roomRevenue"])
assert report["roomsSold"] >= 1 and report["roomRevenue"] > 0
call("POST", "/night-audit/run", expect=409)
f = folio(stay["folioId"])
assert any(p["kind"] == "Room" for p in f["postings"]), "no room night posted"
assert call("GET", f"/night-audits/{report['businessDate']}")["roomsSold"] == report["roomsSold"]

# Settle and check out
call("POST", f"/stays/{stay['id']}/check-out", {}, expect=409)
f = call("POST", f"/folios/{stay['folioId']}/payments", {"id": U(), "amount": f["balance"], "method": "MobileMoney", "reference": "MP-SMOKE-1"})
assert abs(f["balance"]) < 0.005, f["balance"]
out = call("POST", f"/stays/{stay['id']}/check-out", {})
assert out["status"] == "CheckedOut", out
print("checked out", out["roomNumber"], "folio closed")

# Company billing: late check-in after the audit picks up the missed night; balance goes to an invoice
corp = call("POST", "/corporates", {"code": "SMK" + U()[:5].upper(), "name": "Smoke Test Ltd", "contactName": None, "phone": None, "email": None, "tin": "C0000000001", "address": "Accra",
                                    "creditLimit": 50000, "paymentTermsDays": 30, "defaultRatePlanId": None})
res2 = walk_in("Kofi Smoke", kind="Corporate", corporate=corp["id"])
room2 = clean_room()
st2 = call("POST", f"/reservations/{res2['id']}/check-in", {"rooms": [{"reservationRoomId": res2["rooms"][0]["id"], "roomId": room2["id"]}], "idType": "Passport", "idNumber": "P0000001"})[0]
f2 = folio(st2["folioId"])
assert any(p["kind"] == "Room" and p["sourceDate"] == today.isoformat() for p in f2["postings"]), "missed night not caught up at late check-in"
out2 = call("POST", f"/stays/{st2['id']}/check-out", {"billToCompany": True, "note": "PO 4411"})
assert out2["status"] == "CheckedOut"
invs = call("GET", f"/invoices?corporateAccountId={corp['id']}")
assert len(invs) == 1 and invs[0]["total"] > 0, invs
inv = call("POST", f"/invoices/{invs[0]['id']}/payments", {"id": U(), "amount": invs[0]["total"], "method": "BankTransfer", "reference": "GCB-SMOKE"})
assert inv["status"] == "Paid", inv["status"]
print("invoice", inv["number"], inv["total"], inv["status"])

cash = call("GET", f"/reports/cashier?from={today.isoformat()}&to={(today + datetime.timedelta(days=1)).isoformat()}")
print("cashier", cash["total"], [(l["user"], l["method"], l["kind"], l["amount"]) for l in cash["lines"]])
assert cash["total"] > 0
print("front desk smoke test passed")

# Sprint 2.3 restaurant checks run from here so the CI workflow does not change.
import os, runpy
sys.argv = [sys.argv[0], TOKEN]
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-restaurant.py"), run_name="__main__")
