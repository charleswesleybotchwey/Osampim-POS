"""CI smoke test for financial statements (Sprint 3.6): income statement (comparison, cost centre, budget), balance sheet, direct cash flow,
departmental results, cost centres on manual journals, budgets (manual and seeded), and year-end closing with reopening — each reconciled
with the trial balance."""
import json, sys, uuid, datetime, urllib.request, urllib.error, urllib.parse

API = "http://localhost:5000/api"
TOKEN = sys.argv[1]
today = datetime.date.today()
iso = lambda d: d.isoformat()
year_start = today.replace(month=1, day=1)
last_year = today.year - 1
A = "/accounting"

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

r2 = lambda x: round(x, 2)
call("POST", f"{A}/auto-post")
code = {a["code"]: a for a in call("GET", f"{A}/accounts")}

def tb(frm=None, to=None):
    q = "&".join(p for p in [f"from={iso(frm)}" if frm else "", f"to={iso(to)}" if to else ""] if p)
    rows = call("GET", f"{A}/reports/trial-balance" + (f"?{q}" if q else ""))
    return rows

def tb_profit(rows):
    return r2(sum(r["credit"] - r["debit"] for r in rows["rows"] if r["type"] in ("Revenue", "Expense") and "(earlier results)" not in r["name"]))

# ---------- income statement ----------
inc = call("GET", f"{A}/statements/income?from={iso(year_start)}&to={iso(today)}&compare=previous")
assert r2(inc["grossProfit"]) == r2(inc["revenue"]["total"] - inc["costOfSales"]["total"]), inc["grossProfit"]
assert r2(inc["netProfit"]) == r2(inc["grossProfit"] - inc["expenses"]["total"])
assert inc["compareFrom"] is not None and inc["revenue"]["total"] > 0
assert r2(inc["netProfit"]) == tb_profit(tb(year_start, today)), (inc["netProfit"], tb_profit(tb(year_start, today)))
print("net profit year to date:", inc["netProfit"])

# ---------- balance sheet ----------
bs = call("GET", f"{A}/statements/balance-sheet?asOf={iso(today)}&compareAsOf={iso(year_start)}")
assert bs["balanced"], (bs["totalAssets"], bs["totalLiabilitiesAndEquity"])
all_rows = tb(None, today)["rows"]
assets = r2(sum(r["debit"] - r["credit"] for r in all_rows if r["type"] == "Asset"))
assert r2(bs["totalAssets"]) == assets, (bs["totalAssets"], assets)
assert any(l["name"].startswith("Profit for") and r2(l["amount"]) == r2(inc["netProfit"]) for l in bs["equity"]["lines"]), bs["equity"]

# ---------- cash flow ----------
cf = call("GET", f"{A}/statements/cash-flow?from={iso(year_start)}&to={iso(today)}")
assert r2(cf["openingCash"] + cf["netChange"]) == r2(cf["closingCash"]), (cf["openingCash"], cf["netChange"], cf["closingCash"])
cash_codes = [c for c, a in code.items() if a["subType"] in ("Cash", "Bank", "MobileMoney", "PettyCash") and not a["isGroup"]]
cash_now = r2(sum(r["debit"] - r["credit"] for r in all_rows if r["code"] in cash_codes))
assert r2(cf["closingCash"]) == cash_now, (cf["closingCash"], cash_now)
inv = {l["name"]: l["amount"] for l in cf["investing"]["lines"]}
assert inv.get("Proceeds from disposal of assets", 0) > 0, cf["investing"]                 # the generator sold in the maintenance smoke
bought = (today.replace(day=1) - datetime.timedelta(days=40)).replace(day=1)              # …and bought two months back
assert bought.year != today.year or inv.get("Purchase of property and equipment", 0) < 0, cf["investing"]
assert any("outlet sales" in l["name"] for l in cf["operating"]["lines"]), cf["operating"]

# ---------- cost centres and departments ----------
centres = {c["code"]: c for c in call("GET", f"{A}/cost-centres")}
assert {"ROOMS", "FNB", "EVENTS", "MAINT", "ADMIN"} <= set(centres), centres.keys()
call("POST", f"{A}/cost-centres", {"code": "ROOMS2", "name": "x", "outletId": None, "sources": ["FrontOffice"], "isActive": True, "notes": None}, expect=409)
dep = call("GET", f"{A}/statements/departments?from={iso(year_start)}&to={iso(today)}")
assert r2(sum(r["profit"] for r in dep["rows"])) == r2(inc["netProfit"]), (sum(r["profit"] for r in dep["rows"]), inc["netProfit"])
ev = call("GET", f"{A}/statements/income?from={iso(year_start)}&to={iso(today)}&costCentreId={centres['EVENTS']['id']}")
ev_rev = {l["code"]: l["amount"] for l in ev["revenue"]["lines"]}
assert ev_rev.get("4070", 0) > 0 and ev_rev.get("4060", 0) >= 400, ev_rev
assert ev["costCentre"].startswith("EVENTS")

j = call("POST", f"{A}/journals", {"date": iso(today), "description": "Printer toner", "reference": "ST-36", "lines": [
    {"accountId": code["6100"]["id"], "debit": 250, "credit": 0, "description": "Toner", "costCentreId": centres["ADMIN"]["id"]},
    {"accountId": code["1010"]["id"], "debit": 0, "credit": 250, "description": None}]})
