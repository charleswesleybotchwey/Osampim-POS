"""CI smoke test for guest and staff portals (Sprint 4.4), run after the payments smoke (simulated gateway). Guests: the private stay link made at
check-in, the stay page, housekeeping requests opening a task, a fault opening a maintenance ticket, desk requests answered and declined, Do Not
Disturb, room service landing in the outlet's guest orders, the hotel guide, and paying the bill from the page. Staff: notices with
acknowledgements, a shift swap agreed by the colleague and approved onto the roster, and a details change approved into the employee record."""
import datetime, json, sys, time, urllib.error, urllib.parse, urllib.request, uuid

ROOT = "http://localhost:5000"
API = ROOT + "/api"
TOKEN = sys.argv[1]
U = lambda: str(uuid.uuid4())
today = datetime.date.today()
iso = lambda d: d.isoformat()
day = lambda n: today + datetime.timedelta(days=n)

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

pub = lambda method, path, body=None, expect=None: call(method, "/public" + path, body, expect, token="-")

def wait(check, what, seconds=40):
    for _ in range(seconds * 2):
        v = check()
        if v: return v
        time.sleep(0.5)
    raise AssertionError(f"timed out waiting for {what}")

def user(name, role):
    u = f"smoke.{name}" + U()[:6]
    call("POST", "/users", {"username": u, "fullName": f"Smoke {name.title()}", "password": "Smoke@12345", "pin": None, "email": None, "phone": None, "branchId": None,
                            "allowedOutletIds": None, "roles": [role], "mustChangePassword": False})
    me = call("POST", "/auth/login", {"username": u, "password": "Smoke@12345"}, token="-")
    return me["accessToken"], me["user"]["id"]

F, PO, H = "/frontdesk", "/portal", "/hr"
call("PUT", "/settings", {"branchId": None, "values": {"crm.messaging.public_url": ROOT, "frontdesk.stay_link_on_checkin": "true"}})

# ---------- check-in makes the guest's link ----------
std = next(t for t in call("GET", f"{F}/room-types") if t["code"] == "STD")
rack = next(x for x in call("GET", f"{F}/rate-plans") if x["code"] == "RACK")
rid = U()
res = call("PUT", f"{F}/reservations/{rid}", {"kind": "WalkIn", "source": "WalkIn", "newGuest": {"fullName": "Esi Portal-Smoke", "phone": "0244555666"}, "corporateAccountId": None,
    "rooms": [{"id": U(), "roomTypeId": std["id"], "ratePlanId": rack["id"], "arrival": iso(today), "departure": iso(day(2)), "adults": 1, "children": 0, "guestName": None,
               "overrides": None, "roomId": None}], "confirm": True})
room = next(r for r in call("GET", f"{F}/rooms") if r["roomTypeId"] == std["id"] and r["isActive"] and not r["isOccupied"] and r["housekeeping"] != "Dirty" and not r.get("currentBlock"))
stay = call("POST", f"{F}/reservations/{res['id']}/check-in", {"rooms": [{"reservationRoomId": res["rooms"][0]["id"], "roomId": room["id"]}], "idType": "Ghana Card",
                                                           "idNumber": "GHA-555666777-0"})[0]
link = call("GET", f"{F}/stays/{stay['id']}/guest-link")
T = link["token"]
assert len(T) == 22 and link["publicUrl"] == f"{ROOT}/stay/{T}" and link["phone"], link
msgs = call("GET", "/crm/messages?pageSize=200")
items = msgs["items"] if isinstance(msgs, dict) else msgs
assert any(T in (m.get("body") or "") for m in items), "the link was queued to the guest at check-in"
pub("GET", "/stay/not-a-real-token-at-all", expect=404)
v = pub("GET", f"/stay/{T}")
assert v["roomNumber"] == room["number"] and v["status"] == "InHouse" and v["guestName"] == "Esi Portal-Smoke" and not v["doNotDisturb"], v
print("stay page for room", v["roomNumber"])

# ---------- requests ----------
clean = pub("POST", f"/stay/{T}/requests", {"id": U(), "kind": "Cleaning", "details": "Please change the sheets", "requestedFor": None})
assert clean["status"] == "InProgress", clean
again = pub("POST", f"/stay/{T}/requests", {"id": clean["id"], "kind": "Cleaning", "details": "Please change the sheets", "requestedFor": None})
assert again["id"] == clean["id"]                                                         # a repeated tap is the same request
board = call("GET", "/housekeeping/board")
tasks = board.get("tasks") or [t for r in board.get("rooms", []) for t in ([r["task"]] if r.get("task") else [])]
assert any("change the sheets" in (t.get("notes") or "") for t in tasks), "the cleaning request is on the housekeeping task"

