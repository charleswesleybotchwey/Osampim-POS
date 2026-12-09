"""CI smoke test for online booking and QR (Sprint 4.2): the public booking site (search, book, the guest's link, deposit at the desk confirming it,
guest cancellation, staff release), enquiries, uploaded pictures, QR table ordering (menu, order, call waiter, accept onto the table's bill and to
the kitchen, decline, pick-up orders, code rotation) and a channel manager (API key, products, availability and rates, OTA bookings new/modify/
cancel with mappings, and signed webhooks checked by a local receiver)."""
import base64, datetime, hashlib, hmac, json, sys, threading, time, urllib.error, urllib.request, uuid
from http.server import BaseHTTPRequestHandler, HTTPServer

ROOT = "http://localhost:5000"
API = ROOT + "/api"
TOKEN = sys.argv[1]
U = lambda: str(uuid.uuid4())
today = datetime.date.today()
iso = lambda d: d.isoformat()
day = lambda n: today + datetime.timedelta(days=n)

def call(method, path, body=None, expect=None, token=None, headers=None, raw=False):
    h = {"Content-Type": "application/json"}
    if token != "-": h["Authorization"] = f"Bearer {token or TOKEN}"
    h.update(headers or {})
    req = urllib.request.Request(API + path, method=method, data=None if body is None else json.dumps(body).encode(), headers=h)
    try:
        with urllib.request.urlopen(req) as r:
            data = r.read()
            if raw: return r.headers.get("Content-Type"), data
            text = data.decode()
            return json.loads(text) if text else None
    except urllib.error.HTTPError as e:
        text = e.read().decode()
        if expect == e.code:
            print(f"{method} {path} -> {e.code} as expected: {text[:160]}")
            return None
        print(f"{method} {path} -> {e.code}: {text}")
        raise

pub = lambda method, path, body=None, expect=None: call(method, "/public" + path, body, expect, token="-")

def wait(check, what, seconds=40):
    for _ in range(seconds * 2):
        v = check()
        if v: return v
        time.sleep(0.5)
    raise AssertionError(f"timed out waiting for {what}")

# ---------- a webhook receiver standing in for the channel manager ----------
received = []
class Hook(BaseHTTPRequestHandler):
    def do_POST(self):
        body = self.rfile.read(int(self.headers.get("Content-Length", 0))).decode()
        received.append((self.headers.get("X-Osampim-Signature"), body))
        self.send_response(200); self.end_headers(); self.wfile.write(b"ok")
    def log_message(self, *a): pass
server = HTTPServer(("127.0.0.1", 5099), Hook)
threading.Thread(target=server.serve_forever, daemon=True).start()

# ---------- set-up: a picture, a room type with photos, the rack rate sold online, the site ----------
PNG = base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==")
call("POST", "/portal/images", {"fileName": "evil.png", "dataBase64": base64.b64encode(b"<svg onload=alert(1)>").decode()}, expect=400)
img = call("POST", "/portal/images", {"fileName": "room.png", "dataBase64": "data:image/png;base64," + base64.b64encode(PNG).decode()})
ctype, data = call("GET", img["url"].replace("/api", ""), token="-", raw=True)
assert ctype == "image/png" and data == PNG, ctype

F = "/frontdesk"
types = call("GET", f"{F}/room-types"); plans = call("GET", f"{F}/rate-plans")
std = next(t for t in types if t["code"] == "STD"); rack = next(p for p in plans if p["code"] == "RACK")
std_body = {k: std[k] for k in ["code", "name", "description", "bedType", "baseOccupancy", "maxAdults", "maxChildren", "maxOccupancy", "amenities", "sortOrder", "isActive"]}
call("PUT", f"{F}/room-types/{std['id']}", dict(std_body, photos=["http://insecure.example/a.jpg"]), expect=400)
std = call("PUT", f"{F}/room-types/{std['id']}", dict(std_body, photos=[img["url"]]))
assert std["photos"] == [img["url"]]
rack_body = {k: rack[k] for k in ["code", "name", "kind", "description", "pricesIncludeTax", "includesBreakfast", "corporateAccountId", "minNights", "validFrom", "validTo",
    "depositPercent", "freeCancellationHours", "cancellationFeePercent", "noShowNights", "isActive", "sortOrder", "prices", "seasons"]}