assert j["lines"][0]["costCentreId"] == centres["ADMIN"]["id"]
call("POST", f"{A}/journals/{j['id']}/post")
adm = call("GET", f"{A}/statements/income?from={iso(today)}&to={iso(today)}&costCentreId={centres['ADMIN']['id']}&budget=true")
assert any(l["code"] == "6100" and l["amount"] >= 250 for l in adm["expenses"]["lines"]), adm["expenses"]

# ---------- budgets ----------
b = call("PUT", f"{A}/budgets", {"year": today.year, "costCentreId": centres["ADMIN"]["id"], "lines": [{"accountId": code["6100"]["id"], "months": [100] * 12}]})
row = next(r for r in b["rows"] if r["code"] == "6100")
assert row["total"] == 1200, row
call("PUT", f"{A}/budgets", {"year": today.year, "costCentreId": None, "lines": [{"accountId": code["1010"]["id"], "months": [1] * 12}]}, expect=400)
adm = call("GET", f"{A}/statements/income?from={iso(today.replace(day=1))}&to={iso(today)}&costCentreId={centres['ADMIN']['id']}&budget=true")
assert adm["hasBudget"] and adm["expenses"]["budgetTotal"] > 0, adm["expenses"]
seeded = call("POST", f"{A}/budgets/seed", {"year": today.year + 1, "costCentreId": None, "fromYear": today.year, "upliftPercent": 10})
assert any(r["total"] > 0 for r in seeded["rows"]), "seeded from this year's results"

# ---------- year-end ----------
years = {y["year"]: y for y in call("GET", f"{A}/year-end")}
assert not years[today.year]["canClose"] and "not ended" in years[today.year]["blocker"], years[today.year]
def journal(date, desc, debit, credit, amount):
    j = call("POST", f"{A}/journals", {"date": iso(date), "description": desc, "reference": None, "lines": [
        {"accountId": code[debit]["id"], "debit": amount, "credit": 0, "description": None}, {"accountId": code[credit]["id"], "debit": 0, "credit": amount, "description": None}]})
    return call("POST", f"{A}/journals/{j['id']}/post")
journal(datetime.date(last_year, 3, 1), "Owner's capital", "1020", "3010", 5000)
journal(datetime.date(last_year, 6, 1), "Hall hire before go-live", "1020", "4200", 1000)
journal(datetime.date(last_year, 6, 2), "Repairs before go-live", "6100", "1020", 300)
years = {y["year"]: y for y in call("GET", f"{A}/year-end")}
ly = years[last_year]
assert ly["canClose"], ly
expected = ly["netProfit"]
re0 = r2(sum(r["credit"] - r["debit"] for r in tb(None, datetime.date(last_year, 12, 31))["rows"] if r["code"] == "3020"))
closed = call("POST", f"{A}/year-end/{last_year}/close")
assert closed["closed"] and closed["lockedMonths"] == 12 and r2(closed["history"][0]["netProfit"]) == r2(expected), closed
call("POST", f"{A}/year-end/{last_year}/close", expect=409)
call("POST", f"{A}/journals", {"date": iso(datetime.date(last_year, 7, 1)), "description": "late", "reference": None, "lines": [
    {"accountId": code["6100"]["id"], "debit": 10, "credit": 0, "description": None}, {"accountId": code["1010"]["id"], "debit": 0, "credit": 10, "description": None}]}, expect=409)
end = datetime.date(last_year, 12, 31)
rows = tb(datetime.date(last_year, 1, 1), end)["rows"]
assert all(r["type"] not in ("Revenue", "Expense") for r in rows), [r for r in rows if r["type"] in ("Revenue", "Expense")]
re1 = r2(sum(r["credit"] - r["debit"] for r in tb(None, end)["rows"] if r["code"] == "3020"))
assert r2(re1 - re0) == r2(expected), (re0, re1, expected)
lyinc = call("GET", f"{A}/statements/income?from={iso(datetime.date(last_year, 1, 1))}&to={iso(end)}")
assert r2(lyinc["netProfit"]) == r2(expected), "the closing entry is left out of the income statement"
bs_ly = call("GET", f"{A}/statements/balance-sheet?asOf={iso(end)}")
assert bs_ly["balanced"] and next(l for l in bs_ly["equity"]["lines"] if l["name"].startswith("Profit for"))["amount"] == 0, bs_ly["equity"]
cf_ly = call("GET", f"{A}/statements/cash-flow?from={iso(datetime.date(last_year, 1, 1))}&to={iso(end)}")
assert any(l["name"].startswith("Capital") and l["amount"] == 5000 for l in cf_ly["financing"]["lines"]), cf_ly["financing"]
assert bs["balanced"] and call("GET", f"{A}/statements/balance-sheet?asOf={iso(today)}")["balanced"]

call("POST", f"{A}/year-end/{last_year}/reopen", {"reason": ""}, expect=400)
re = call("POST", f"{A}/year-end/{last_year}/reopen", {"reason": "Auditor's adjustment"})
assert not re["closed"] and re["history"][0]["status"] == "Reopened"
re2 = r2(sum(r["credit"] - r["debit"] for r in tb(None, end)["rows"] if r["code"] == "3020"))
assert re2 == re0, (re2, re0)
journal(datetime.date(last_year, 12, 20), "Audit adjustment", "6100", "1020", 100)
again = call("POST", f"{A}/year-end/{last_year}/close")
assert again["closed"] and r2(again["history"][0]["netProfit"]) == r2(expected - 100), again["history"]
tbal = tb()
assert r2(tbal["totalDebit"]) == r2(tbal["totalCredit"])
print("statements smoke test passed")

import os, runpy
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-crm.py"), run_name="__main__")
