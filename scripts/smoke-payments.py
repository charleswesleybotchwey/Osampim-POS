"""CI smoke test for payment gateways and GRA E-VAT (Sprint 4.3), run with the simulated gateway (Payments__Provider=Simulated) and the
simulated GRA stamp: mobile-money prompts at the till (declined, waiting, approved only once the gateway confirms), the charge claimed by exactly
one bill for exactly its amount, hand-recorded mobile money refused when the property requires the gateway, refunds sent back through the
gateway, guests paying their online-booking deposit (prompt with a one-time code, and the card page), desk deposits, money paid but never
recorded sent back from Payments, callbacks only triggering a check, receipts signed for GRA, and a payout posted to the ledger."""
import datetime, json, sys, time, urllib.error, urllib.parse, urllib.request, uuid

ROOT = "http://localhost:5000"
API = ROOT + "/api"
TOKEN = sys.argv[1]
U = lambda: str(uuid.uuid4())
today = datetime.date.today()
iso = lambda d: d.isoformat()
day = lambda n: today + datetime.timedelta(days=n)
r2 = lambda v: round(v + 1e-9, 2)

def call(method, path, body=None, expect=None, token=None, raw=False, form=None):
    h = {"Content-Type": "application/x-www-form-urlencoded" if form else "application/json"}
    if token != "-": h["Authorization"] = f"Bearer {token or TOKEN}"
    data = urllib.parse.urlencode(form).encode() if form else None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(API + path, method=method, data=data, headers=h)
    try:
        with urllib.request.urlopen(req) as r:
            text = r.read().decode()
            if raw: return r.status, r.headers.get("Content-Type"), text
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
    return call("POST", "/auth/login", {"username": u, "password": "Smoke@12345"}, token="-")["accessToken"]

P, F, A = "/payments", "/frontdesk", "/accounting"
gw = call("GET", f"{P}/gateway")
assert gw["enabled"] and gw["provider"] == "Simulated" and gw["mobileMoney"] and gw["refunds"] and gw["networks"] == ["MTN", "Telecel", "AT"], gw
call("PUT", "/settings", {"branchId": None, "values": {"gra.evat.mode": "simulate", "payments.require_gateway_momo": "true", "crm.messaging.public_url": ROOT}})
assert call("GET", f"{P}/gateway")["evatMode"] == "simulate"

# ---------- the till: a prompt to the payer's phone ----------
rest = next(o for o in call("GET", "/outlets") if o["type"] == "Restaurant")
snap = call("GET", f"/catalogue/snapshot?outletId={rest['id']}")
banku = next((p for p in snap["products"] if p["sku"] == "BANKU"), None) or next(p for p in snap["products"] if p.get("isActive", True))

def open_bill(qty=1):
    return call("PUT", f"/orders/{U()}", {"outletId": rest["id"], "type": "Takeaway", "priceLevel": "Regular", "covers": 1, "discountType": "None", "discountValue": 0,
        "customerName": None, "customerId": None, "lines": [{"id": U(), "productId": banku["id"], "qty": qty}]})

def prompt(purpose, pid, ref, amount, phone, network=None, expect=None, token=None, channel="MobileMoney"):
    return call("POST", f"{P}/charges", {"id": U(), "purpose": purpose, "purposeId": pid, "purposeRef": ref, "amount": amount, "channel": channel, "phone": phone,
        "network": network, "email": None, "payerName": None}, expect=expect, token=token)

