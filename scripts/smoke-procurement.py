"""CI smoke test for procurement (Sprint 3.2): suppliers and profiles, department budget, requisition with second-person approval, request for quotation
with three quotes and award, purchase order approval above the limit, the quotation rule, goods received (accepted, rejected, over-delivery refused) into stock
and as a service journal, three-way invoice match (posted within tolerance, held and released outside it), supplier return with a debit note set off against a
bill, payment request approved by someone else, blocked suppliers, price history and the dashboard."""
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

P = "/procurement"
settings = call("GET", f"{P}/settings")
assert "Kitchen" in settings["departments"] and settings["approvalLimit"] == 5000, settings

# A second person for approvals
uname = "smoke.buyer" + U()[:6]
call("POST", "/users", {"username": uname, "fullName": "Smoke Approver", "password": "Smoke@12345", "pin": None, "email": None, "phone": None, "branchId": None,
                        "allowedOutletIds": None, "roles": ["General Manager"], "mustChangePassword": False})
gm = call("POST", "/auth/login", {"username": uname, "password": "Smoke@12345"}, token="-")["accessToken"]

# Suppliers (created in payables through procurement) and stock
def supplier(code, name):
    return call("POST", f"{P}/suppliers", {"code": code + U()[:4], "name": name, "tin": None, "contactName": "Sales desk", "phone": "0302000000", "email": None, "address": "Accra",
                                         "momoNumber": None, "bankDetails": None, "paymentTermsDays": 30, "isActive": True, "notes": None})
makola, kaneshie, tema = supplier("MAK", "Makola Wholesale"), supplier("KAN", "Kaneshie Provisions"), supplier("TEM", "Tema Foods")
accounts = {a["code"]: a for a in call("GET", f"{P}/accounts")}
fuel, bank = accounts["6030"]["id"], accounts["1020"]["id"]
rice = next(i for i in call("GET", f"{P}/items?search=ACC-RICE"))
oil = call("POST", "/inventory/items", {"sku": "PRC-OIL", "name": "Frytol oil 5L", "group": "Dry store", "baseUnit": "gallon", "costing": "Average", "trackBatches": False,
                                        "trackExpiry": False, "productId": None, "barcode": None, "lastCost": 350, "isActive": True, "units": None, "reorderLevels": None})
store = next(l for l in call("GET", "/inventory/locations") if l["kind"] == "MainStore")

# Budget and requisition: self-approval refused, a second person approves; the budget warns
call("POST", f"{P}/budgets", {"department": "Kitchen", "year": today.year, "month": today.month, "amount": 5000, "notes": "Smoke"})
call("POST", f"{P}/budgets", {"department": "Kitchen", "year": today.year, "month": today.month, "amount": 1, "notes": None}, expect=409)
rq = call("POST", f"{P}/requisitions", {"id": U(), "department": "Kitchen", "purpose": "Weekend banquet", "neededBy": None, "deliverToLocationId": store["id"], "lines": [
    {"itemId": rice["id"], "description": "", "unit": None, "qty": 8, "estimatedUnitCost": 600, "accountId": None},
    {"itemId": oil["id"], "description": "", "unit": None, "qty": 2, "estimatedUnitCost": 350, "accountId": None},
    {"itemId": None, "description": "Gas cylinder refill (14.5kg)", "unit": "refill", "qty": 1, "estimatedUnitCost": 200, "accountId": fuel}]})
assert rq["estimatedTotal"] == 5700 and rq["status"] == "Draft", rq
rq = call("POST", f"{P}/requisitions/{rq['id']}/submit")
assert rq["status"] == "Submitted" and rq["budget"]["over"], rq["budget"]
call("POST", f"{P}/requisitions/{rq['id']}/decide", {"approve": True, "note": None}, expect=403)
call("POST", f"{P}/requisitions/{rq['id']}/decide", {"approve": False, "note": None}, expect=400, token=gm)
rq = call("POST", f"{P}/requisitions/{rq['id']}/decide", {"approve": True, "note": "Banquet confirmed"}, token=gm)
assert rq["status"] == "Approved"
print("requisition", rq["number"], "approved; budget used", rq["budget"])

