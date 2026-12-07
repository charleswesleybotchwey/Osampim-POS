"""CI smoke test for the front desk: quote, book, take a deposit, read the calendar, cancel. Uses the sample rooms (Seed:SampleRooms)."""
import json, sys, uuid, datetime, urllib.request

BASE = "http://localhost:5000/api/frontdesk"
TOKEN = sys.argv[1]

def call(method, path, body=None):
    req = urllib.request.Request(BASE + path, method=method, data=None if body is None else json.dumps(body).encode(),
                                 headers={"Authorization": f"Bearer {TOKEN}", "Content-Type": "application/json"})
    try:
        with urllib.request.urlopen(req) as r:
            text = r.read().decode()
            return json.loads(text) if text else None
    except urllib.error.HTTPError as e:
        print(f"{method} {path} -> {e.code}: {e.read().decode()}")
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
print("front desk smoke test passed")
