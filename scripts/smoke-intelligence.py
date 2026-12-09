"""CI smoke test for insights (Sprint 5.2), run after the platform smoke: the built-in assistant and morning brief, forecasts (takings, rooms,
reordering), room price suggestions applied and dismissed (and not compounded), till flags, then a stand-in AI service on this machine for the
assistant, the brief and reading an invoice (key stored encrypted, no guest names sent), a bill made from the checked draft, and reading a PDF's
own text without the AI service."""
import base64, http.server, json, sys, threading, time, urllib.error, urllib.request, uuid
from datetime import date, timedelta

ROOT = "http://localhost:5000"
API = ROOT + "/api"
TOKEN = sys.argv[1]
U = lambda: str(uuid.uuid4())
today = date.today()
iso = lambda d: d.isoformat()
I = "/intelligence"

def call(method, path, body=None, expect=None, token=None, raw=False):
    h = {"Content-Type": "application/json"}
    if token != "-": h["Authorization"] = f"Bearer {token or TOKEN}"
    req = urllib.request.Request(API + path, method=method, data=None if body is None else json.dumps(body).encode(), headers=h)
    try:
        with urllib.request.urlopen(req) as r:
            if raw: return r.status, r.headers.get("Content-Type"), r.read()
            text = r.read().decode()
            return json.loads(text) if text else None
    except urllib.error.HTTPError as e:
        text = e.read().decode()
        if expect == e.code:
            print(f"{method} {path} -> {e.code} as expected: {text[:160]}")
            return None
        print(f"{method} {path} -> {e.code}: {text}")
        raise

def user(name, role):
    u = name + U()[:6]
    call("POST", "/users", {"username": u, "fullName": name, "password": "Smoke@12345", "pin": None, "email": None, "phone": None, "branchId": None,
                            "allowedOutletIds": None, "roles": [role], "mustChangePassword": False})
    return call("POST", "/auth/login", {"username": u, "password": "Smoke@12345"}, token="-")["accessToken"]

