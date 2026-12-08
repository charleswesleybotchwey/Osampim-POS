"""CI smoke test for vendors and tenants (Sprint 3.4): a concessionaire with its own outlet and login, confinement of the vendor user to that
outlet (sales, products, stock locations, reports), vendor sales held in "vendor sales" instead of hotel revenue, contract with a revenue
share, meter readings, a one-off charge, the monthly statement (prepare, issue, journal) and settlement, the vendor portal and performance."""
import base64
import json, sys, time, uuid, datetime, urllib.request, urllib.error

API = "http://localhost:5000/api"
TOKEN = sys.argv[1]
U = lambda: str(uuid.uuid4())
today = datetime.date.today()
iso = lambda d: d.isoformat()

def call(method, path, body=None, expect=None, token=None, headers=None):
    h = {"Authorization": f"Bearer {token or TOKEN}", "Content-Type": "application/json"}
    h.update(headers or {})
    req = urllib.request.Request(API + path, method=method, data=None if body is None else json.dumps(body).encode(), headers=h)
    try:
        with urllib.request.urlopen(req) as r:
            text = r.read().decode()
            return json.loads(text) if text else None
    except urllib.error.HTTPError as e:
        text = e.read().decode()
        if expect == e.code:
            print(f"{method} {path} -> {e.code} as expected: {text[:180]}")
            return None
        print(f"{method} {path} -> {e.code}: {text}")
        raise

def user(name, role):
    u = f"smoke.{name}" + U()[:6]
    call("POST", "/users", {"username": u, "fullName": f"Smoke {name.title()}", "password": "Smoke@12345", "pin": None, "email": None, "phone": None, "branchId": None,
                            "allowedOutletIds": None, "roles": [role], "mustChangePassword": False})
    me = call("POST", "/auth/login", {"username": u, "password": "Smoke@12345"}, token="-")
    return me["accessToken"], me["user"]["id"]

V = "/vendors"
branch = call("GET", "/branches")[0]
outlet = call("POST", "/outlets", {"branchId": branch["id"], "code": "SALON", "name": "Glow Salon", "type": "Vendor", "isActive": True})
hotel_outlet = next(o for o in call("GET", "/outlets") if o["type"] == "Restaurant")
vend_token, vend_uid = user("salon", "Vendor")

vendor = call("POST", V, {"code": "GLOW", "name": "Glow Salon Ltd", "businessType": "Hair and beauty", "contactName": "Akosua Mensah", "phone": "0244000111",
                          "email": None, "tin": "C0001234567", "bankName": "GCB", "bankAccount": "1021130000001", "momoNumber": None, "isActive": True, "notes": None,
                          "outletIds": [outlet["id"]], "userIds": [vend_uid]})
assert [o["id"] for o in vendor["outlets"]] == [outlet["id"]] and vendor["users"][0]["id"] == vend_uid, vendor
call("POST", V, {"code": "OTHER", "name": "Other", "businessType": "Shop", "contactName": None, "phone": None, "email": None, "tin": None, "bankName": None,
                 "bankAccount": None, "momoNumber": None, "isActive": True, "notes": None, "outletIds": [outlet["id"]], "userIds": []}, expect=409)

start = today - datetime.timedelta(days=40)
contract = call("POST", f"{V}/{vendor['id']}/contracts", {"startDate": iso(start), "endDate": None, "rent": 0, "rentPeriod": "Monthly", "revenueSharePercent": 10,
                                                        "minimumMonthlyCommission": 0, "commissionOnNetSales": False, "securityDeposit": 2000, "notes": "Salon concession"})
assert contract["number"].startswith("VC") and contract["currentlyActive"], contract
call("POST", f"{V}/{vendor['id']}/contracts", {"startDate": iso(today), "endDate": None, "rent": 500, "rentPeriod": "Monthly", "revenueSharePercent": 0,
                                              "minimumMonthlyCommission": 0, "commissionOnNetSales": True, "securityDeposit": 0, "notes": None}, expect=409)
doc = call("POST", f"{V}/{vendor['id']}/documents", {"id": U(), "name": "contract.txt", "kind": "Signed contract", "contentType": "text/plain",
                                                   "data": "U2lnbmVkIGNvbmNlc3Npb24gYWdyZWVtZW50", "expiresOn": None})
assert doc["size"] == len(base64.b64decode("U2lnbmVkIGNvbmNlc3Npb24gYWdyZWVtZW50")), doc

