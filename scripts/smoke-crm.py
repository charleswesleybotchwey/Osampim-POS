"""CI smoke test for CRM and loyalty (Sprint 4.1): one guest profile across departments (front desk stay, POS bills, an event), duplicate check, masked
contacts for floor staff, tiers and the VIP flag, points earned (with their liability), paid with and given back, refunds taking points back, coupons,
gift and promotional vouchers, complaints with a goodwill voucher, consent-based campaigns, birthday greetings and the unsubscribe link — with the
ledger reconciled to the points and vouchers outstanding."""
import json, sys, time, uuid, datetime, urllib.request, urllib.error

API = "http://localhost:5000/api"
TOKEN = sys.argv[1]
U = lambda: str(uuid.uuid4())
today = datetime.date.today()
now = datetime.datetime.now(datetime.timezone.utc)
iso = lambda d: d.isoformat()
r2 = lambda x: round(x + 0.0, 2)
C = "/crm"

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

call("PUT", "/settings", {"branchId": None, "values": {"crm.messaging.mode": "simulate", "crm.messaging.public_url": "http://localhost:5000", "crm.messaging.sender_name": "Osampim Lodge"}})
waiter, _ = user("crmwaiter", "Waiter")
cfg = call("GET", f"{C}/loyalty/settings")
assert cfg["pointsPerCedi"] == 1 and cfg["pointValue"] == 0.02 and cfg["minRedeem"] == 100, cfg
PV = cfg["pointValue"]

# ---------- tiers ----------
silver = call("POST", f"{C}/tiers", {"name": "Silver", "rank": 1, "minSpend": 0, "earnMultiplier": 1, "isVip": False, "benefits": "Late check-out on request", "color": "#94a3b8", "isActive": True})
gold = call("POST", f"{C}/tiers", {"name": "Gold", "rank": 2, "minSpend": 2000, "earnMultiplier": 1.5, "isVip": True, "benefits": "Welcome drink, room upgrade when available", "color": "#d97706", "isActive": True})
call("POST", f"{C}/tiers", {"name": "Bronze", "rank": 2, "minSpend": 0, "earnMultiplier": 1, "isVip": False, "benefits": None, "color": None, "isActive": True}, expect=409)

# ---------- profiles ----------
bday = datetime.date(1992 if (today.month, today.day) == (2, 29) else 1990, today.month, today.day)
ama = call("POST", f"{C}/guests", {"fullName": "Ama Owusu-Smoke", "phone": "024 455 5010", "email": "ama.smoke@example.com", "nationality": "Ghanaian", "address": "East Legon",
    "corporateAccountId": None, "notes": None, "birthday": iso(bday), "anniversary": None, "preferences": "Vegetarian, High floor, vegetarian", "crmNotes": "Likes the garden table",
    "enrol": True, "consent": {"email": True, "sms": True, "whatsApp": False, "source": "Registration card"}})
A = ama["card"]["id"]
assert ama["card"]["membershipNumber"].startswith("MBR") and ama["card"]["tier"]["name"] == "Silver" and ama["card"]["preferences"] == "Vegetarian,High floor", ama["card"]
assert ama["consent"]["sms"] and ama["consent"]["source"] == "Registration card"
call("POST", f"{C}/guests", {"fullName": "Ama O.", "phone": "+233 24 455 5010", "email": None, "nationality": None, "address": None, "corporateAccountId": None, "notes": None,
    "birthday": None, "anniversary": None, "preferences": None, "crmNotes": None}, expect=409)                             # same phone written differently
kojo = call("POST", f"{C}/guests", {"fullName": "Kojo Smoke", "phone": "0207770202", "email": None, "nationality": None, "address": None, "corporateAccountId": None, "notes": None,
    "birthday": None, "anniversary": None, "preferences": None, "crmNotes": None, "enrol": True})["card"]
K = kojo["id"]
walkin = call("POST", f"{C}/guests/quick", {"fullName": "Efua Walk-in", "phone": "0551230000", "email": None, "enrol": False, "consentSms": True, "consentWhatsApp": False, "consentEmail": False})
assert walkin["membershipNumber"] is None
card = call("GET", f"{C}/guests/card?guestId={A}", token=waiter)
assert card["phone"] == "*******010" and card["email"].startswith("a*") and card["email"].endswith("@example.com") and "smoke" not in card["email"], card                                      # floor staff see masked contacts
call("PUT", f"{C}/guests/{A}", {"fullName": "x", "phone": None, "email": None, "nationality": None, "address": None, "corporateAccountId": None, "notes": None, "birthday": None,
    "anniversary": None, "preferences": None, "crmNotes": None}, token=waiter, expect=403)