pub("POST", f"/stay/{T}/requests", {"id": U(), "kind": "Maintenance", "details": "  ", "requestedFor": None}, expect=400)
fault = pub("POST", f"/stay/{T}/requests", {"id": U(), "kind": "Maintenance", "details": "The air conditioner is dripping", "requestedFor": None})
ticket = wait(lambda: call("GET", f"/maintenance/tickets/{fault['id']}", expect=404), "the maintenance ticket for the guest's fault")
ts = ticket["summary"]
assert ts["roomNumber"] == room["number"] and ts["priority"] == "High" and ts["title"] == "The air conditioner is dripping", ts

pub("POST", f"/stay/{T}/requests", {"id": U(), "kind": "WakeUp", "details": None, "requestedFor": None}, expect=400)
late = datetime.datetime.combine(day(1), datetime.time(14, 0), tzinfo=datetime.timezone.utc).isoformat()
pub("POST", f"/stay/{T}/requests", {"id": U(), "kind": "LateCheckout", "details": None, "requestedFor": late}, expect=400)   # not the departure day
wake = pub("POST", f"/stay/{T}/requests", {"id": U(), "kind": "WakeUp", "details": None,
                                         "requestedFor": (datetime.datetime.now(datetime.timezone.utc) + datetime.timedelta(hours=10)).isoformat()})
assert wake["status"] == "New", wake
pub("POST", f"/stay/{T}/requests/{wake['id']}/cancel")
conc = pub("POST", f"/stay/{T}/requests", {"id": U(), "kind": "Concierge", "details": "A table for two at a seafood place tonight", "requestedFor": None})
open_ = call("GET", f"{F}/stay-requests?status=Open")
assert any(r["id"] == conc["id"] and r["roomNumber"] == room["number"] for r in open_) and not any(r["id"] == wake["id"] for r in open_), open_
call("PUT", f"{F}/stay-requests/{conc['id']}", {"status": "Declined", "response": None}, expect=400)   # a decline says why
call("PUT", f"{F}/stay-requests/{conc['id']}", {"status": "Declined", "response": "Fully booked tonight; tomorrow at 19:30?"})
call("PUT", f"{F}/stay-requests/{conc['id']}", {"status": "Done", "response": None}, expect=409)
seen = {r["id"]: r for r in pub("GET", f"/stay/{T}")["requests"]}
assert seen[conc["id"]]["status"] == "Declined" and "19:30" in seen[conc["id"]]["response"] and seen[wake["id"]]["status"] == "Cancelled", seen

# Do Not Disturb from the page shows on the room; asking for service lifts it.
call("PUT", f"/public/stay/{T}/dnd", {"on": True}, token="-")
assert pub("GET", f"/stay/{T}")["doNotDisturb"]
assert next(r for r in call("GET", "/housekeeping/board")["rooms"] if r["roomId"] == room["id"])["doNotDisturb"]
pub("POST", f"/stay/{T}/requests", {"id": U(), "kind": "Towels", "details": None, "requestedFor": None})
assert not pub("GET", f"/stay/{T}")["doNotDisturb"]
print("guest requests ok")

# ---------- room service and the hotel guide ----------
rest = next(o for o in call("GET", "/outlets") if o["type"] == "Restaurant")
site = call("GET", f"{PO}/site")
save = {k: site[k] for k in ["title", "tagline", "about", "address", "phone", "email", "whatsApp", "heroImageUrl", "accentColor", "bookingEnabled", "holdHours",
                             "paymentInstructions", "terms", "enquiriesEnabled", "qrEnabled", "qrOrdering", "qrSendToKitchen"]}
call("PUT", f"{PO}/site", {**save, "branchId": site["branchId"], "wifiName": "Osampim-Guest", "wifiPassword": "akwaaba2026", "checkoutTime": "11am", "roomServiceOutletId": rest["id"]}, expect=400)
call("PUT", f"{PO}/site", {**save, "branchId": site["branchId"], "wifiName": "Osampim-Guest", "wifiPassword": "akwaaba2026", "checkoutTime": "11:00", "roomServiceOutletId": rest["id"]})
call("POST", f"{PO}/guide", {"branchId": None, "category": "Dining", "title": "Riverside grill", "body": "Grilled tilapia and banku", "hours": None, "phone": None,
                             "url": "javascript:alert(1)", "sortOrder": 0, "isActive": True}, expect=400)
g = call("POST", f"{PO}/guide", {"branchId": None, "category": "Hotel", "title": "Breakfast", "body": "Garden Restaurant, every morning.", "hours": "6:30 to 10:00",
                                 "phone": None, "url": None, "sortOrder": 1, "isActive": True})