# Quotations: three suppliers, the cheapest complete quote wins unless a reason is given
rfq = call("POST", f"{P}/rfqs", {"id": U(), "requisitionId": rq["id"], "title": None, "department": None, "closesOn": None, "deliverToLocationId": None, "lines": None})
L = {l["description"]: l["id"] for l in rfq["lines"]}
gas = "Gas cylinder refill (14.5kg)"
def quote(s, prices, days):
    return call("PUT", f"{P}/rfqs/{rfq['id']}/quotes", {"supplierId": s["id"], "reference": "Q-" + s["code"], "validUntil": None, "deliveryDays": days, "taxRate": 20, "notes": None,
                                                       "lines": [{"rfqLineId": L[k], "unitPrice": v} for k, v in prices.items()]})
quote(makola, {rice["name"]: 610, oil["name"]: 340, gas: 200}, 2)
quote(kaneshie, {rice["name"]: 590, oil["name"]: 360, gas: None}, 1)
rfq = quote(tema, {rice["name"]: 620, oil["name"]: 355, gas: 210}, 3)
assert len(rfq["quotes"]) == 3 and rfq["cheapestQuoteId"] == next(q["id"] for q in rfq["quotes"] if q["supplierId"] == makola["id"]), rfq["quotes"]
tq = next(q["id"] for q in rfq["quotes"] if q["supplierId"] == tema["id"])
call("POST", f"{P}/rfqs/{rfq['id']}/award", {"quoteId": tq, "orderId": U(), "note": None}, expect=400)
po_id = U()
rfq = call("POST", f"{P}/rfqs/{rfq['id']}/award", {"quoteId": rfq["cheapestQuoteId"], "orderId": po_id, "note": None})
assert rfq["status"] == "Awarded" and rfq["orderId"] == po_id

# Order above the approval limit: the buyer cannot approve their own order
po = call("GET", f"{P}/orders/{po_id}")
assert po["status"] == "Draft" and po["subtotal"] == 5760 and po["total"] == 6912, (po["subtotal"], po["total"])
po = call("POST", f"{P}/orders/{po_id}/submit", {"singleSourceReason": None})
assert po["status"] == "PendingApproval"
call("POST", f"{P}/orders/{po_id}/decide", {"approve": True, "note": None}, expect=403)
po = call("POST", f"{P}/orders/{po_id}/decide", {"approve": True, "note": "OK for banquet"}, token=gm)
assert po["status"] == "Approved" and call("GET", f"{P}/requisitions/{rq['id']}")["status"] == "Ordered"
print("order", po["number"], "approved by", po["approvedByName"])

# The quotation rule: a large order straight to one supplier needs a reason
big = call("POST", f"{P}/orders", {"id": U(), "supplierId": kaneshie["id"], "department": "Bar", "requisitionId": None, "orderDate": None, "expectedDate": None,
                                    "deliverToLocationId": store["id"], "terms": None, "notes": None,
                                    "lines": [{"itemId": oil["id"], "requisitionLineId": None, "description": "", "unit": None, "qty": 40, "unitPrice": 350, "taxRate": None, "accountId": None}]})
assert big["total"] == 16800, big["total"]
call("POST", f"{P}/orders/{big['id']}/submit", {"singleSourceReason": None}, expect=400)
big = call("POST", f"{P}/orders/{big['id']}/submit", {"singleSourceReason": "Only distributor with stock this week"})
assert big["status"] == "PendingApproval"
big = call("POST", f"{P}/orders/{big['id']}/cancel", {"reason": "Bar found stock elsewhere"})
assert big["status"] == "Cancelled"

# Receiving: part delivery with a rejected bag, over-delivery refused, then the rest
ln = {l["description"]: l for l in po["lines"]}
g1 = call("POST", f"{P}/receipts", {"id": U(), "orderId": po_id, "locationId": None, "deliveryNote": "DN-7781", "notes": None, "lines": [
    {"orderLineId": ln[rice["name"]]["id"], "qtyAccepted": 6, "qtyRejected": 1, "rejectReason": "Torn bag", "lot": None, "expiry": None},
    {"orderLineId": ln[oil["name"]]["id"], "qtyAccepted": 2, "qtyRejected": 0, "rejectReason": None, "lot": None, "expiry": None},
    {"orderLineId": ln[gas]["id"], "qtyAccepted": 1, "qtyRejected": 0, "rejectReason": None, "lot": None, "expiry": None}]})