assert call("GET", f"{C}/guests/card?member={ama['card']['membershipNumber'].lower()}")["id"] == A
assert any(g["id"] == A for g in call("GET", f"{C}/guests?search=4555010")), "found by phone digits"

# ---------- POS bills for a member earn points ----------
rest = next(o for o in call("GET", "/outlets") if o["type"] == "Restaurant")
snap = call("GET", f"/catalogue/snapshot?outletId={rest['id']}")
banku = next((p for p in snap["products"] if p["sku"] == "BANKU"), None) or next(p for p in snap["products"] if p.get("isActive", True))

def open_bill(customer=None, coupon=None, qty=1, token=None, expect=None):
    oid = U()
    o = call("PUT", f"/orders/{oid}", {"outletId": rest["id"], "type": "Takeaway", "priceLevel": "Regular", "covers": 1, "discountType": "None", "discountValue": 0,
        "customerName": None, "customerId": customer, "couponCode": coupon, "lines": [{"id": U(), "productId": banku["id"], "qty": qty}]}, token=token, expect=expect)
    return o

def pay(o, payments, expect=None):
    return call("POST", f"/orders/{o['id']}/pay", {"payments": payments}, expect=expect)

def card_pay(amount, ref="CRM-SMOKE"): return {"id": U(), "method": "Card", "amount": r2(amount), "reference": ref}
profile = lambda g: call("GET", f"{C}/guests/{g}")

b1 = open_bill(A, qty=2)
b1 = pay(b1, [card_pay(b1["total"])])
assert b1["status"] == "Closed"
p = wait(lambda: (x := profile(A)) and x["card"]["visits"] >= 1 and x, "the first bill to reach CRM")
assert p["card"]["pointsBalance"] == int(b1["total"]) and p["activity"][0]["channel"] == "Pos" and p["activity"][0]["points"] == int(b1["total"]), p["activity"]
print("bill", b1["number"], b1["total"], "→", p["card"]["pointsBalance"], "points")

# ---------- coupons ----------
cp = call("POST", f"{C}/coupons", {"code": "welcome10", "description": "Welcome offer", "discountType": "Percent", "discountValue": 10, "minSpend": 50, "maxDiscount": None,
    "validFrom": None, "validTo": None, "usageLimit": None, "perGuestLimit": 1, "membersOnly": False, "isActive": True})
assert cp["code"] == "WELCOME10"
q = call("POST", f"{C}/coupons/check", {"code": "welcome10", "guestId": A, "subtotal": 170})
assert q["discount"] == 17, q
b2 = open_bill(A, coupon="welcome10", qty=2, token=waiter)                                       # a waiter without the discount right can apply a coupon
assert b2["couponCode"] == "WELCOME10" and b2["discountAmount"] == r2(b2["subtotal"] * 0.1), (b2["couponCode"], b2["discountAmount"], b2["subtotal"])
b2 = pay(b2, [card_pay(b2["total"])])
wait(lambda: next(c for c in call("GET", f"{C}/coupons") if c["code"] == "WELCOME10")["uses"] == 1, "the coupon use")
open_bill(A, coupon="WELCOME10", expect=409)                                                         # once per guest
open_bill(None, coupon="WELCOME10", expect=409)                                                      # per-guest coupons need the guest