rack = call("PUT", f"{F}/rate-plans/{rack['id']}", dict(rack_body, isOnline=True))
assert rack["isOnline"] and rack["depositPercent"] > 0, rack

call("PUT", "/settings", {"branchId": None, "values": {"crm.messaging.mode": "simulate", "crm.messaging.public_url": ROOT}})
site_body = {"branchId": None, "title": "Osampim Lodge", "tagline": "Rest by the lagoon", "about": "Twenty rooms, a garden restaurant and a pool bar.", "address": "Ada Foah",
    "phone": "030 000 0000", "email": "stay@osampim.example", "whatsApp": "0240000000", "heroImageUrl": img["url"], "accentColor": "#1F6F5C", "bookingEnabled": True,
    "holdHours": 24, "paymentInstructions": None, "terms": "Check-in from 14:00.", "enquiriesEnabled": True, "qrEnabled": True, "qrOrdering": True, "qrSendToKitchen": True}
call("PUT", "/portal/site", site_body, expect=400)    # online booking needs payment instructions
site = call("PUT", "/portal/site", dict(site_body, paymentInstructions="MTN MoMo 024 000 0000 (Osampim Lodge)."))
assert site["bookingEnabled"] and site["publicUrl"] == ROOT, site

s = pub("GET", "/site")
assert s["title"] == "Osampim Lodge" and s["bookingEnabled"] and any(t["code"] == "STD" and t["photos"] == [img["url"]] for t in s["roomTypes"]), s
BR = s["branchCode"]

# ---------- search and book ----------
arr, dep = day(20), day(22)
def offer():
    r = pub("GET", f"/rooms?branch={BR}&arrival={iso(arr)}&departure={iso(dep)}&adults=2&children=0")
    return next(o for o in r["offers"] if o["roomTypeId"] == std["id"] and o["ratePlanId"] == rack["id"]), r
o, found = offer()
assert found["nights"] == 2 and len(o["nights"]) == 2 and o["available"] > 0 and o["deposit"] == round(o["total"] * rack["depositPercent"] / 100, 2), o
assert all(p["code"] != "CORP" for p in found["plans"])
free0 = o["available"]
pub("GET", f"/rooms?branch={BR}&arrival={iso(day(-1))}&departure={iso(day(1))}&adults=2", expect=400)

def booking(name, email):
    return pub("POST", "/bookings", {"branch": BR, "arrival": iso(arr), "departure": iso(dep),
        "rooms": [{"roomTypeId": std["id"], "ratePlanId": rack["id"], "adults": 2, "children": 0, "quantity": 1}],
        "guest": {"fullName": name, "phone": "024 455 6000", "email": email, "nationality": "Ghanaian"}, "specialRequests": "Quiet room please", "eta": "15:30:00", "acceptTerms": True})
pub("POST", "/bookings", {"branch": BR, "arrival": iso(arr), "departure": iso(dep), "rooms": [{"roomTypeId": std["id"], "ratePlanId": rack["id"], "adults": 2, "children": 0}],
    "guest": {"fullName": "Robot", "phone": "0244556000"}, "acceptTerms": True, "website": "http://spam"}, expect=400)
pub("POST", "/bookings", {"branch": BR, "arrival": iso(arr), "departure": iso(dep), "rooms": [{"roomTypeId": std["id"], "ratePlanId": rack["id"], "adults": 2, "children": 0}],
    "guest": {"fullName": "Esi Smoke"}, "acceptTerms": True}, expect=400)