charge = lambda cid: call("GET", f"{P}/charges/{cid}")
o = open_bill(2)
total = o["total"]
prompt("Order", o["id"], o["number"], total, "0244", expect=400)                      # not a mobile number
prompt("OnlineBooking", o["id"], o["number"], total, "0244111222", expect=400)       # only the booking site starts these
declined = prompt("Order", o["id"], o["number"], total, "0244111000")
assert declined["status"] == "Failed" and "Declined" in declined["message"], declined
c = prompt("Order", o["id"], o["number"], total, "024 411 1222")                     # network guessed from the prefix
assert c["status"] == "Pending" and c["network"] == "MTN" and c["phoneMasked"] == "024•••222", c
prompt("Order", o["id"], o["number"], total, "0244111222", expect=409)               # a second tap while the first waits
cashier = user("paycashier", "Cashier")
call("POST", f"/orders/{o['id']}/pay", {"payments": [{"id": U(), "method": "MobileMoney", "amount": total, "reference": "SCREENSHOT-1", "provider": "MTN MoMo"}]}, expect=403, token=cashier)
c = charge(c["id"])
assert c["status"] == "Succeeded" and abs(c["fee"] - total * 0.01) < 0.006 and c["providerReference"].startswith("SIM-"), c
call("POST", f"/orders/{o['id']}/pay", {"payments": [{"id": U(), "method": "MobileMoney", "amount": r2(total - 1), "gatewayChargeId": c["id"]}]}, expect=400)   # another amount
call("POST", f"/orders/{o['id']}/pay", {"payments": [{"id": U(), "method": "MobileMoney", "amount": total, "gatewayChargeId": declined["id"]}]}, expect=400)  # a failed charge
pid = U()
o = call("POST", f"/orders/{o['id']}/pay", {"payments": [{"id": pid, "method": "MobileMoney", "amount": total, "gatewayChargeId": c["id"]}]}, token=cashier)
assert o["status"] == "Closed", o["status"]
p = next(x for x in o["payments"] if x["id"] == pid)
assert p["gatewayChargeId"] == c["id"] and p["reference"] == c["providerReference"] and p["note"] == "Verified with Simulated", p
other = open_bill()
call("POST", f"/orders/{other['id']}/pay", {"payments": [{"id": U(), "method": "MobileMoney", "amount": total, "gatewayChargeId": c["id"]}]}, expect=400)   # used once only
assert charge(c["id"])["claimedBy"] == pid
print("till: prompt approved and recorded on", o["number"], total)

# A cashier who records mobile money by hand needs a supervisor once the gateway is required; with the right it is noted as verified by hand.
o2 = call("POST", f"/orders/{other['id']}/pay", {"payments": [{"id": U(), "method": "MobileMoney", "amount": other["total"], "reference": "MP-SMOKE-HAND", "provider": "MTN MoMo"}]})
assert o2["status"] == "Closed" and o2["payments"][0]["note"] == "Verified by hand", o2["payments"]

# ---------- GRA E-VAT: the bill and its refund are signed, and the stamp is on the receipt ----------
rcpt = wait(lambda: (x := call("GET", f"/orders/{o['id']}/receipt")) and x["fiscal"] and x["fiscal"]["status"] == "Signed" and x, "the GRA stamp")
assert rcpt["fiscal"]["sdcId"] == "SIMULATED-SDC" and rcpt["fiscal"]["qrText"].startswith("GRA E-VAT SIMULATED|" + o["number"]), rcpt["fiscal"]
f = rcpt["fiscal"]   # the GRA receipt layout: internal data, MRC, GRA's time, the line count, and who served
assert f["mrc"] == "SIMULATED" and len(f["internalData"]) == 29 and f["fiscalTime"] and f["lineItemCount"] == len([l for l in rcpt["order"]["lines"] if not l["isVoided"]]) and rcpt["cashierName"], rcpt
inv = next(e for e in call("GET", f"{P}/einvoices") if e["number"] == o["number"])
detail = call("GET", f"{P}/einvoices/{inv['id']}")
body = json.loads(detail["requestJson"])
assert body["flag"] == "INVOICE" and body["invoiceNumber"] == o["number"] and abs(body["totalAmount"] - total) < 0.01 and len(body["items"]) == 1, body
assert abs(body["totalVat"] + body["totalLevy"] - o["taxTotal"]) < 0.02, (body["totalVat"], body["totalLevy"], o["taxTotal"])

# ---------- refund back to the payer's wallet ----------
half = r2(total / 2)
o = call("POST", f"/orders/{o['id']}/refunds", {"id": U(), "lines": None, "amount": half, "method": "MobileMoney", "reason": "Cold food", "reference": None,
    "restockItems": False, "gatewayChargeId": c["id"]})
assert o["amountRefunded"] == half and o["refunds"][0]["reference"].startswith("SIMR-"), o["refunds"]
c = charge(c["id"])
assert c["status"] == "PartRefunded" and c["refunded"] == half, c
assert any(r["chargeId"] == c["id"] and r["status"] == "Processed" for r in call("GET", f"{P}/refunds"))
call("POST", f"/orders/{o['id']}/refunds", {"id": U(), "lines": None, "amount": r2(total - half + 1), "method": "MobileMoney", "reason": "x", "reference": None,
    "restockItems": False, "gatewayChargeId": c["id"]}, expect=400)
wait(lambda: any(e["sourceType"] == "Refund" and e["status"] == "Signed" for e in call("GET", f"{P}/einvoices")), "the refund signed for GRA")
assert json.loads(call("GET", f"{P}/einvoices/{next(e for e in call('GET', f'{P}/einvoices') if e['sourceType'] == 'Refund')['id']}")["requestJson"])["flag"] == "REFUND"
print("refund through the gateway and GRA signing ok")