hidden = call("POST", f"{PO}/guide", {"branchId": None, "category": "Explore", "title": "Old draft", "body": "Not ready", "hours": None, "phone": None, "url": None, "sortOrder": 2,
                                      "isActive": False})
v = pub("GET", f"/stay/{T}")
assert v["wifiName"] == "Osampim-Guest" and v["checkoutTime"] == "11:00" and v["roomService"], v
assert any(x["id"] == g["id"] for x in v["guide"]) and not any(x["id"] == hidden["id"] for x in v["guide"]), v["guide"]
menu = pub("GET", f"/stay/{T}/menu")
item = next(i for i in menu["items"] if not i["soldOut"] and not any(gr["minSelect"] > 0 for gr in i["groups"]))
oid = U()
order = pub("POST", f"/stay/{T}/orders", {"id": oid, "items": [{"productId": item["id"], "qty": 2, "modifierIds": [], "notes": None}], "note": "No pepper"})
assert order["status"] == "Pending" and order["estimatedTotal"] == round(item["price"] * 2, 2), order
assert pub("POST", f"/stay/{T}/orders", {"id": oid, "items": [{"productId": item["id"], "qty": 2, "modifierIds": [], "notes": None}], "note": "No pepper"})["id"] == oid
queue = call("GET", f"{PO}/requests?outletId={rest['id']}")
rs = next(r for r in queue if r["id"] == oid)
assert rs["label"].startswith(f"Room {room['number']}") and rs["kind"] == "Order", rs
assert not any(p["kind"] == "RoomService" for p in call("GET", f"{PO}/qr?outletId={rest['id']}")), "the room-service point is not a public code"
acc = call("POST", f"{PO}/requests/{oid}/accept", {"targetOrderId": None, "sendToKitchen": False})
assert acc["status"] == "Accepted" and acc["orderNumber"], acc
assert next(o for o in pub("GET", f"/stay/{T}")["orders"] if o["id"] == oid)["status"] == "Accepted"
print("room service and guide ok")

# ---------- paying the bill from the page ----------
call("POST", f"{F}/folios/{stay['folioId']}/charges", {"id": U(), "kind": "Extra", "description": "Laundry", "quantity": 1, "unitPrice": 80, "taxInclusive": True})
v = pub("GET", f"/stay/{T}")
due = v["balance"]
assert due > 0 and v["payOptions"]["amountDue"] == due and v["payOptions"]["mobileMoney"], v["payOptions"]
c = pub("POST", f"/stay/{T}/pay", {"channel": "MobileMoney", "phone": "0244555222", "network": "MTN", "email": None})
assert c["status"] == "Pending" and c["amount"] == due, c
c = pub("GET", f"/stay/{T}/pay/{c['id']}")
assert c["status"] == "Succeeded", c
fo = wait(lambda: (f := call("GET", f"{F}/folios/{stay['folioId']}")) and abs(f["balance"]) < 0.005 and f, "the guest's payment on the folio")
p = next(x for x in fo["postings"] if x.get("gatewayChargeId") == c["id"])
assert p["kind"] == "Payment" and p["amount"] == -due and "stay page" in p["note"], p
assert sum(1 for x in fo["postings"] if x.get("gatewayChargeId") == c["id"]) == 1
pub("GET", f"/stay/{T}/pay/{c['id']}")                                                    # asking again records nothing twice
assert sum(1 for x in call("GET", f"{F}/folios/{stay['folioId']}")["postings"] if x.get("gatewayChargeId") == c["id"]) == 1
v = pub("GET", f"/stay/{T}")
assert v["payOptions"] is None and abs(v["balance"]) < 0.005, v
pub("POST", f"/stay/{T}/pay", {"channel": "MobileMoney", "phone": "0244555222", "network": "MTN", "email": None}, expect=409)
old = T
T = call("GET", f"{F}/stays/{stay['id']}/guest-link?renew=true")["token"]
assert T != old
pub("GET", f"/stay/{old}", expect=404)
pub("GET", f"/stay/{T}")
print("guest payment ok")

# ---------- staff portal ----------
ama, ama_uid = user("portala", "Chef")
kofi, kofi_uid = user("portalk", "Chef")
def emp(first, uid, phone):
    return call("POST", f"{H}/employees", {"firstName": first, "lastName": "Portal", "otherNames": None, "gender": "Female", "dateOfBirth": "1995-05-05", "phone": phone,
        "email": None, "address": "Osu", "emergencyContact": None, "ghanaCard": None, "ssnitNumber": None, "department": "Kitchen", "position": "Cook",
        "employmentType": "Permanent", "hireDate": "2025-02-03", "basicSalary": 3000, "hourlyRate": 0, "payMethod": "Bank", "bankName": "GCB", "bankAccount": "2233445566",
        "momoNumber": None, "ssnitExempt": False, "nonResident": False, "annualLeaveDays": None, "userId": uid, "payItems": []})