b1 = booking("Esi Online-Smoke", "esi.online@example.com")
assert b1["status"] == "Tentative" and len(b1["token"]) == 22, b1
v1 = pub("GET", f"/bookings/{b1['token']}")
bk = v1["booking"]
assert v1["state"] == "Held" and v1["holdUntil"] and bk["depositRequired"] == o["deposit"] and bk["canCancel"] and bk["rooms"][0]["roomType"] == std["name"], v1
assert "MoMo" in v1["paymentInstructions"]
assert offer()[0]["available"] == free0 - 1, "the booking holds a room"
res = call("GET", f"{F}/reservations/{bk['reservationId']}")
assert res["source"] == "Website" and res["status"] == "Tentative" and res["specialRequests"] == "Quiet room please", res
msgs = lambda: call("GET", "/crm/messages")
assert any(m["subject"] == f"Booking {b1['number']} received – Osampim Lodge" and f"/book/b/{b1['token']}" in m["body"] for m in msgs()), "booking e-mail queued"

# The desk takes the deposit: the booking confirms and the guest is told.
call("POST", f"{F}/reservations/{bk['reservationId']}/deposits", {"id": U(), "amount": bk["depositRequired"], "method": "MobileMoney", "reference": "MP-SMOKE-1"})
wait(lambda: pub("GET", f"/bookings/{b1['token']}")["state"] == "Confirmed", "the online booking to follow the deposit")
wait(lambda: any(m["subject"] == f"Booking {b1['number']} confirmed – Osampim Lodge" for m in msgs()), "the confirmation message")

# A guest who books again with the same name and e-mail is the same guest.
b2 = booking("Esi Online-Smoke", "ESI.online@example.com")
r2 = call("GET", f"{F}/reservations/{pub('GET', '/bookings/' + b2['token'])['booking']['reservationId']}")
assert r2["guest"]["id"] == res["guest"]["id"], "same guest record"
# ...and cancels it from her link inside the free window: the room comes back.
c = pub("POST", f"/bookings/{b2['token']}/cancel", {"reason": "Plans changed"})
assert c["state"] == "Cancelled" and c["booking"]["status"] == "Cancelled" and "guest online" in c["booking"]["cancelReason"], c
pub("POST", f"/bookings/{b2['token']}/cancel", {"reason": "again"})   # repeating is harmless
assert offer()[0]["available"] == free0 - 1

# An unpaid booking the desk releases (as the hold ending would).
b3 = booking("Yaw Unpaid-Smoke", None)
row = next(x for x in call("GET", "/portal/bookings?state=Held") if x["number"] == b3["number"])
assert row["link"].endswith(b3["token"]) and row["holdUntil"]
rel = call("POST", f"/portal/bookings/{row['id']}/release")
assert rel["state"] == "Expired", rel
call("POST", f"/portal/bookings/{row['id']}/release", expect=409)
assert pub("GET", f"/bookings/{b3['token']}")["booking"]["status"] == "Cancelled"
assert offer()[0]["available"] == free0 - 1
pub("GET", "/bookings/not-a-real-token", expect=404)
print("booking site ok")

# ---------- enquiries ----------
pub("POST", "/enquiries", {"branch": BR, "kind": "Event", "name": "Abena Wedding-Smoke", "phone": "0201112233", "email": None, "eventDate": iso(day(90)), "guests": 150,
    "message": "Garden wedding reception for about 150 guests, with catering."})
pub("POST", "/enquiries", {"branch": BR, "kind": "General", "name": "No Contact", "phone": None, "email": None, "message": "Hello there"}, expect=400)
enq = next(e for e in call("GET", "/portal/enquiries?status=New") if e["name"] == "Abena Wedding-Smoke")
assert enq["guests"] == 150 and enq["kind"] == "Event"
enq = call("PUT", f"/portal/enquiries/{enq['id']}", {"status": "Contacted", "staffNote": "Called, sending a quotation"})
assert enq["status"] == "Contacted" and enq["handledByName"]
print("enquiries ok")