# ---------- guests pay their deposit on the booking site ----------
site = call("GET", "/portal/site")
BR = site["branchCode"]
std = next(t for t in call("GET", f"{F}/room-types") if t["code"] == "STD")
rack = next(x for x in call("GET", f"{F}/rate-plans") if x["code"] == "RACK")
def book(name, arrival):
    return pub("POST", "/bookings", {"branch": BR, "arrival": iso(arrival), "departure": iso(arrival + datetime.timedelta(days=2)),
        "rooms": [{"roomTypeId": std["id"], "ratePlanId": rack["id"], "adults": 2, "children": 0, "quantity": 1}],
        "guest": {"fullName": name, "phone": "024 411 1999", "email": None, "nationality": "Ghanaian"}, "specialRequests": None, "eta": None, "acceptTerms": True})

b1 = book("Abena Pay-Smoke", day(30))
v1 = pub("GET", f"/bookings/{b1['token']}")
due = v1["booking"]["depositRequired"]
assert v1["state"] == "Held" and v1["pay"] == {"amountDue": due, "mobileMoney": True, "card": True, "networks": ["MTN", "Telecel", "AT"]}, v1["pay"]
g = pub("POST", f"/bookings/{b1['token']}/pay", {"channel": "MobileMoney", "phone": "0244111999", "network": "MTN", "email": None})
assert g["status"] == "Pending" and g["needsOtp"] and g["amount"] == due, g
assert pub("POST", f"/bookings/{b1['token']}/pay/{g['id']}/otp", {"otp": "000000"})["needsOtp"]
assert not pub("POST", f"/bookings/{b1['token']}/pay/{g['id']}/otp", {"otp": "123456"})["needsOtp"]
pub("GET", f"/bookings/{b1['token']}/pay/{c['id']}", expect=404)                     # another bill's payment is not visible here
g = pub("GET", f"/bookings/{b1['token']}/pay/{g['id']}")
assert g["status"] == "Succeeded", g
v1 = wait(lambda: (x := pub("GET", f"/bookings/{b1['token']}")) and x["state"] == "Confirmed" and x, "the booking to confirm from the gateway deposit")
assert v1["booking"]["depositPaid"] == due and v1["pay"] is None, v1["booking"]
res = call("GET", f"{F}/reservations/{v1['booking']['reservationId']}")
assert res["status"] == "Confirmed" and any(d["gatewayChargeId"] == g["id"] and d["amount"] == due and "Paid online" in d["note"] for d in res["deposits"]), res["deposits"]
pub("POST", f"/bookings/{b1['token']}/pay", {"channel": "MobileMoney", "phone": "0244111222", "network": "MTN", "email": None}, expect=409)   # nothing due now

# The card page: the simulator's page on this server, then back to the booking.
b2 = book("Kojo Card-Smoke", day(33))
link = pub("POST", f"/bookings/{b2['token']}/pay", {"channel": "Link", "phone": None, "network": None, "email": "kojo@example.com"})
assert link["status"] == "Pending" and link["checkoutUrl"].startswith(ROOT + "/api/public/payments/simulated/pay?reference="), link
status, ctype, html = call("GET", link["checkoutUrl"].replace(API, ""), token="-", raw=True)
assert status == 200 and "text/html" in ctype and "Simulated payment" in html, (status, ctype)
qs = urllib.parse.parse_qs(urllib.parse.urlparse(link["checkoutUrl"]).query)
assert qs["return"] == [f"/book/b/{b2['token']}"], qs
call("POST", "/public/payments/simulated/pay", token="-", raw=True, form={"reference": qs["reference"][0], "return": "https://evil.example/"})   # no open redirect: just a message
assert pub("GET", f"/bookings/{b2['token']}/pay/{link['id']}")["status"] == "Succeeded"
wait(lambda: pub("GET", f"/bookings/{b2['token']}")["state"] == "Confirmed", "the card deposit to confirm the booking")
print("online deposits: mobile money with code, and card page ok")