# The vendor sells its own product, in its own outlet only
cat = call("GET", "/catalogue/categories")[0]
def product(sku, name, price, outlets, token=None, expect=None):
    return call("POST", "/catalogue/products", {"sku": sku, "name": name, "shortName": None, "kind": "Service", "categoryId": cat["id"], "description": None, "imageUrl": None,
        "station": None, "trackStock": False, "taxExempt": True, "isActive": True, "isSoldOut": False, "sortOrder": 0, "barcodes": None, "outletIds": outlets,
        "prices": [{"id": None, "level": "Regular", "outletId": None, "amount": price}], "modifierGroupIds": None}, token=token, expect=expect)
product("SAL-HOTEL", "Hotel item", 10, [], token=vend_token, expect=403)
product("SAL-OTHER", "Elsewhere", 10, [hotel_outlet["id"]], token=vend_token, expect=403)
braids = product("SAL-BRAID", "Braiding", 7500, [outlet["id"]], token=vend_token)
snap = call("GET", f"/catalogue/snapshot?outletId={outlet['id']}", token=vend_token)
assert [p["sku"] for p in snap["products"]] == ["SAL-BRAID"], [p["sku"] for p in snap["products"]]
hotel_any = next(p for p in call("GET", "/catalogue/products?pageSize=100")["items"] if not p["outletIds"])
call("PUT", f"/catalogue/products/{hotel_any['id']}", dict(hotel_any, outletIds=[outlet["id"]], modifierGroupIds=None, prices=[]), token=vend_token, expect=403)

def sell(qty, offline_at):
    oid = U()
    o = call("PUT", f"/orders/{oid}", {"outletId": outlet["id"], "type": "Takeaway", "priceLevel": "Regular", "covers": 1, "discountType": "None", "discountValue": 0,
                                      "customerName": "Walk-in", "lines": [{"id": U(), "productId": braids["id"], "qty": qty}]}, token=vend_token, headers={"X-Offline-At": offline_at})
    o = call("POST", f"/orders/{oid}/pay", {"payments": [{"id": U(), "method": "Card", "amount": o["total"], "reference": "POS-SALON"}]}, token=vend_token, headers={"X-Offline-At": offline_at})
    assert o["status"] == "Closed", o
    return o
# Two bills yesterday (replayed as captured offline) → GH₵15,000 for the period (the SRS example)
yday = (datetime.datetime.now(datetime.timezone.utc) - datetime.timedelta(hours=30)).isoformat()
o1 = sell(1, yday); o2 = sell(1, yday)
assert o1["total"] + o2["total"] == 15000, (o1["total"], o2["total"])
call("PUT", f"/orders/{U()}", {"outletId": hotel_outlet["id"], "type": "Takeaway", "priceLevel": "Regular", "covers": 1, "discountType": "None", "discountValue": 0,
                               "customerName": "x", "lines": [{"id": U(), "productId": braids["id"], "qty": 1}]}, token=vend_token, expect=403)
mine = call("GET", "/orders?pageSize=200", token=vend_token)
assert mine["totalCount"] == 2 and all(x["outletId"] == outlet["id"] for x in mine["items"]), mine["totalCount"]
hotel_bill = call("GET", "/orders?pageSize=1")["items"][0]
if hotel_bill["outletId"] != outlet["id"]:
    call("GET", f"/orders/{hotel_bill['id']}", token=vend_token, expect=404)
locs = call("GET", "/inventory/locations", token=vend_token)
assert all(l["outletId"] == outlet["id"] for l in locs), locs

# Sales in a vendor outlet are held for the vendor, not booked as hotel revenue
for _ in range(30):
    call("POST", "/accounting/auto-post")
    tb = call("GET", "/accounting/reports/trial-balance")
    row = next((r for r in tb["rows"] if r["code"] == "2610"), None)
    if row and round(row["credit"] - row["debit"], 2) >= 15000: break
    time.sleep(1)
assert row and round(row["credit"] - row["debit"], 2) == 15000, row
print("vendor sales held:", row["credit"] - row["debit"])

# Utilities and a charge
meter = call("POST", f"{V}/meters", {"vendorId": vendor["id"], "kind": "Electricity", "serial": "ECG-SALON-1", "unit": None, "rate": 1.5, "fixedCharge": 0, "initialReading": 1200, "isActive": True})
call("POST", f"{V}/readings", {"id": U(), "meterId": meter["id"], "date": iso(today - datetime.timedelta(days=2)), "reading": 1100, "rollover": None, "note": None}, expect=400)
rd = call("POST", f"{V}/readings", {"id": U(), "meterId": meter["id"], "date": iso(today - datetime.timedelta(days=2)), "reading": 1400, "rollover": None, "note": "Month end"})
assert rd["units"] == 200 and rd["amount"] == 300, rd
ch = call("POST", f"{V}/charges", {"id": U(), "vendorId": vendor["id"], "date": iso(today - datetime.timedelta(days=3)), "description": "Marketing levy", "amount": 200})