# ---------- QR ordering ----------
outlets = call("GET", "/outlets")
rest = next(o for o in outlets if o["type"] == "Restaurant")
points = call("POST", "/portal/qr/generate", {"outletId": rest["id"]})
board = {t["tableId"]: t for t in call("GET", f"/tables/board?outletId={rest['id']}")}
qr = next(p for p in points if p["kind"] == "Table" and board.get(p["tableId"], {}).get("state") == "Free")
assert qr["path"] == f"/m/{qr['token']}" and len(call("POST", "/portal/qr/generate", {"outletId": rest["id"]})) == len(points), "generating twice adds nothing"
menu = pub("GET", f"/qr/{qr['token']}")
assert menu["ordering"] and menu["outletName"] == rest["name"] and menu["menu"]["items"], menu["label"]
simple = [i for i in menu["menu"]["items"] if not i["soldOut"] and all(g["minSelect"] == 0 for g in i["groups"])][:2]
assert len(simple) == 2, "two menu items without required options"
cart = [{"productId": simple[0]["id"], "qty": 2, "modifierIds": [], "notes": "Less pepper"}, {"productId": simple[1]["id"], "qty": 1, "modifierIds": None, "notes": None}]
pub("POST", f"/qr/{qr['token']}/requests", {"kind": "Order", "items": [{"productId": U(), "qty": 1}]}, expect=400)
o1 = pub("POST", f"/qr/{qr['token']}/requests", {"kind": "Order", "items": cart, "name": "Table guest", "note": "We are in a hurry"})
st = pub("GET", f"/qr/{qr['token']}/requests/{o1['id']}?k={o1['key']}")
assert st["status"] == "Pending" and st["estimatedTotal"] == round(2 * simple[0]["price"] + simple[1]["price"], 2), st
pub("GET", f"/qr/{qr['token']}/requests/{o1['id']}?k=wrong", expect=404)
w1 = pub("POST", f"/qr/{qr['token']}/requests", {"kind": "CallWaiter"})
w2 = pub("POST", f"/qr/{qr['token']}/requests", {"kind": "CallWaiter"})
assert w1["id"] == w2["id"], "pressing call waiter twice is one call"

pending = call("GET", f"/portal/requests?outletId={rest['id']}&status=Pending")
assert {o1["id"], w1["id"]} <= {r["id"] for r in pending}
call("POST", f"/portal/requests/{w1['id']}/accept", {}, expect=400)
call("POST", f"/portal/requests/{w1['id']}/done")
a1 = call("POST", f"/portal/requests/{o1['id']}/accept", {"targetOrderId": None, "sendToKitchen": True})
assert a1["status"] == "Accepted" and a1["orderNumber"] and a1["handledByName"], a1
call("POST", f"/portal/requests/{o1['id']}/accept", {}, expect=409)
bill = call("GET", f"/orders/{a1['orderId']}")
assert bill["tableId"] == qr["tableId"] and bill["type"] == "DineIn" and sum(l["qty"] for l in bill["lines"]) == 3 and "QR order" in bill["notes"], bill
assert all(l["sentQty"] == l["qty"] for l in bill["lines"] if l["station"]), "sent to the kitchen and bar"
st = pub("GET", f"/qr/{qr['token']}/requests/{o1['id']}?k={o1['key']}")
assert st["status"] == "Accepted" and st["orderNumber"] == bill["number"], st