# ---------- paying with points ----------
adj = U()
call("POST", f"{C}/guests/{A}/points", {"id": adj, "points": 500, "reason": "Welcome gesture"})
call("POST", f"{C}/guests/{A}/points", {"id": adj, "points": 500, "reason": "Welcome gesture"})           # replay
call("POST", f"{C}/guests/{A}/points", {"id": U(), "points": 10, "reason": "x"}, token=waiter, expect=403)
before = wait(lambda: (x := profile(A)) and x["card"]["visits"] >= 2 and x, "the coupon bill")["card"]["pointsBalance"]
b4 = open_bill(A)
pay(b4, [{"id": U(), "method": "Points", "amount": r2(b4["total"] + 10), "reference": None}], expect=400)         # more than is due
pid = U()
b4 = pay(b4, [{"id": pid, "method": "Points", "amount": 5, "reference": None}])
assert b4["status"] == "Open" and next(x for x in b4["payments"] if x["id"] == pid)["reference"] == "250 points", b4["payments"]
assert profile(A)["card"]["pointsBalance"] == before - 250
b4 = call("POST", f"/payments/{pid}/reverse", {"reason": "Guest kept the points"})
assert profile(A)["card"]["pointsBalance"] == before, "points given back"
b4 = pay(b4, [{"id": U(), "method": "Points", "amount": 5, "reference": None}, card_pay(b4["total"] - 5)])
assert b4["status"] == "Closed"
act = wait(lambda: next((a for a in profile(A)["activity"] if a["reference"] == b4["number"]), None), "bill " + b4["number"])
assert act["amount"] == r2(b4["total"] - 5) and profile(A)["card"]["pointsBalance"] == before - 250 + act["points"], act   # points-paid part earns nothing
kb = open_bill(K)
pay(kb, [{"id": U(), "method": "Points", "amount": 5, "reference": None}], expect=409)               # below the minimum to redeem
pay(kb, [card_pay(kb["total"])])
print("points: paid 250 and given back; balance", before)

# ---------- vouchers ----------
accounts = {a["code"]: a["id"] for a in call("GET", f"{C}/accounts")}
gift = call("POST", f"{C}/vouchers", {"id": U(), "kind": "Gift", "value": 200, "price": 200, "paidFromAccountId": accounts["1020"], "guestId": None, "issuedToName": "Yaa Asantewaa",
    "expiresOn": iso(today + datetime.timedelta(days=180)), "note": "Christmas gift"})
promo = call("POST", f"{C}/vouchers", {"id": U(), "kind": "Promotional", "value": 50, "price": 0, "paidFromAccountId": None, "guestId": K, "issuedToName": None, "expiresOn": None, "note": None})
assert gift["code"].startswith("GV-") and gift["balance"] == 200 and promo["issuedToName"] == "Kojo Smoke", (gift, promo)
call("POST", f"{C}/vouchers", {"id": U(), "kind": "Gift", "value": 100, "price": 0, "paidFromAccountId": None, "guestId": None, "issuedToName": "x", "expiresOn": None, "note": None}, expect=400)
b6 = open_bill()
pay(b6, [{"id": U(), "method": "Voucher", "amount": 10, "reference": "GV-ZZZZ-ZZZZ"}], expect=400)
pay(b6, [{"id": U(), "method": "Voucher", "amount": 60, "reference": promo["code"]}], expect=409)       # only 50 on it
typed = gift["code"].replace("-", "").lower()
b6 = pay(b6, [{"id": U(), "method": "Voucher", "amount": 50, "reference": typed}, card_pay(b6["total"] - 50)])
assert b6["status"] == "Closed" and call("GET", f"{C}/vouchers/lookup?code={typed}")["balance"] == 150
call("POST", f"{C}/vouchers/{gift['id']}/cancel", {"reason": "x", "refundFromAccountId": accounts["1020"]}, expect=409)
assert call("POST", f"{C}/vouchers/{promo['id']}/cancel", {"reason": "Issued by mistake", "refundFromAccountId": None})["status"] == "Cancelled"

# ---------- a refund takes its share of the points back ----------
b7 = open_bill(A, qty=2)
b7 = pay(b7, [card_pay(b7["total"])])
bal = wait(lambda: (x := profile(A)) and any(a["reference"] == b7["number"] for a in x["activity"]) and x, "bill " + b7["number"])["card"]["pointsBalance"]
call("POST", f"/orders/{b7['id']}/refunds", {"id": U(), "lines": None, "amount": r2(b7["total"] / 2), "method": "Card", "reason": "Cold food", "reference": "CRM-RF", "restockItems": False})
p = wait(lambda: (x := profile(A)) and any(a["reversal"] for a in x["activity"]) and x, "the refund to reach CRM")
assert p["card"]["pointsBalance"] == bal - int(b7["total"]) // 2, (bal, p["card"]["pointsBalance"])