# Statement: 15,000 − 10% commission − 300 power − 200 levy = 13,000 due to the vendor
pfrom, pto = today - datetime.timedelta(days=5), today - datetime.timedelta(days=1)
st = call("POST", f"{V}/statements", {"vendorId": vendor["id"], "periodFrom": iso(pfrom), "periodTo": iso(pto)})
assert st["status"] == "Draft" and st["sales"] == 15000 and st["commission"] == 1500 and st["utilities"] == 300 and st["otherCharges"] == 200 and st["net"] == 13000, st
again = call("POST", f"{V}/statements", {"vendorId": vendor["id"], "periodFrom": iso(pfrom), "periodTo": iso(pto)})
assert again["id"] == st["id"], "re-preparing recalculates the same draft"
call("POST", f"{V}/statements", {"vendorId": vendor["id"], "periodFrom": iso(today - datetime.timedelta(days=2)), "periodTo": iso(today)})  # a draft running to today …
cur = next(s for s in call("GET", f"{V}/statements?vendorId={vendor['id']}&status=Draft") if s["periodTo"] == iso(today))
call("POST", f"{V}/statements/{cur['id']}/issue", expect=409)                                                                          # … cannot be issued yet
call("DELETE", f"{V}/statements/{cur['id']}")
st = call("POST", f"{V}/statements/{st['id']}/issue")
assert st["status"] == "Issued" and st["outstanding"] == 13000, st
assert call("GET", f"{V}/readings?vendorId={vendor['id']}")[0]["billed"], "the reading is now on the statement"
call("DELETE", f"{V}/charges/{ch['id']}", expect=409)
call("POST", f"{V}/statements", {"vendorId": vendor["id"], "periodFrom": iso(pto), "periodTo": iso(pto)}, expect=409)
tb = call("GET", "/accounting/reports/trial-balance")
bal = lambda c: next((round(r["credit"] - r["debit"], 2) for r in tb["rows"] if r["code"] == c), 0)
assert bal("2610") == 0 and bal("2620") == 13000 and bal("4220") == 1500 and bal("4240") == 300 and bal("4250") == 200, [(c, bal(c)) for c in ("2610", "2620", "4220", "4240", "4250")]

# Settle: pay the vendor by bank in two parts
bank = next(a for a in call("GET", f"{V}/accounts") if a["code"] == "1020")["id"]
call("POST", f"{V}/statements/{st['id']}/settle", {"id": U(), "amount": 14000, "accountId": bank, "date": None, "reference": None}, expect=400)
sid = U()
st = call("POST", f"{V}/statements/{st['id']}/settle", {"id": sid, "amount": 10000, "accountId": bank, "date": None, "reference": "GCB-TRF-V1"})
st = call("POST", f"{V}/statements/{st['id']}/settle", {"id": sid, "amount": 10000, "accountId": bank, "date": None, "reference": "GCB-TRF-V1"})
assert st["settled"] == 10000 and st["status"] == "Issued", st
st = call("POST", f"{V}/statements/{st['id']}/settle", {"id": U(), "amount": 3000, "accountId": bank, "date": None, "reference": "GCB-TRF-V2"})
assert st["status"] == "Settled" and len(st["settlements"]) == 2, st
tb = call("GET", "/accounting/reports/trial-balance")
assert round(tb["totalDebit"], 2) == round(tb["totalCredit"], 2)
assert next((round(r["credit"] - r["debit"], 2) for r in tb["rows"] if r["code"] == "2620"), 0) == 0

# The vendor's portal and the hotel's performance view
call("GET", f"{V}/statements", token=vend_token, expect=403)
portal = call("GET", f"{V}/portal?from={iso(pfrom)}&to={iso(today)}", token=vend_token)
assert portal["vendor"]["id"] == vendor["id"] and sum(d["sales"] for d in portal["sales"]) == 15000 and portal["statements"][0]["status"] == "Settled", portal["statements"]
call("GET", f"{V}/portal", expect=404)
perf = call("GET", f"{V}/performance?from={iso(pfrom)}&to={iso(pto)}")
glow = next(p for p in perf if p["vendorId"] == vendor["id"])
assert glow["sales"] == 15000 and glow["bills"] == 2 and glow["hotelIncome"] == 2000, glow
print("vendors smoke test passed")

import os, runpy
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-maintenance-events.py"), run_name="__main__")