ea, ek = emp("Ama", ama_uid, "0244000777"), emp("Kofi", kofi_uid, "0244000888")
shifts = {x["code"]: x for x in call("GET", f"{H}/shifts")}
d3 = day(3)
call("PUT", f"{H}/roster", {"cells": [{"employeeId": ea["id"], "date": iso(d3), "shiftTypeId": shifts["AM"]["id"], "note": None},
                                     {"employeeId": ek["id"], "date": iso(d3), "shiftTypeId": shifts["PM"]["id"], "note": None}], "clear": False})

n = call("POST", f"{H}/notices", {"title": "New hygiene rules", "body": "Hairnets in the kitchen at all times.", "department": "Kitchen", "branchId": None, "pinned": True,
                                  "requiresAck": True, "expiresOn": None})
mine = call("GET", f"{H}/me/portal", token=ama)
assert any(x["id"] == n["id"] and not x["readAt"] for x in mine["announcements"]) and mine["unread"] >= 1, mine
assert any(c["id"] == ek["id"] for c in mine["colleagues"])
call("POST", f"{H}/me/notices/{n['id']}/read?acknowledge=true", token=ama)
assert next(x for x in call("GET", f"{H}/notices") if x["id"] == n["id"])["acknowledged"] >= 1
readers = call("GET", f"{H}/notices/{n['id']}/readers")
assert any(r["employeeId"] == ea["id"] and r["acknowledgedAt"] for r in readers) and any(r["employeeId"] == ek["id"] and not r["readAt"] for r in readers), readers
call("POST", f"{H}/notices", {"title": "x", "body": "y", "department": None, "branchId": None, "pinned": False, "requiresAck": False, "expiresOn": None}, token=ama, expect=403)

call("POST", f"{H}/me/swaps", {"kind": "Cover", "date": iso(d3), "colleagueId": ek["id"], "reason": "Clinic"}, token=ama, expect=400)   # Kofi is working: swap, not cover
sw = call("POST", f"{H}/me/swaps", {"kind": "Swap", "date": iso(d3), "colleagueId": ek["id"], "reason": "Family visit in the morning"}, token=ama)
assert sw["status"] == "Requested" and sw["requesterShift"] and sw["colleagueShift"], sw
call("POST", f"{H}/swaps/{sw['id']}/decide", {"approve": True, "note": None}, expect=409)            # the colleague has not agreed yet
call("POST", f"{H}/me/swaps/{sw['id']}/accept", token=ama, expect=409)                              # only the colleague answers
call("POST", f"{H}/me/swaps/{sw['id']}/accept", token=kofi)
call("POST", f"{H}/swaps/{sw['id']}/decide", {"approve": True, "note": "Fine"})
cells = {c["employeeId"]: c["shiftTypeId"] for c in call("GET", f"{H}/roster?from={iso(d3)}")["cells"] if c["date"] == iso(d3)}
assert cells[ea["id"]] == shifts["PM"]["id"] and cells[ek["id"]] == shifts["AM"]["id"], cells
print("notices and shift swap ok")

ch = call("POST", f"{H}/me/profile-changes", {"phone": "0244000999", "email": None, "address": None, "emergencyContact": "Kwame Portal (brother) 0200000001",
                                             "bankName": None, "bankAccount": None, "momoNumber": "0551230000", "payMethod": "MobileMoney", "note": "New MoMo wallet"}, token=ama)
assert ch["status"] == "Pending" and len(ch["changes"]) == 4, ch
call("POST", f"{H}/me/profile-changes", {"phone": "0244000111", "email": None, "address": None, "emergencyContact": None, "bankName": None, "bankAccount": None,
                                         "momoNumber": None, "payMethod": None, "note": None}, token=ama, expect=409)
call("POST", f"{H}/profile-changes/{ch['id']}/decide", {"approve": True, "note": None})
e = call("GET", f"{H}/employees/{ea['id']}")
assert e["phone"] == "0244000999" and e["payMethod"] == "MobileMoney" and e["momoNumber"] == "0551230000" and "Kwame" in e["emergencyContact"], e
call("PUT", "/settings", {"branchId": None, "values": {"frontdesk.stay_link_on_checkin": "false"}})
print("portals smoke test passed")

import os, runpy
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-cloud.py"), run_name="__main__")
