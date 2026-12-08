"""CI smoke test for the accounting core (Sprint 3.1): seeded chart and posting map, automatic journals from the sales, refunds, stock and
front-office activity of the earlier smoke tests, trial balance, manual journal draft/post/reverse, period locking, suppliers and bills with
payments and void, AP ageing, petty cash top-up and voucher approval by someone else, bank statement import, auto-match, posting a bank
charge and reconciling."""
import json, sys, time, uuid, datetime, urllib.request, urllib.error

API = "http://localhost:5000/api"
TOKEN = sys.argv[1]
U = lambda: str(uuid.uuid4())
today = datetime.date.today()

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
            print(f"{method} {path} -> {e.code} as expected: {text[:180]}")
            return None
        print(f"{method} {path} -> {e.code}: {text}")
        raise

A = "/accounting"
accounts = call("GET", f"{A}/accounts")
assert len(accounts) >= 50, "chart of accounts was not seeded"
code = {a["code"]: a for a in accounts}
maps = {m["key"]: m for m in call("GET", f"{A}/mappings")}
assert maps["pay.Cash"]["accountId"] == code["1010"]["id"] and maps["suspense"]["accountId"], maps["pay.Cash"]

# Automatic journals: sales come through the outbox; stock and front office through the poster.
for _ in range(30):
    sales = call("GET", f"{A}/journals?source=Sales&pageSize=200")
    if sales["total"] > 0: break
    time.sleep(1)
assert sales["total"] > 0, "no sales journals were posted"
# A goods receipt into the main store gives the stock poster something to journal (Dr inventory / Cr goods received not invoiced).
store = next(l for l in call("GET", "/inventory/locations") if l["kind"] == "MainStore")
item = call("POST", "/inventory/items", {"sku": "ACC-RICE", "name": "Rice 50kg (accounts test)", "group": "Dry store", "baseUnit": "bag",
                                         "costing": "Average", "trackBatches": False, "trackExpiry": False, "productId": None, "barcode": None,
                                         "lastCost": 600, "isActive": True, "units": None, "reorderLevels": None})
call("POST", "/inventory/receipts", {"id": U(), "locationId": store["id"], "supplier": "Makola Wholesale", "reference": "INV-ACC-1", "notes": None,
                                     "lines": [{"itemId": item["id"], "qty": 4, "unit": None, "unitCost": 600, "lot": None, "expiry": None}]})
time.sleep(1)
run = call("POST", f"{A}/auto-post")
print("auto-post:", run)
fo = call("GET", f"{A}/journals?source=FrontOffice")
call("POST", f"{A}/auto-post")
assert call("GET", f"{A}/journals?source=FrontOffice")["total"] == fo["total"], "an audited day must be posted once"
stock = call("GET", f"{A}/journals?source=Stock")
print("journals: sales", sales["total"], "front office", fo["total"], "stock", stock["total"])
assert fo["total"] >= 1, "night audit did not produce a front-office journal"
assert stock["total"] >= 1, "stock movements did not produce a journal"
for j in sales["items"][:5] + fo["items"][:2] + stock["items"][:2]:
    d = call("GET", f"{A}/journals/{j['id']}")
    dr = round(sum(l["debit"] for l in d["lines"]), 2); cr = round(sum(l["credit"] for l in d["lines"]), 2)
    assert dr == cr and dr > 0, (d["number"], dr, cr)
refunds = call("GET", f"{A}/journals?source=Refund")
print("refund journals", refunds["total"])

tb = call("GET", f"{A}/reports/trial-balance")
assert round(tb["totalDebit"], 2) == round(tb["totalCredit"], 2), tb
assert any(r["code"] == "1110" for r in tb["rows"]) or any(r["code"].startswith("4") for r in tb["rows"]), "trial balance has no activity"
print("trial balance", tb["totalDebit"], "=", tb["totalCredit"])

# Manual journal: unbalanced refused; draft → post → reverse
office, cash, bank = code["6100"]["id"], code["1010"]["id"], code["1020"]["id"]
call("POST", f"{A}/journals", {"date": today.isoformat(), "description": "bad", "reference": None, "lines": [
    {"accountId": office, "debit": 50, "credit": 0, "description": None}, {"accountId": cash, "debit": 0, "credit": 40, "description": None}]}, expect=400)
call("POST", f"{A}/journals", {"date": today.isoformat(), "description": "heading", "reference": None, "lines": [
    {"accountId": code["6000"]["id"], "debit": 50, "credit": 0, "description": None}, {"accountId": cash, "debit": 0, "credit": 50, "description": None}]}, expect=400)