# ---------- an event for the guest; the year's spend makes her Gold (VIP at the front desk) ----------
garden = next(v for v in call("GET", "/events/venues") if v["code"] == "GARDEN")
eid = U(); st, en = now - datetime.timedelta(hours=1), now + datetime.timedelta(hours=3)
call("PUT", f"/events/{eid}", {"id": eid, "title": "Ama's 35th birthday lunch", "kind": "Party", "clientName": "Ama Owusu-Smoke", "clientPhone": None, "clientEmail": None, "clientCompany": None,
    "clientTin": None, "guests": 30, "startAt": st.isoformat(), "endAt": en.isoformat(), "notes": None, "packageId": None, "discount": 0,
    "venues": [{"venueId": garden["id"], "startAt": st.isoformat(), "endAt": en.isoformat(), "layout": None}],
    "lines": [{"category": "Catering", "description": "Birthday buffet", "qty": 1, "unitPrice": 100, "perGuest": True}], "staff": None, "instalments": None, "guestId": A})
call("POST", f"/events/{eid}/quote")
call("POST", f"/events/{eid}/confirm", {"waiveDeposit": True, "note": "Gold member, pays on the day"})
ev = call("POST", f"/events/{eid}/invoice", {"finalGuests": None})
assert ev["guestId"] == A and ev["summary"]["status"] == "Invoiced"
p = wait(lambda: (x := profile(A)) and any(a["channel"] == "Event" for a in x["activity"]) and x, "the event to reach CRM")
assert p["card"]["tier"]["name"] == "Gold" and p["spendLast12Months"] >= 2000, (p["card"]["tier"], p["spendLast12Months"])
fd = call("GET", "/frontdesk/guests?search=Owusu-Smoke")
assert fd[0]["isVip"], fd                                                                             # Gold is a VIP tier
# the front-desk stay from the first smoke test is on its guest's profile
stays = [g for g in call("GET", f"{C}/guests?sort=visits&take=20") if g["visits"] > 0]
assert any(any(a["channel"] == "Stay" for a in profile(g["id"])["activity"]) for g in stays), "check-out recorded a stay"
print("Ama:", p["card"]["visits"], "visits, spent", p["card"]["totalSpend"], "tier", p["card"]["tier"]["name"])

# ---------- complaints and compliments ----------
fb = call("POST", f"{C}/feedback", {"id": U(), "kind": "Complaint", "channel": "InPerson", "department": "Restaurant", "rating": 2, "subject": "Food arrived cold",
    "details": "Banku was cold at the table.", "reference": b7["number"], "guestId": A, "guestName": None, "contact": None}, token=waiter)
s = fb["summary"]
assert s["number"].startswith("FB") and s["status"] == "Open" and s["dueAt"] and s["guestName"] == "Ama Owusu-Smoke", s
ok = call("POST", f"{C}/feedback", {"id": U(), "kind": "Compliment", "channel": "InPerson", "department": "Front office", "rating": 5, "subject": "Warm welcome",
    "details": None, "reference": None, "guestId": None, "guestName": "Mr Mensah", "contact": None}, token=waiter)
assert ok["summary"]["status"] == "Closed"
assert len(call("GET", f"{C}/feedback", token=waiter)) == 2                                               # staff see what they logged
call("POST", f"{C}/feedback/{s['id']}/assign", {"userId": None, "status": "InProgress"}, token=waiter, expect=403)
me = next(u for u in call("GET", f"{C}/staff") if u["name"] == "System Administrator")
call("POST", f"{C}/feedback/{s['id']}/assign", {"userId": me["id"], "status": None})
call("POST", f"{C}/feedback/{s['id']}/resolve", {"resolution": "", "goodwillVoucher": None, "close": False}, expect=400)
done = call("POST", f"{C}/feedback/{s['id']}/resolve", {"resolution": "Apologised and replaced the meal", "goodwillVoucher": 30, "close": True})
assert done["summary"]["status"] == "Closed" and done["voucher"]["value"] == 30 and done["voucher"]["guestId"] == A, done
call("POST", f"{C}/feedback/{s['id']}/resolve", {"resolution": "again", "goodwillVoucher": None, "close": True}, expect=409)
dash = call("GET", f"{C}/feedback/dashboard")
assert dash["complaints30"] >= 1 and dash["compliments30"] >= 1 and any(d["department"] == "Restaurant" for d in dash["byDepartment"]), dash

