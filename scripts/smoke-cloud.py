"""CI smoke test for cloud management (Sprint 4.5), run after the portals smoke with Deployment__Mode=Cloud, so this server is both the owners' hub
and a property linked to it: adding a property and its key, linking with checks on the address and key, the day's figures reaching the hub
and matching the sales report, earlier days sent back in batches, alerts raised and acknowledged, keys replaced and properties cut off, owners'
pages closed to other roles, and an encrypted test file written to the off-site backup folder."""
import json, os, runpy, sys, urllib.error, urllib.request, uuid

ROOT = "http://localhost:5000"
API = ROOT + "/api"
TOKEN = sys.argv[1]
U = lambda: str(uuid.uuid4())

def call(method, path, body=None, expect=None, token=None, headers=None):
    h = {"Content-Type": "application/json", **(headers or {})}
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

C = "/cloud"
info = call("GET", "/system/info", token="-")
assert info["cloudHub"] is True and info["deploymentMode"] == "Cloud", info

# ---------- the hub: a property and its key ----------
call("POST", f"{C}/sites", {"name": " "}, expect=400)
added = call("POST", f"{C}/sites", {"name": "Smoke Lodge"})
key, site = added["key"], added["site"]
assert key.startswith("osk_") and len(key) == 80 and site["keyPrefix"] == key[:16] and site["status"] == "Active" and site["linkedAt"] is None, added
assert not any("keyHash" in s for s in call("GET", f"{C}/sites"))

# Reports are refused without the key, with a wrong one, or with a made-up one.
call("POST", f"{C}/ingest/heartbeat", {}, expect=401, token="-")
call("POST", f"{C}/ingest/hello", None, expect=401, token="-", headers={"Authorization": "Bearer " + key[:-4] + "AAAA"})
call("POST", f"{C}/ingest/hello", None, expect=401, token="-", headers={"Authorization": "Bearer osk_" + "0" * 32 + "_" + "x" * 43})
hello = call("POST", f"{C}/ingest/hello", None, token="-", headers={"Authorization": "Bearer " + key})
assert hello["siteId"] == site["id"] and hello["siteName"] == "Smoke Lodge", hello

# ---------- this server links to the hub ----------
link = call("GET", f"{C}/link")
assert not link["linked"] and link["isHub"], link
call("PUT", f"{C}/link", {"hubUrl": "http://hub.example.com", "key": key}, expect=400)        # https only (except this machine)
call("PUT", f"{C}/link", {"hubUrl": ROOT, "key": "not-a-key"}, expect=400)
call("PUT", f"{C}/link", {"hubUrl": ROOT, "key": key[:-4] + "AAAA"}, expect=400)             # the hub refuses it
link = call("PUT", f"{C}/link", {"hubUrl": ROOT, "key": key})
assert link["linked"] and link["siteName"] == "Smoke Lodge" and link["lastPushAt"] and link["lastError"] is None, link
assert link["backfillFrom"] is not None   # 30 days back, sent 7 at a time

summary = call("GET", "/reports/sales/summary")
link = call("POST", f"{C}/link/push")
assert link["lastError"] is None, link
ov = call("GET", f"{C}/overview")
card = next(s for s in ov["sites"] if s["id"] == site["id"])
assert card["online"] and card["appVersion"] and card["backup"] is not None and "now.outbox_backlog" in card["now"], card
assert card["metrics"]["sales.bills"] == summary["bills"] and abs(card["metrics"]["sales.total"] - summary["total"]) < 0.01, (card["metrics"], summary["bills"], summary["total"])
assert card["metrics"]["rooms.available"] > 0 and card["metrics"]["rooms.occupied"] >= 1 and "rooms.occupancy" in card["metrics"], card["metrics"]
assert abs(ov["totals"]["sales.total"] - sum(s["metrics"].get("sales.total", 0) for s in ov["sites"])) < 0.01
assert any(x["siteId"] == site["id"] for x in ov["trend"])
for _ in range(4): link = call("POST", f"{C}/link/push")
assert link["backfillFrom"] is None, link
detail = call("GET", f"{C}/sites/{site['id']}")
assert len(detail["series"]) >= 30 and detail["breakdownDate"] and any(b["key"] == "sales.method" for b in detail["breakdowns"]), (len(detail["series"]), detail["breakdowns"][:3])
assert detail["periodTotals"]["sales.bills"] >= summary["bills"]
print("figures reach the hub:", card["metrics"]["sales.total"], "sales,", card["metrics"].get("rooms.occupancy"), "% occupancy")

# ---------- alerts ----------
# Backups are switched off in CI, so the hub warns that none has been made; off-site is set up (folder) so that warning does not show.
open_ = call("GET", f"{C}/alerts?siteId={site['id']}")
kinds = {a["kind"] for a in open_}
assert "BackupStale" in kinds and "NotLinked" not in kinds and "Offline" not in kinds and "NoOffsite" not in kinds, kinds
stale = next(a for a in open_ if a["kind"] == "BackupStale")
acked = call("POST", f"{C}/alerts/{stale['id']}/ack")
assert acked["acknowledgedAt"] and acked["acknowledgedByName"], acked

# ---------- keys replaced, a property cut off ----------
fresh = call("POST", f"{C}/sites/{site['id']}/key")
assert fresh["key"] != key
link = call("POST", f"{C}/link/push")
assert link["lastError"] and "key" in link["lastError"], link
link = call("PUT", f"{C}/link", {"hubUrl": ROOT, "key": fresh["key"]})
assert link["lastError"] is None and link["backfillFrom"] is None, link   # same hub and property: no new backfill
cut = call("POST", f"{C}/sites/{site['id']}/revoke")
assert cut["status"] == "Revoked"
assert call("POST", f"{C}/link/push")["lastError"]
assert not any(s["id"] == site["id"] for s in call("GET", f"{C}/overview")["sites"])
back = call("POST", f"{C}/sites/{site['id']}/key")
assert back["site"]["status"] == "Active"
assert call("PUT", f"{C}/link", {"hubUrl": ROOT, "key": back["key"]})["lastError"] is None

# ---------- owners' pages are for owners ----------
u = "smoke.cloud" + U()[:6]
call("POST", "/users", {"username": u, "fullName": "Smoke Cashier", "password": "Smoke@12345", "pin": None, "email": None, "phone": None, "branchId": None,
                        "allowedOutletIds": None, "roles": ["Cashier"], "mustChangePassword": False})
cashier = call("POST", "/auth/login", {"username": u, "password": "Smoke@12345"}, token="-")["accessToken"]
call("GET", f"{C}/overview", expect=403, token=cashier)
call("GET", f"{C}/link", expect=403, token=cashier)
call("POST", f"{C}/sites", {"name": "x"}, expect=403, token=cashier)

# ---------- encrypted off-site backups ----------
b = call("GET", "/system/backups")
assert b["offsiteTarget"] == "folder /tmp/osampim-offsite" and b["encrypted"] is True and b["offsiteError"] is None, b
call("POST", "/system/backups/test-offsite")
assert not [f for f in os.listdir("/tmp/osampim-offsite") if f.endswith(".osenc")], "the test file is removed again"

call("DELETE", f"{C}/link")
assert not call("GET", f"{C}/link")["linked"]
print("cloud smoke test passed")
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-platform.py"), run_name="__main__")