# A second order from the table joins the same bill; another is declined with a reason.
o2 = pub("POST", f"/qr/{qr['token']}/requests", {"kind": "Order", "items": [{"productId": simple[1]["id"], "qty": 2}]})
o3 = pub("POST", f"/qr/{qr['token']}/requests", {"kind": "Order", "items": [{"productId": simple[0]["id"], "qty": 1}]})
assert [b["orderId"] for b in call("GET", f"/portal/requests/{o2['id']}/bills")] == [bill["id"]]
a2 = call("POST", f"/portal/requests/{o2['id']}/accept", {"sendToKitchen": False})
assert a2["orderId"] == bill["id"]
bill = call("GET", f"/orders/{bill['id']}")
assert sum(l["qty"] for l in bill["lines"]) == 5, bill["lines"]
call("POST", f"/portal/requests/{o3['id']}/reject", {"reason": ""}, expect=400)
call("POST", f"/portal/requests/{o3['id']}/reject", {"reason": "The kitchen has closed for the afternoon."})
assert pub("GET", f"/qr/{qr['token']}/requests/{o3['id']}?k={o3['key']}")["rejectReason"].startswith("The kitchen")

# Pick-up counter: takeaway with the customer's name.
pickup = call("POST", "/portal/qr/pickup", {"outletId": rest["id"], "label": "Pool bar pick-up"})
pub("POST", f"/qr/{pickup['token']}/requests", {"kind": "Order", "items": [{"productId": simple[0]["id"], "qty": 1}]}, expect=400)
pub("POST", f"/qr/{pickup['token']}/requests", {"kind": "Bill"}, expect=400)
o4 = pub("POST", f"/qr/{pickup['token']}/requests", {"kind": "Order", "items": [{"productId": simple[0]["id"], "qty": 1}], "name": "Kojo", "phone": "0243334444"})
a4 = call("POST", f"/portal/requests/{o4['id']}/accept", {})
take = call("GET", f"/orders/{a4['orderId']}")
assert take["type"] == "Takeaway" and take["customerName"] == "Kojo" and take["customerPhone"] == "0243334444" and take["id"] != bill["id"], take

# A new code retires the old print; switching QR off closes the menu.
rot = call("POST", f"/portal/qr/{qr['id']}/rotate")
pub("GET", f"/qr/{qr['token']}", expect=404)
assert pub("GET", f"/qr/{rot['token']}")["label"] == qr["label"]
call("PUT", "/portal/site", dict(site_body, paymentInstructions="MTN MoMo 024 000 0000 (Osampim Lodge).", qrEnabled=False))
pub("GET", f"/qr/{rot['token']}", expect=404)
call("PUT", "/portal/site", dict(site_body, paymentInstructions="MTN MoMo 024 000 0000 (Osampim Lodge)."))
for b in (bill, take):
    call("POST", f"/orders/{b['id']}/void", {"reason": "CI smoke test"})
print("qr ordering ok")

# ---------- channel manager ----------
ch = call("POST", "/portal/channels", {"name": "Smoke channel manager", "source": "BookingCom", "webhookUrl": "http://localhost:5099/hook", "pushAvailability": True,
    "pushReservations": True, "horizonDays": 60, "isActive": True})
KEY, SECRET = ch["apiKey"], ch["webhookSecret"]
assert KEY.startswith("osk_") and ch["channel"]["keyPrefix"] == KEY[:12]
cid = ch["channel"]["id"]
capi = lambda method, path, body=None, expect=None, key=KEY: call(method, "/channel/v1" + path, body, expect, token="-", headers={"X-Api-Key": key})
capi("GET", "/products", key="osk_wrong-key-0000000000000000", expect=401)
products = capi("GET", "/products")
assert any(p["kind"] == "room" and p["code"] == "STD" for p in products) and any(p["kind"] == "rate" and p["code"] == "RACK" for p in products), products
ari = capi("GET", f"/ari?from={iso(arr)}&to={iso(dep)}")
std_ari = next(r for r in ari["roomTypes"] if r["roomCode"] == "STD")
assert min(std_ari["available"]) == offer()[0]["available"] and std_ari["rates"][0]["rateCode"] == "RACK" and len(std_ari["rates"][0]["amounts"]) == 2, std_ari