# ---------- campaigns (consent only) and birthday greetings ----------
camp = call("POST", f"{C}/campaigns", {"name": "December offer", "kind": "Manual", "channel": "Sms", "subject": None,
    "body": "Hello {first_name}, enjoy 10% off with WELCOME10 at {hotel}. You have {points} points.", "audience": {"membersOnly": True}})
pv = call("GET", f"{C}/campaigns/{camp['id']}/preview")
assert pv["reachable"] == 1 and pv["noConsent"] >= 1 and pv["sample"] == ["Ama Owusu-Smoke"] and pv["sampleMessage"].startswith("Hello Ama, enjoy 10% off with WELCOME10 at Osampim Lodge."), pv
sent = call("POST", f"{C}/campaigns/{camp['id']}/send")
assert sent["status"] == "Sent" and sent["recipients"] == 1, sent
assert call("POST", f"{C}/campaigns/{camp['id']}/send")["recipients"] == 1                              # sending twice does nothing more
call("POST", f"{C}/messages/send-now")
msgs = call("GET", f"{C}/messages?campaignId={camp['id']}")
assert len(msgs) == 1 and msgs[0]["status"] == "Sent" and msgs[0]["to"] == "233244555010", msgs
bd = call("POST", f"{C}/campaigns", {"name": "Birthday greeting", "kind": "Birthday", "channel": "Email", "subject": "Happy birthday, {first_name}!",
    "body": "Dear {first_name},\nEveryone at {hotel} wishes you a happy birthday. Show this e-mail for a free dessert this week.", "audience": None})
call("POST", f"{C}/campaigns/{bd['id']}/send", expect=409)
call("POST", f"{C}/campaigns/{bd['id']}/on")
call("POST", f"{C}/upkeep"); call("POST", f"{C}/upkeep")                                                   # twice: one greeting a year
greet = call("GET", f"{C}/messages?campaignId={bd['id']}")
assert len(greet) == 1 and greet[0]["subject"] == "Happy birthday, Ama!" and "/api/public/crm/unsubscribe?t=" in greet[0]["body"], greet
test = call("POST", f"{C}/campaigns/{camp['id']}/test", {"to": "0244000000"})
assert test["to"] == "233244000000"
call("POST", f"{C}/messages/send-now")
st_ = call("GET", f"{C}/messaging/status")
assert st_["mode"] == "simulate" and st_["queued"] == 0, st_
token = greet[0]["body"].split("unsubscribe?t=")[1].split()[0]
with urllib.request.urlopen(f"http://localhost:5000/api/public/crm/unsubscribe?t={token}") as r:
    assert "will not receive" in r.read().decode()
c2 = profile(A)["consent"]
assert c2["doNotContact"] and not c2["sms"] and not c2["email"] and c2["source"] == "Unsubscribe link", c2
assert call("GET", f"{C}/campaigns/{camp['id']}/preview")["reachable"] == 0

# ---------- the ledger agrees with the points and vouchers outstanding ----------
def reconciled():
    call("POST", "/accounting/auto-post")
    rows = call("GET", "/accounting/reports/trial-balance")
    bal = lambda c: next((r2(r["credit"] - r["debit"]) for r in rows["rows"] if r["code"] == c), 0)
    points = sum(g["pointsBalance"] for g in call("GET", f"{C}/guests?members=true&take=500"))
    vouchers = sum(v["balance"] for v in call("GET", f"{C}/vouchers?status=Active"))
    ok = bal("2330") == r2(points * PV) and bal("2310") == r2(vouchers) and r2(rows["totalDebit"]) == r2(rows["totalCredit"])
    return ok or print("waiting for journals:", bal("2330"), r2(points * PV), bal("2310"), r2(vouchers))
wait(reconciled, "the points and voucher liabilities to match the ledger", 60)
d = call("GET", f"{C}/loyalty/dashboard")
assert d["members"] >= 2 and d["pointsOutstanding"] > 0 and any(t["name"] == "Gold" and t["members"] >= 1 for t in d["tiers"]), d
assert any(u["guestId"] == A and u["kind"] == "Birthday" and u["inDays"] == 0 for u in d["upcoming"]), d["upcoming"]
print("crm smoke test passed")

import os, runpy
sys.argv = [sys.argv[0], TOKEN]
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-portal.py"), run_name="__main__")
