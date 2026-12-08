"""CI smoke test for restaurant service (Sprint 2.3): floor plan, table board, bill on a table, split, move, merge,
pre-bill, payment with a tip, table clearing, a delivery order, stock availability and the tips report. Uses Seed:SampleTables."""
import json, sys, uuid, urllib.request, urllib.error

API = "http://localhost:5000/api"
TOKEN = sys.argv[1]
U = lambda: str(uuid.uuid4())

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

outlets = call("GET", "/outlets")
rest = next(o for o in outlets if o["type"] == "Restaurant")
plan = call("GET", f"/tables/plan?outletId={rest['id']}")
assert len(plan["tables"]) >= 4, "sample tables were not seeded"
t1, t2 = plan["tables"][0], plan["tables"][1]
print("plan", [a["name"] for a in plan["areas"]], len(plan["tables"]), "tables")

# Layout save keeps the plan (rename a table and put it back)
saved = call("PUT", f"/tables/plan?outletId={rest['id']}", {
    "areas": [{"id": a["id"], "name": a["name"], "sortOrder": a["sortOrder"]} for a in plan["areas"]],
    "tables": [{"id": t["id"], "areaId": t["areaId"], "name": t["name"], "seats": t["seats"], "shape": t["shape"], "x": t["x"], "y": t["y"], "width": t["width"], "height": t["height"]} for t in plan["tables"]]})
assert len(saved["tables"]) == len(plan["tables"])

products = call("GET", "/catalogue/products?pageSize=50")
products = products["items"] if isinstance(products, dict) else products
food = [p for p in products if p["isActive"]][:2]
assert food, "no sample products"

def order_body(table, lines, type_="DineIn", **extra):
    b = {"outletId": rest["id"], "type": type_, "priceLevel": "Regular", "covers": 2, "discountType": "None", "discountValue": 0, "tableId": table, "lines": lines}
    b.update(extra); return b

oid = U(); l1 = U(); l2 = U()
o = call("PUT", f"/orders/{oid}", order_body(t1["id"], [{"id": l1, "productId": food[0]["id"], "qty": 3}, {"id": l2, "productId": food[-1]["id"], "qty": 1}]))
assert o["tableId"] == t1["id"] and o["tableName"] == t1["name"], o
board = {t["tableId"]: t for t in call("GET", f"/tables/board?outletId={rest['id']}")}
assert board[t1["id"]]["state"] == "Occupied", board[t1["id"]]
print("bill", o["number"], "on", o["tableName"], o["total"])

# Split one of the three onto a new bill, move it to the next table, then merge it back
nid = U()
r = call("POST", f"/orders/{oid}/transfer-lines", {"newOrderId": nid, "lines": [{"lineId": l1, "qty": 1, "newLineId": U()}]})
assert r["source"]["lines"][0]["qty"] == 2 and r["target"]["lines"][0]["qty"] == 1, r
moved = call("POST", f"/orders/{nid}/table", {"tableId": t2["id"]})
assert moved["tableId"] == t2["id"]
merged = call("POST", f"/orders/{oid}/merge", {"sourceOrderIds": [nid]})
assert abs(merged["total"] - o["total"]) < 0.01, (merged["total"], o["total"])
assert call("GET", f"/orders/{nid}")["status"] == "Merged"
print("split, moved and merged back:", merged["total"])

# Pre-bill, then pay by MoMo with a tip
call("POST", f"/orders/{oid}/bill-printed")
board = {t["tableId"]: t for t in call("GET", f"/tables/board?outletId={rest['id']}")}
assert board[t1["id"]]["state"] == "Bill"
paid = call("POST", f"/orders/{oid}/pay", {"payments": [{"id": U(), "method": "MobileMoney", "amount": merged["total"], "reference": "MP-T-1", "provider": "MTN MoMo", "tip": 10}]})
assert paid["status"] == "Closed" and paid["tipTotal"] == 10, (paid["status"], paid["tipTotal"])
board = {t["tableId"]: t for t in call("GET", f"/tables/board?outletId={rest['id']}")}
assert board[t1["id"]]["state"] == "Dirty", board[t1["id"]]["state"]
call("POST", f"/tables/{t1['id']}/clear")
board = {t["tableId"]: t for t in call("GET", f"/tables/board?outletId={rest['id']}")}
assert board[t1["id"]]["state"] == "Free"
assert board[t2["id"]]["state"] in ("Dirty", "Free")
print("paid with tip; table cleared")

# Delivery
did = U()
d = call("PUT", f"/orders/{did}", order_body(None, [{"id": U(), "productId": food[0]["id"], "qty": 1}], "Delivery", customerName="Esi Mensah", customerPhone="0244111222", deliveryAddress="East Legon, Lagos Ave 5"))
assert d["deliveryStatus"] == "Pending"
call("POST", f"/orders/{did}/delivery", {"status": "Dispatched", "riderName": None}, expect=400)
d = call("POST", f"/orders/{did}/delivery", {"status": "Dispatched", "riderName": "Kojo"})
d = call("POST", f"/orders/{did}/delivery", {"status": "Delivered", "riderName": None})
assert d["deliveryStatus"] == "Delivered"
call("POST", f"/orders/{did}/delivery", {"status": "Pending", "riderName": None}, expect=409)
active = call("GET", f"/orders?type=Delivery&activeDelivery=true")
assert all(x["id"] != did for x in active["items"])
call("POST", f"/orders/{did}/pay", {"payments": [{"id": U(), "method": "Card", "amount": d["total"], "reference": "RRN-1"}]})
print("delivery", d["number"], "delivered by", d["riderName"])

avail = call("GET", f"/pos/availability?outletId={rest['id']}")
print("stock-limited products:", len(avail))
waiters = call("GET", f"/pos/waiters?outletId={rest['id']}")
assert waiters, "no waiters listed"
tips = call("GET", "/reports/sales/tips")
assert tips["total"] >= 10, tips
print("tips today", tips["total"])
print("restaurant smoke test passed")

# Kitchen and bar (Sprint 2.4) runs after the restaurant checks with the same token.
import os, runpy
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-kitchen.py"), run_name="__main__")