call("PUT", f"/portal/channels/{cid}/mappings", [{"kind": "Room", "externalCode": "BDC-STD", "internalId": std["id"]}, {"kind": "Rate", "externalCode": "BDC-BAR", "internalId": rack["id"]}])
assert [r["roomCode"] for r in capi("GET", f"/ari?from={iso(arr)}&to={iso(dep)}")["roomTypes"]] == ["BDC-STD"]

def ota(action, ref, rooms):
    return capi("POST", "/reservations", {"action": action, "reference": ref, "guest": {"name": "Hans Gruber-Smoke", "email": "hans@example.de", "phone": None,
        "nationality": "German"}, "rooms": rooms, "notes": "Late arrival", "amountPaid": 1500})
room = lambda dep_, amount: [{"roomCode": "BDC-STD", "rateCode": "BDC-BAR", "arrival": iso(arr), "departure": iso(dep_), "adults": 2, "children": 0, "amount": amount, "guestName": None}]
n1 = ota("new", "BDC-1001", room(dep, 1500))
assert n1["ok"] and n1["created"] and n1["status"] == "Confirmed", n1
fd = next(x for x in call("GET", f"{F}/reservations?search=BDC-1001")["items"])
full = call("GET", f"{F}/reservations/{fd['id']}")
assert full["source"] == "BookingCom" and full["externalReference"] == "BDC-1001" and full["totalAmount"] == 1500 and [n["rate"] for n in full["rooms"][0]["nights"]] == [750, 750], full
n2 = ota("modify", "BDC-1001", room(dep + datetime.timedelta(days=1), 2100))
assert n2["reservationNumber"] == n1["reservationNumber"] and not n2["created"]
assert call("GET", f"{F}/reservations/{fd['id']}")["totalAmount"] == 2100
assert not ota("new", "BDC-1001", room(dep + datetime.timedelta(days=1), 2100))["created"], "a resent booking is not doubled"
capi("POST", "/reservations", {"action": "new", "reference": "BDC-1002", "guest": {"name": "X"}, "rooms": [{"roomCode": "NOPE", "rateCode": "BDC-BAR", "arrival": iso(arr),
    "departure": iso(dep), "adults": 1, "children": 0}]}, expect=400)
cx = capi("POST", "/reservations", {"action": "cancel", "reference": "BDC-1001", "reason": "Guest cancelled on Booking.com"})
assert cx["status"] == "Cancelled"
assert call("GET", f"{F}/reservations/{fd['id']}")["cancellationFee"] == 0
logs = call("GET", f"/portal/channels/{cid}/activity")["inbound"]
assert any(not l["ok"] and "NOPE" in l["message"] for l in logs) and sum(1 for l in logs if l["ok"]) >= 4, logs

# Webhooks: changes since the connection was made go out signed — here a website booking made and cancelled now.
b4 = booking("Kweku Webhook-Smoke", "kweku.webhook@example.com")
pub("POST", f"/bookings/{b4['token']}/cancel", {"reason": None})
def pushed():
    call("POST", "/portal/run-now")
    return any('"ari.changed"' in b for _, b in received) and any('"reservation.changed"' in b and b4["number"] in b for _, b in received)
wait(pushed, "availability and reservation webhooks", 60)
for sig, body in received:
    t = sig.split(",")[0][2:]
    assert sig == f"t={t},v1=" + hmac.new(SECRET.encode(), f"{t}.{body}".encode(), hashlib.sha256).hexdigest(), "signature"
assert not any('"source":"BookingCom"' in b for _, b in received), "a channel is not told about its own bookings"
assert call("POST", f"/portal/channels/{cid}/test")["ok"]
rot = call("POST", f"/portal/channels/{cid}/rotate")
capi("GET", "/products", expect=401)
assert capi("GET", "/products", key=rot["apiKey"])
ov = call("GET", "/portal/overview")
assert ov["siteReady"] and ov["bookingEnabled"] and ov["activeChannels"] >= 1, ov
server.shutdown()
print("portal smoke test passed")

import os, runpy
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-payments.py"), run_name="__main__")