# ---------- a deposit taken at the desk, and part of it sent back ----------
b3 = book("Yaa Desk-Smoke", day(36))
rid = pub("GET", f"/bookings/{b3['token']}")["booking"]["reservationId"]
r3 = call("GET", f"{F}/reservations/{rid}")
dc = prompt("Deposit", rid, r3["number"], r3["depositRequired"], "0204111222")
assert dc["network"] == "Telecel", dc
dc = charge(dc["id"])
r3 = call("POST", f"{F}/reservations/{rid}/deposits", {"id": U(), "amount": r3["depositRequired"], "method": "MobileMoney", "reference": None, "note": None, "gatewayChargeId": dc["id"]})
assert r3["status"] == "Confirmed" and r3["deposits"][-1]["gatewayChargeId"] == dc["id"] and r3["deposits"][-1]["reference"] == dc["providerReference"], r3["deposits"]
desk = user("payreception", "Receptionist")   # takes deposits, but may not record mobile money by hand while the gateway is required
call("POST", f"{F}/reservations/{rid}/deposits", {"id": U(), "amount": 50, "method": "MobileMoney", "reference": "MP-HAND", "note": None}, expect=403, token=desk)
r3 = call("POST", f"{F}/reservations/{rid}/refunds", {"id": U(), "amount": 20, "method": "MobileMoney", "reason": "Rate corrected", "reference": None, "gatewayChargeId": dc["id"]})
assert r3["deposits"][-1]["amount"] == -20 and r3["deposits"][-1]["gatewayChargeId"] == dc["id"], r3["deposits"]
assert charge(dc["id"])["refunded"] == 20
print("desk deposit through the gateway ok")

# ---------- money paid but never recorded: listed, and sent back from Payments ----------
o3 = open_bill()
lost = prompt("Order", o3["id"], o3["number"], o3["total"], "0274111222")
assert charge(lost["id"])["status"] == "Succeeded"
assert any(x["id"] == lost["id"] for x in call("GET", f"{P}/charges?status=Unapplied"))
assert call("GET", f"{P}/overview")["unapplied"] >= 1
back = call("POST", f"{P}/charges/{lost['id']}/refund", {"amount": o3["total"], "reason": "Paid in cash instead", "refundId": None})
assert back["status"] == "Processed", back
assert charge(lost["id"])["status"] == "Refunded"
call("POST", f"{P}/charges/{c['id']}/refund", {"amount": 1, "reason": "x", "refundId": None}, expect=400)    # recorded on a bill: refund it from the bill

# Callbacks never mark anything paid on their own; they trigger a check and are logged.
slow = prompt("Order", o3["id"], o3["number"], o3["total"], "0244111111")
call("POST", "/public/payments/simulated", {"reference": slow["providerReference"][4:]}, token="-")
call("POST", "/public/payments/paystack", {"event": "charge.success", "data": {"reference": slow["providerReference"][4:]}}, token="-")
assert charge(slow["id"])["status"] == "Pending"
log = call("GET", f"{P}/callbacks")
assert any(x["provider"] == "Simulated" and "Pending → Pending" in x["outcome"] for x in log) and any(x["provider"] == "Paystack" and x["outcome"] == "no matching payment" for x in log), log[:3]

# ---------- an event deposit through the gateway, and part of it sent back ----------
E = "/events"
halls = call("GET", f"{E}/venues")
est = datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0) + datetime.timedelta(days=90)
eid = U()
ev = call("PUT", f"{E}/{eid}", {"id": eid, "title": "Gateway smoke dinner", "kind": "Conference", "clientName": "Efua Gateway", "clientPhone": "0244111222", "clientEmail": None,
    "clientCompany": "Smoke Ltd", "clientTin": None, "guests": 40, "startAt": est.isoformat(), "endAt": (est + datetime.timedelta(hours=4)).isoformat(), "notes": None, "packageId": None,
    "discount": 0, "venues": [{"venueId": h["id"], "startAt": est.isoformat(), "endAt": (est + datetime.timedelta(hours=4)).isoformat(), "layout": None} for h in halls[:1]],
    "lines": [{"category": "Catering", "description": "Buffet", "qty": 1, "unitPrice": 150, "perGuest": True}], "staff": [], "instalments": None})
ec = prompt("Event", eid, ev["summary"]["number"], 500, "0554111222")
assert charge(ec["id"])["status"] == "Succeeded"
ZERO = "00000000-0000-0000-0000-000000000000"
call("POST", f"{E}/{eid}/payments", {"id": U(), "amount": 400, "accountId": ZERO, "date": None, "reference": None, "gatewayChargeId": ec["id"]}, expect=400)   # another amount
ev = call("POST", f"{E}/{eid}/payments", {"id": U(), "amount": 500, "accountId": ZERO, "date": None, "reference": None, "gatewayChargeId": ec["id"]})
pay = next(x for x in ev["payments"] if x["gatewayChargeId"] == ec["id"])
assert pay["amount"] == 500 and pay["kind"] == "Deposit" and pay["reference"] == ec["providerReference"], pay
ev = call("POST", f"{E}/{eid}/payments", {"id": U(), "amount": -100, "accountId": ZERO, "date": None, "reference": None, "gatewayChargeId": ec["id"]})
assert any(x["amount"] == -100 and x["gatewayChargeId"] == ec["id"] and x["reference"].startswith("SIMR-") for x in ev["payments"]), ev["payments"]
assert charge(ec["id"])["refunded"] == 100
dj = call("GET", f"{A}/journals?source=EventPayment&search={ec['providerReference']}&pageSize=5")["items"]
dl = call("GET", f"{A}/journals/{dj[0]['id']}")["lines"]
assert any(l["accountCode"] == "1050" and l["debit"] == 500 for l in dl), dl
print("event deposit through the gateway ok")