def pdf(lines):
    """A small text PDF, like one a supplier's accounting software makes."""
    ops = "BT /F1 11 Tf 50 780 Td " + " 0 -16 Td ".join(f"({l}) Tj" for l in lines) + " ET"
    objs = ["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            f"<< /Length {len(ops)} >>\nstream\n{ops}\nendstream", "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"]
    out, offs = "%PDF-1.4\n", []
    for i, o in enumerate(objs, 1): offs.append(len(out)); out += f"{i} 0 obj\n{o}\nendobj\n"
    x = len(out)
    out += f"xref\n0 {len(objs)+1}\n0000000000 65535 f \n" + "".join(f"{o:010d} 00000 n \n" for o in offs) + f"trailer\n<< /Size {len(objs)+1} /Root 1 0 R >>\nstartxref\n{x}\n%%EOF"
    return base64.b64encode(out.encode("latin-1")).decode()

# ---------- built in (no AI service) ----------
st = call("GET", f"{I}/status")
assert st["aiReady"] is False, st
a = call("POST", f"{I}/ask", {"question": "How did we do today?", "branchId": None})
assert a["source"] == "Built-in" and "takings" in a["answer"].lower() and "today so far" in a["answer"].lower(), a
a2 = call("POST", f"{I}/ask", {"question": "Any refunds or voids this week?", "branchId": None})
assert "refund" in a2["answer"].lower() and "void" in a2["answer"].lower(), a2
assert [t["id"] for t in call("GET", f"{I}/ask/history")][:2] == [a2["id"], a["id"]]
cashier = user("smoke.intel", "Cashier")
call("POST", f"{I}/ask", {"question": "hello", "branchId": None}, expect=403, token=cashier)
call("GET", f"{I}/flags", expect=403, token=cashier)

run = call("POST", f"{I}/run")
briefs = call("GET", f"{I}/briefs")
assert briefs[0]["date"] == iso(today - timedelta(days=1)) and briefs[0]["source"] == "Built-in" and "Takings" in briefs[0]["text"], briefs[0]
print("built-in brief:", briefs[0]["text"].splitlines()[1])

# ---------- forecasts ----------
dm = call("GET", f"{I}/forecast/demand")
assert len(dm["takingsForecast"]) == 14 and len(dm["takings"]) == 28 and dm["takingsForecast"][0]["date"] == iso(today), dm["takingsForecast"][0]
assert all(f["low"] <= f["expected"] <= f["high"] for f in dm["takingsForecast"])
occ = call("GET", f"{I}/forecast/occupancy")
assert len(occ["nights"]) == 30 and occ["nights"][0]["rooms"] > 0 and all(0 <= n["forecast"] <= 100 for n in occ["nights"]), occ["nights"][0]
main = next(b for b in call("GET", "/branches") if b["isDefault"])
store = next(l for l in call("GET", "/inventory/locations") if l["kind"] == "MainStore" and l["branchId"] == main["id"])
soap = call("POST", "/inventory/items", {"sku": "INT-SOAP", "name": "Guest soap 30g (insights test)", "group": "Toiletries", "baseUnit": "bar", "costing": "Average",
                                         "trackBatches": False, "trackExpiry": False, "productId": None, "barcode": None, "lastCost": 2, "isActive": True, "units": None,
                                         "reorderLevels": [{"locationId": store["id"], "min": 20, "reorder": 50, "max": 200}]})
call("POST", "/inventory/receipts", {"id": U(), "locationId": store["id"], "supplier": "Unilever", "reference": "INT-1", "notes": None,
                                     "lines": [{"itemId": soap["id"], "qty": 30, "unit": None, "unitCost": 2, "lot": None, "expiry": None}]})
buy = call("GET", f"{I}/forecast/purchasing")
s = next(b for b in buy if b["itemId"] == soap["id"])
assert s["suggestedQty"] == 170 and s["onHand"] == 30 and s["estimatedCost"] == 340, s     # up to the maximum of 200

# ---------- room prices ----------
call("POST", f"{I}/pricing/refresh")
prices = call("GET", f"{I}/pricing")
cut = [p for p in prices if p["changePercent"] < 0]
assert cut, "close-in nights at a quiet test hotel should be suggested lower"
p1 = cut[0]
assert p1["suggestedRate"] < p1["currentRate"] and p1["status"] == "Open" and "booked" in p1["reason"], p1
applied = call("POST", f"{I}/pricing/{p1['id']}/apply", {"rate": None})
assert applied["status"] == "Applied" and applied["decidedByName"], applied
call("POST", f"{I}/pricing/{p1['id']}/apply", {"rate": None}, expect=409)
night = next(n for n in call("GET", f"{I}/forecast/occupancy")["nights"] if n["night"] == p1["night"])
assert next(t for t in night["types"] if t["roomTypeId"] == p1["roomTypeId"])["rate"] == p1["suggestedRate"], night
call("POST", f"{I}/pricing/refresh")
again = call("GET", f"{I}/pricing")
assert not any(p["roomTypeId"] == p1["roomTypeId"] and p["night"] == p1["night"] for p in again), "an applied rate is not cut again"
if len(cut) > 1:
    p2 = next((p for p in again if p["id"] == cut[1]["id"]), None)
    if p2:
        assert call("POST", f"{I}/pricing/{p2['id']}/apply", {"rate": p2["currentRate"] - 1})["suggestedRate"] == p2["currentRate"] - 1
for p in again[:1]:
    if p["status"] == "Open" and p["id"] != (cut[1]["id"] if len(cut) > 1 else None):
        assert call("POST", f"{I}/pricing/{p['id']}/dismiss")["status"] == "Dismissed"
assert any(p["status"] == "Applied" for p in call("GET", f"{I}/pricing?decided=true"))
print("room prices: suggested", len(prices), "; applied", p1["roomType"], p1["night"], p1["currentRate"], "->", p1["suggestedRate"])

# ---------- till flags ----------
call("POST", f"{I}/flags/scan?date={iso(today + timedelta(days=1))}", expect=400)
assert isinstance(call("POST", f"{I}/flags/scan?date={iso(today)}")["added"], int)
flags = call("GET", f"{I}/flags?all=true")
assert isinstance(flags, list)
if flags:
    call("POST", f"{I}/flags/{flags[0]['id']}/review", {"status": "Cleared", "note": " "}, expect=400)
    assert call("POST", f"{I}/flags/{flags[0]['id']}/review", {"status": "Cleared", "note": "Checked with the shift manager."})["status"] == "Cleared"
print("till flags:", len(flags))

# ---------- invoice scanning without the AI service ----------
call("POST", f"{I}/scans", {"fileName": "x.txt", "contentType": "text/plain", "dataBase64": base64.b64encode(b"hello").decode()}, expect=400)
photo = call("POST", f"{I}/scans", {"fileName": "photo.jpg", "contentType": "image/jpeg", "dataBase64": base64.b64encode(bytes([0xFF, 0xD8, 0xFF, 0xE0]) + b"\0" * 64).decode()})
assert photo["status"] == "Failed" and "AI service" in photo["error"], photo
inv = pdf(["Kasapreko Company Ltd", "TIN: C0099887766", "TAX INVOICE", "Invoice No: KAS-2201", "Invoice Date: 10/12/2026",
           "Alomo Bitters 24x200ml 2 300.00 600.00", "Subtotal 600.00", "VAT 15% 90.00", "Total 690.00"])
t = call("POST", f"{I}/scans", {"fileName": "kasapreko.pdf", "contentType": "application/pdf", "dataBase64": inv})
assert t["status"] == "Read" and t["method"] == "Text" and t["draft"]["invoiceNumber"] == "KAS-2201" and t["draft"]["total"] == 690 and t["draft"]["lines"][0]["qty"] == 2, t
status, ctype, body = call("GET", f"{I}/scans/{t['id']}/file", raw=True)
assert ctype == "application/pdf" and body.startswith(b"%PDF"), ctype
assert call("POST", f"{I}/scans/{t['id']}/discard")["status"] == "Discarded"

# ---------- a stand-in AI service on this machine ----------
KEY = "sk-ant-ci-" + U()[:12]
seen = []
class Fake(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        seen.append((dict(self.headers), body))
        if self.headers.get("x-api-key") != KEY or self.path != "/v1/messages":
            self.send_response(401); self.end_headers(); self.wfile.write(b'{"error":"bad key"}'); return
        content = body["messages"][0]["content"]
        if any(c["type"] in ("document", "image") for c in content):
            text = json.dumps({"supplierName": "Voltic Ghana Ltd", "invoiceNumber": "VG-88", "invoiceDate": iso(today - timedelta(days=2)), "dueDate": None, "currency": "GHS",
                               "lines": [{"description": "Voltic 1.5L x12", "qty": 10, "unitPrice": 45, "amount": 450, "taxAmount": 67.5}], "subtotal": 450, "tax": 67.5, "total": 517.5})
            text = "```json\n" + text + "\n```"
        else:
            text = "AI brief: takings held up well; rooms were the main driver." if "brief" in body["system"].lower() else "AI: the figures show steady takings."
        out = json.dumps({"content": [{"type": "text", "text": text}]}).encode()
        self.send_response(200); self.send_header("Content-Type", "application/json"); self.end_headers(); self.wfile.write(out)
    def log_message(self, *a): pass
srv = http.server.HTTPServer(("127.0.0.1", 9100), Fake)
threading.Thread(target=srv.serve_forever, daemon=True).start()

base = {"provider": "Anthropic", "apiKey": KEY, "clearKey": False, "model": None, "baseUrl": "http://127.0.0.1:9100", "shareNames": False, "briefEnabled": True,
        "briefEmails": ["owner@example.com"], "briefHour": 6, "maxChangePercent": 20}
call("PUT", f"{I}/settings", {**base, "apiKey": None}, expect=400)                        # a provider needs a key
call("PUT", f"{I}/settings", {**base, "baseUrl": "ftp://x"}, expect=400)
cfg = call("PUT", f"{I}/settings", base)
assert cfg["aiReady"] and cfg["apiKeyHint"] == "…" + KEY[-4:] and KEY not in json.dumps(call("GET", f"{I}/settings")), cfg
assert call("POST", f"{I}/settings/test")["ok"] is True
cfg = call("PUT", f"{I}/settings", {**base, "apiKey": None, "maxChangePercent": 15})          # keeps the saved key
assert cfg["aiReady"] and cfg["maxChangePercent"] == 15
ai = call("POST", f"{I}/ask", {"question": "How did we do this week?", "branchId": None})
assert ai["source"] == "AI" and ai["answer"].startswith("AI:"), ai
call("POST", f"{I}/run")
assert call("GET", f"{I}/briefs")[0]["source"] == "AI" and "AI brief" in call("GET", f"{I}/briefs")[0]["text"]
sent = json.dumps([b for _, b in seen])
assert "Api Booker-Smoke" not in sent and "Adwoa Member-Smoke" not in sent and "takings" in sent, "figures only: no guest names go to the AI service"

opts = call("GET", f"{I}/scans/options")
expense = next(a for a in opts["accounts"] if a["type"] == "Expense")
v = call("POST", f"{I}/scans", {"fileName": "voltic.jpg", "contentType": "image/jpeg", "dataBase64": base64.b64encode(bytes([0xFF, 0xD8, 0xFF, 0xE0]) + b"\0" * 200).decode()})
assert v["status"] == "Read" and v["method"] == "AI" and v["draft"]["invoiceNumber"] == "VG-88" and v["draft"]["lines"][0]["amount"] == 450, v
bill_id = U()
req = {"billId": bill_id, "supplierId": None, "newSupplierName": "Voltic Ghana Ltd", "supplierRef": "VG-88", "billDate": iso(today - timedelta(days=2)), "dueDate": None,
       "lines": [{"description": "Voltic 1.5L x12", "accountId": expense["id"], "amount": 450, "taxAmount": 67.5}], "notes": None}
call("POST", f"{I}/scans/{v['id']}/bill", {**req, "lines": [{**req["lines"][0], "accountId": U()}]}, expect=400)
b = call("POST", f"{I}/scans/{v['id']}/bill", req)
assert b["status"] == "Billed" and b["billNumber"], b
assert call("POST", f"{I}/scans/{v['id']}/bill", req)["billNumber"] == b["billNumber"]       # repeated: same bill
call("POST", f"{I}/scans/{v['id']}/bill", {**req, "billId": U()}, expect=409)
call("POST", f"{I}/scans/{v['id']}/discard", expect=409)
bill = next(x for x in call("GET", "/accounting/bills?open=true") if x["number"] == b["billNumber"])
assert abs(bill["total"] - 517.5) < 0.01 and bill["supplierName"] == "Voltic Ghana Ltd" and bill["supplierRef"] == "VG-88", bill
assert any(h.get("x-api-key") == KEY for h, _ in seen)

# The key cannot be read back, and switching off removes it.
off = call("PUT", f"{I}/settings", {**base, "provider": "None", "apiKey": None, "clearKey": True})
assert not off["aiReady"] and off["apiKeyHint"] is None
assert call("POST", f"{I}/ask", {"question": "How did we do yesterday?", "branchId": None})["source"] == "Built-in"
srv.shutdown()
print("insights smoke test passed")
import os, runpy
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-hardware.py"), run_name="__main__")