assert g1["value"] == 6 * 610 + 680 + 200, g1["value"]
assert call("GET", f"{P}/orders/{po_id}")["status"] == "PartReceived"
call("POST", f"{P}/receipts", {"id": U(), "orderId": po_id, "locationId": None, "deliveryNote": None, "notes": None, "lines": [
    {"orderLineId": ln[rice["name"]]["id"], "qtyAccepted": 3, "qtyRejected": 0, "rejectReason": None, "lot": None, "expiry": None}]}, expect=400)
g2 = call("POST", f"{P}/receipts", {"id": U(), "orderId": po_id, "locationId": None, "deliveryNote": "DN-7790", "notes": None, "lines": [
    {"orderLineId": ln[rice["name"]]["id"], "qtyAccepted": 2, "qtyRejected": 0, "rejectReason": None, "lot": None, "expiry": None}]})
assert call("GET", f"{P}/orders/{po_id}")["status"] == "Received"
assert call("GET", "/accounting/journals?source=GRN")["total"] >= 1, "the gas refill should post Dr expense / Cr GRNI"
print("goods received:", g1["number"], g2["number"])

# Invoices: oil and gas match and post; rice comes in dearer and is held until someone else releases it
i1 = call("POST", f"{P}/invoices", {"id": U(), "orderId": po_id, "supplierRef": "MW-5521", "invoiceDate": today.isoformat(), "dueDate": None, "lines": [
    {"orderLineId": ln[oil["name"]]["id"], "qty": 2, "unitPrice": 340, "taxAmount": 136},
    {"orderLineId": ln[gas]["id"], "qty": 1, "unitPrice": 200, "taxAmount": 40}]})
assert i1["status"] == "Posted" and i1["billNumber"] and i1["total"] == 1056, i1
call("POST", f"{P}/invoices", {"id": U(), "orderId": po_id, "supplierRef": "MW-5521", "invoiceDate": today.isoformat(), "dueDate": None, "lines": [
    {"orderLineId": ln[rice["name"]]["id"], "qty": 1, "unitPrice": 610, "taxAmount": 122}]}, expect=409)
call("POST", f"{P}/invoices", {"id": U(), "orderId": po_id, "supplierRef": "MW-5530", "invoiceDate": today.isoformat(), "dueDate": None, "lines": [
    {"orderLineId": ln[rice["name"]]["id"], "qty": 9, "unitPrice": 610, "taxAmount": 1098}]}, expect=400)
i2 = call("POST", f"{P}/invoices", {"id": U(), "orderId": po_id, "supplierRef": "MW-5530", "invoiceDate": today.isoformat(), "dueDate": None, "lines": [
    {"orderLineId": ln[rice["name"]]["id"], "qty": 8, "unitPrice": 640, "taxAmount": 1024}]})
assert i2["status"] == "OnHold" and i2["variance"] == 240 and i2["holdReasons"], i2
call("POST", f"{P}/invoices/{i2['id']}/release", {"note": "Price rise agreed"}, expect=403)
i2 = call("POST", f"{P}/invoices/{i2['id']}/release", {"note": "Price rise on rice agreed by phone"}, token=gm)
assert i2["status"] == "Posted" and i2["billId"]
assert call("GET", f"{P}/orders/{po_id}")["status"] == "Closed"
print("invoices:", i1["number"], "posted;", i2["number"], "held then released; bills", i1["billNumber"], i2["billNumber"])