# ---------- a payment reversed after the bill closed: the sales journal is taken back and posted again ----------
o4 = open_bill()
o4 = call("POST", f"/orders/{o4['id']}/pay", {"payments": [{"id": U(), "method": "Card", "amount": o4["total"], "reference": "POS-SMOKE-1"}]})
assert o4["status"] == "Closed"
sales_for = lambda: call("GET", f"{A}/journals?source=Sales&search={o4['number']}&pageSize=10")["items"]
first = wait(lambda: sales_for(), "the first sales journal")[0]
o4 = call("POST", f"/payments/{o4['payments'][0]['id']}/reverse", {"reason": "Wrong card machine"})
assert o4["status"] == "Open", o4["status"]
wait(lambda: any(j["status"] == "Reversed" for j in sales_for()), "the sales journal to be taken back")
rev = call("GET", f"{A}/journals?source=Reversal&search={first['number']}&pageSize=5")["items"]
assert len(rev) == 1, rev
o4 = call("POST", f"/orders/{o4['id']}/pay", {"payments": [{"id": U(), "method": "Card", "amount": o4["total"], "reference": "POS-SMOKE-2"}]})
assert o4["status"] == "Closed"
again = wait(lambda: [j for j in sales_for() if j["status"] == "Posted"], "the sales journal posted again")
assert len(again) == 1 and len(sales_for()) == 2, sales_for()
print("reversal after close re-posted the sale")

# ---------- the payout reaches the bank ----------
prev = call("GET", f"{P}/settlements/preview?upTo={iso(today)}")
assert prev["provider"] == "Simulated" and prev["count"] >= 4 and prev["gross"] > 0 and prev["fees"] > 0, prev
assert all(x["id"] != lost["id"] for x in prev["charges"]), "money never recorded is not paid out against the clearing account"
bank = next(a for a in call("GET", f"{A}/accounts") if a["code"] == "1020")
received = r2(prev["net"] - 1)
s = call("POST", f"{P}/settlements", {"branchId": None, "provider": None, "date": iso(today), "upTo": iso(today), "bankAccountId": bank["id"], "netReceived": received,
    "reference": "GCB-SMOKE", "chargeIds": None})
assert s["net"] == received and s["fees"] == r2(prev["gross"] - received) and s["charges"] == prev["count"] and s["journalId"], s
j = call("GET", f"{A}/journals/{s['journalId']}")
lines = {(l["accountCode"], "dr" if l["debit"] else "cr"): l["debit"] or l["credit"] for l in j["lines"]}
assert lines[("1020", "dr")] == received and lines[("6170", "dr")] == s["fees"] and lines[("1050", "cr")] == prev["gross"], lines
assert call("GET", f"{P}/settlements/preview?upTo={iso(today)}")["count"] == 0
call("POST", f"{P}/settlements", {"branchId": None, "provider": None, "date": iso(today), "upTo": iso(today), "bankAccountId": bank["id"], "netReceived": None,
    "reference": None, "chargeIds": None}, expect=400)

# The bill paid through the gateway was posted to the gateway clearing account.
def gateway_sale():
    js = call("GET", f"{A}/journals?source=Sales&pageSize=200")["items"]
    for x in js:
        d = call("GET", f"{A}/journals/{x['id']}")
        if any(l["accountCode"] == "1050" and l["debit"] > 0 for l in d["lines"]): return d
wait(gateway_sale, "the sales journal debiting the gateway clearing account")
tb = call("GET", f"{A}/reports/trial-balance")
assert round(tb["totalDebit"], 2) == round(tb["totalCredit"], 2), tb

ov = call("GET", f"{P}/overview")
assert ov["provider"] == "Simulated" and ov["evatMode"] == "simulate" and ov["paidToday"] >= 5 and ov["invoicesSignedToday"] >= 2, ov
call("PUT", "/settings", {"branchId": None, "values": {"payments.require_gateway_momo": "false"}})
print("payments smoke test passed")

import os, runpy
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-portals.py"), run_name="__main__")