j = call("POST", f"{A}/journals", {"date": today.isoformat(), "description": "Stationery from Makola", "reference": "RCPT-77", "lines": [
    {"accountId": office, "debit": 50, "credit": 0, "description": "Paper"}, {"accountId": cash, "debit": 0, "credit": 50, "description": None}]})
assert j["status"] == "Draft"
j = call("POST", f"{A}/journals/{j['id']}/post")
assert j["status"] == "Posted"
call("DELETE", f"{A}/journals/{j['id']}", expect=409)
r = call("POST", f"{A}/journals/{j['id']}/reverse", {"date": None, "reason": "Duplicate entry"})
assert r["reversalOfId"] == j["id"] and r["lines"][0]["credit"] == 50
assert call("GET", f"{A}/journals/{j['id']}")["status"] == "Reversed"
call("POST", f"{A}/journals/{j['id']}/reverse", {"date": None, "reason": "again"}, expect=409)
print("manual journal", j["number"], "posted and reversed by", r["number"])

# Period lock: a month ahead is locked, a journal into it is refused, then reopened with a reason
nxt = (today.replace(day=1) + datetime.timedelta(days=32)).replace(day=1)
call("PUT", f"{A}/periods/{nxt.year}/{nxt.month}", {"locked": True, "note": "Smoke"})
call("POST", f"{A}/journals", {"date": nxt.isoformat(), "description": "Into locked", "reference": None, "lines": [
    {"accountId": office, "debit": 5, "credit": 0, "description": None}, {"accountId": cash, "debit": 0, "credit": 5, "description": None}]}, expect=409)
call("PUT", f"{A}/periods/{nxt.year}/{nxt.month}", {"locked": False, "note": None}, expect=400)
p = call("PUT", f"{A}/periods/{nxt.year}/{nxt.month}", {"locked": False, "note": "Smoke reopen"})
assert p["status"] == "Open"

# Payables: supplier, bill, part payments from the bank, AP ageing, void
sup = call("POST", f"{A}/suppliers", {"code": "ECG" + U()[:4], "name": "Electricity Company of Ghana", "tin": None, "contactName": None, "phone": None, "email": None, "address": None,
                                      "momoNumber": None, "bankDetails": None, "paymentTermsDays": 14, "defaultExpenseAccountId": code["6020"]["id"]})
bill_id = U()
bill = call("POST", f"{A}/bills", {"id": bill_id, "supplierId": sup["id"], "supplierRef": "ECG-INV-1001", "billDate": today.isoformat(), "dueDate": None, "notes": None,
                                   "lines": [{"accountId": code["6020"]["id"], "description": "November prepaid top-up", "amount": 1000, "taxAmount": 0}]})
assert bill["total"] == 1000 and bill["journalId"], bill
call("POST", f"{A}/bills", {"id": U(), "supplierId": sup["id"], "supplierRef": "ECG-INV-1001", "billDate": today.isoformat(), "lines": [{"accountId": code["6020"]["id"], "description": "x", "amount": 1, "taxAmount": 0}]}, expect=409)
pid = U()
bill = call("POST", f"{A}/bills/{bill_id}/pay", {"id": pid, "date": None, "amount": 600, "paidFromAccountId": bank, "reference": "GCB-TRF-1"})
assert bill["status"] == "PartPaid" and bill["balance"] == 400
again = call("POST", f"{A}/bills/{bill_id}/pay", {"id": pid, "date": None, "amount": 600, "paidFromAccountId": bank, "reference": "GCB-TRF-1"})
assert again["amountPaid"] == 600, "paying twice with the same id must not double"
call("POST", f"{A}/bills/{bill_id}/pay", {"id": U(), "amount": 500, "paidFromAccountId": bank}, expect=400)
call("POST", f"{A}/bills/{bill_id}/pay", {"id": U(), "amount": 100, "paidFromAccountId": code["6100"]["id"]}, expect=400)
ap = call("GET", f"{A}/reports/payables")
assert any(r["partyId"] == sup["id"] and r["total"] == 400 for r in ap), ap
bill = call("POST", f"{A}/bills/{bill_id}/pay", {"id": U(), "amount": 400, "paidFromAccountId": code["1030"]["id"], "reference": "MoMo 0244"})
assert bill["status"] == "Paid"
call("POST", f"{A}/bills/{bill_id}/void", {"reason": "x"}, expect=409)
b2 = call("POST", f"{A}/bills", {"id": U(), "supplierId": sup["id"], "supplierRef": "ECG-INV-1002", "billDate": today.isoformat(), "notes": None,
                                 "lines": [{"accountId": code["6020"]["id"], "description": "Wrong bill", "amount": 230, "taxAmount": 30}]})