# Return two bags from the first delivery: already invoiced, so a debit note comes back and is set off against the rice bill
call("POST", f"{P}/returns", {"id": U(), "receiptId": g2["id"], "reason": "Weevils", "lines": [{"orderLineId": ln[rice["name"]]["id"], "qty": 3}]}, expect=400)
rt = call("POST", f"{P}/returns", {"id": U(), "receiptId": g1["id"], "reason": "Weevils in two bags", "lines": [{"orderLineId": ln[rice["name"]]["id"], "qty": 2}]})
assert rt["value"] == 1220 and rt["debitNoteAmount"] == 1464 and rt["debitNoteBillId"], rt
po = call("GET", f"{P}/orders/{po_id}")
rl = next(l for l in po["lines"] if l["description"] == rice["name"])
assert rl["qtyReturned"] == 2 and rl["qtyInvoiced"] == 6, rl
open_bills = call("GET", f"{P}/payables?supplierId={makola['id']}")
dn = next(b for b in open_bills if b["isDebitNote"])
call("POST", f"{P}/debit-notes/apply", {"debitNoteId": dn["id"], "billId": i2["billId"], "amount": 1464})
rice_bill = next(b for b in call("GET", f"{P}/payables?supplierId={makola['id']}") if b["id"] == i2["billId"])
assert rice_bill["balance"] == 6144 - 1464, rice_bill
assert not any(b["isDebitNote"] for b in call("GET", f"{P}/payables?supplierId={makola['id']}")), "the debit note should be used up"

# Payment request: more than is due refused, the requester cannot approve, someone else pays
call("POST", f"{P}/payments", {"id": U(), "billId": i2["billId"], "amount": 5000, "paidFromAccountId": bank, "reference": None, "note": None}, expect=400)
pr = call("POST", f"{P}/payments", {"id": U(), "billId": i2["billId"], "amount": 4680, "paidFromAccountId": bank, "reference": "GCB-TRF-88", "note": "Rice for banquet"})
call("POST", f"{P}/payments/{pr['id']}/decide", {"approve": True, "note": None}, expect=403)
pr = call("POST", f"{P}/payments/{pr['id']}/decide", {"approve": True, "note": None}, token=gm)
assert pr["status"] == "Paid"
assert not any(b["id"] == i2["billId"] for b in call("GET", f"{P}/payables?supplierId={makola['id']}")), "the rice bill should be paid"
print("return", rt["number"], "with debit note", rt["debitNoteAmount"], "; payment", pr["number"], "paid")

# Supplier profile: performance figures; a blocked supplier cannot get orders
sp = call("PUT", f"{P}/suppliers/{tema['id']}/profile", {"categories": "Dry goods", "leadTimeDays": 3, "rating": 2, "isPreferred": False, "isBlocked": True, "blockReason": "Short weights", "notes": None})
assert sp["isBlocked"]
call("POST", f"{P}/orders", {"id": U(), "supplierId": tema["id"], "department": "Kitchen", "requisitionId": None, "orderDate": None, "expectedDate": None, "deliverToLocationId": None,
                             "terms": None, "notes": None, "lines": [{"itemId": oil["id"], "requisitionLineId": None, "description": "", "unit": None, "qty": 1, "unitPrice": 350, "taxRate": 0, "accountId": None}]}, expect=409)
mk = next(s for s in call("GET", f"{P}/suppliers") if s["supplierId"] == makola["id"])
assert mk["orders"] == 1 and mk["spendThisYear"] == 880 + 5120 and mk["returnRatePercent"] > 0, mk

# Price history, budgets, dashboard, and the books still balance
hist = call("GET", f"{P}/price-history?itemId={rice['id']}")
assert {"Order", "Invoice", "Quote"} <= {h["source"] for h in hist}, hist
kb = next(b for b in call("GET", f"{P}/budgets") if b["department"] == "Kitchen")
assert kb["spent"] == 6000 and kb["over"], kb
dash = call("GET", f"{P}/dashboard")
print("dashboard", dash)
call("POST", "/accounting/auto-post")
tb = call("GET", "/accounting/reports/trial-balance")
assert round(tb["totalDebit"], 2) == round(tb["totalCredit"], 2)
ppv = next(r for r in tb["rows"] if r["code"] == "5050")
assert round(ppv["debit"] - ppv["credit"], 2) == 240, ppv
print("procurement smoke test passed")

import os, runpy
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-hr.py"), run_name="__main__")