b2 = call("POST", f"{A}/bills/{b2['id']}/void", {"reason": "Entered against the wrong supplier"})
assert b2["status"] == "Void"
assert call("GET", f"{A}/journals?source=BillVoid")["total"] >= 1
print("payables: bill", bill["number"], "paid; second bill voided")

# Petty cash: top-up from the bank, voucher, self-approval refused, approved by a manager
fund = code["1015"]["id"]
f = call("POST", f"{A}/petty-cash/top-ups", {"id": U(), "fundAccountId": fund, "fromAccountId": bank, "amount": 500, "date": None, "reference": "CHQ 000123"})
assert f["balance"] >= 500
v = call("POST", f"{A}/petty-cash/vouchers", {"id": U(), "fundAccountId": fund, "date": None, "payee": "Kofi (driver)", "description": "Fuel for airport pickup",
                                               "expenseAccountId": code["6130"]["id"], "amount": 120, "receiptRef": "Shell 4411"})
assert v["status"] == "Pending"
call("POST", f"{A}/petty-cash/vouchers/{v['id']}/decide", {"approve": True, "reason": None}, expect=403)
uname = "smoke.gm" + U()[:6]
call("POST", "/users", {"username": uname, "fullName": "Smoke Manager", "password": "Smoke@12345", "pin": None, "email": None, "phone": None, "branchId": None,
                        "allowedOutletIds": None, "roles": ["General Manager"], "mustChangePassword": False})
gm = call("POST", "/auth/login", {"username": uname, "password": "Smoke@12345"}, token="-")["accessToken"]
v = call("POST", f"{A}/petty-cash/vouchers/{v['id']}/decide", {"approve": True, "reason": None}, token=gm)
assert v["status"] == "Approved" and v["journalId"]
big = call("POST", f"{A}/petty-cash/vouchers", {"id": U(), "fundAccountId": fund, "payee": "X", "description": "Too much", "expenseAccountId": code["6130"]["id"], "amount": 100000})
call("POST", f"{A}/petty-cash/vouchers/{big['id']}/decide", {"approve": True, "reason": None}, expect=409, token=gm)
call("POST", f"{A}/petty-cash/vouchers/{big['id']}/decide", {"approve": False, "reason": "Use a supplier bill"}, token=gm)
funds = call("GET", f"{A}/petty-cash/funds")
assert next(x for x in funds if x["accountId"] == fund)["balance"] == f["balance"] - 120
print("petty cash: voucher", v["number"], "approved; fund", f["balance"] - 120)

# Bank reconciliation on the current account
ws = call("GET", f"{A}/bank/{bank}")
lines = [{"date": today.isoformat(), "description": "TRF TO ECG", "reference": "GCB-TRF-1", "amount": -600},
         {"date": today.isoformat(), "description": "SMS ALERT AND LEDGER FEES", "reference": None, "amount": -15}]
assert call("POST", f"{A}/bank/{bank}/statement", {"lines": lines})["added"] == 2
assert call("POST", f"{A}/bank/{bank}/statement", {"lines": lines})["added"] == 0, "re-importing the same statement must skip its lines"
m = call("POST", f"{A}/bank/{bank}/auto-match")
assert m["matched"] >= 1, m
ws = call("GET", f"{A}/bank/{bank}")
fee = next(s for s in ws["statement"] if s["amount"] == -15)
call("POST", f"{A}/bank/{bank}/reconcile", {"statementDate": today.isoformat(), "statementBalance": -615}, expect=409)   # fee not matched yet
ws = call("POST", f"{A}/bank/{bank}/lines/{fee['id']}/post", {"counterAccountId": code["6070"]["id"], "description": "Bank fees"})
assert all(s["matched"] for s in ws["statement"])
call("POST", f"{A}/bank/{bank}/reconcile", {"statementDate": today.isoformat(), "statementBalance": -600}, expect=409)
rec = call("POST", f"{A}/bank/{bank}/reconcile", {"statementDate": today.isoformat(), "statementBalance": -615})
print("bank reconciled:", rec)
call("POST", f"{A}/bank/{bank}/reconcile", {"statementDate": today.isoformat(), "statementBalance": -615}, expect=409)

ledger = call("GET", f"{A}/reports/ledger/{code['6020']['id']}?from={today.replace(day=1).isoformat()}&to={today.isoformat()}")
assert ledger["closing"] == ledger["opening"] + 1000, ledger["closing"]
call("GET", f"{A}/reports/receivables")
tb = call("GET", f"{A}/reports/trial-balance")
assert round(tb["totalDebit"], 2) == round(tb["totalCredit"], 2)
print("accounting smoke test passed")

import os, runpy
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-procurement.py"), run_name="__main__")
