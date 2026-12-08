"""CI smoke test for HR & payroll (Sprint 3.3): employees with pay items, PIN and badge clocking, roster lateness and overtime from a manager's record, biometric import,
leave through the self-service portal with second-person approval, a staff loan, staff meals beyond the allowance, payroll prepared, approved by someone else (PAYE, SSNIT,
overtime, loan and meal recovery checked against the GRA bands), locked attendance, payment, payslips and appraisal in the portal, and the books still balancing."""
import json, sys, uuid, datetime, urllib.request, urllib.error
from decimal import Decimal as D, ROUND_HALF_UP

API = "http://localhost:5000/api"
TOKEN = sys.argv[1]
U = lambda: str(uuid.uuid4())
today = datetime.date.today()
d = today - datetime.timedelta(days=1)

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

def r2(x): return D(x).quantize(D("0.01"), rounding=ROUND_HALF_UP)
def paye(x):
    tax, left = D(0), D(x)
    for w, rate in [(490, 0), (110, 5), (130, 10), (D("3166.67"), D("17.5")), (16000, 25), (30520, 30), (10**12, 35)]:
        s = min(left, D(w)); tax += s * D(rate) / 100; left -= s
        if left <= 0: break
    return r2(tax)

def user(name, role):
    u = f"smoke.{name}" + U()[:6]
    call("POST", "/users", {"username": u, "fullName": f"Smoke {name.title()}", "password": "Smoke@12345", "pin": None, "email": None, "phone": None, "branchId": None,
                            "allowedOutletIds": None, "roles": [role], "mustChangePassword": False})
    me = call("POST", "/auth/login", {"username": u, "password": "Smoke@12345"}, token="-")
    return me["accessToken"], me["user"]["id"]

H = "/hr"
s = call("GET", f"{H}/settings")
assert s["ssnitEmployeePercent"] == 5.5 and s["payeBands"].startswith("490:0"), s
gm, _ = user("hrgm", "General Manager")
chef, chef_id = user("cook", "Chef")
comp = {c["code"]: c["id"] for c in call("GET", f"{H}/components")}
bank = next(a for a in call("GET", "/procurement/accounts") if a["code"] == "1020")["id"]

def emp(**kw):
    base = {"firstName": "Ama", "lastName": "Owusu", "otherNames": None, "gender": "Female", "dateOfBirth": "1994-03-02", "phone": "0244000111", "email": None, "address": "Dansoman",
            "emergencyContact": None, "ghanaCard": None, "ssnitNumber": "C123456789012", "department": "Kitchen", "position": "Cook", "employmentType": "Permanent",
            "hireDate": "2025-01-06", "basicSalary": 4000, "hourlyRate": 0, "payMethod": "Bank", "bankName": "GCB", "bankAccount": "1011223344", "momoNumber": None,
            "ssnitExempt": False, "nonResident": False, "annualLeaveDays": None, "userId": None, "payItems": []}
    base.update(kw); return base

call("POST", f"{H}/employees", emp(employmentType="Casual", basicSalary=0, hourlyRate=0), expect=400)
call("POST", f"{H}/employees", emp(bankAccount=None), expect=400)
a = call("POST", f"{H}/employees", emp(ghanaCard="GHA-712345678-9", userId=chef_id, payItems=[{"componentId": comp["TRANS"], "amount": 300, "percent": 0},
                                                                                         {"componentId": comp["WELF"], "amount": 50, "percent": 0}]))
call("POST", f"{H}/employees", emp(firstName="Kofi", ghanaCard="GHA-712345678-9"), expect=409)
b = call("POST", f"{H}/employees", emp(firstName="Yaw", lastName="Mensah", gender="Male", position="Kitchen porter", employmentType="Casual", basicSalary=0, hourlyRate=15,
                                       payMethod="MobileMoney", bankName=None, bankAccount=None, momoNumber="0551234567", ssnitNumber=None))
assert a["annualLeaveDays"] == 15 and a["qrToken"] and not a["hasPin"]
a = call("POST", f"{H}/employees/{a['id']}/pin", {"pin": "4321"})
call("POST", f"{H}/employees/{a['id']}/pin", {"pin": "12"}, expect=400)
print("employees", a["number"], b["number"])

# Roster and a manager's record: 25 minutes late, 90 minutes over the shift (approved)
shifts = {x["code"]: x for x in call("GET", f"{H}/shifts")}
call("PUT", f"{H}/roster", {"cells": [{"employeeId": a["id"], "date": d.isoformat(), "shiftTypeId": shifts["OFF"]["id"], "note": None}], "clear": False})
ro = call("GET", f"{H}/roster?from={d.isoformat()}")
assert any(c["employeeId"] == a["id"] and c["shiftTypeId"] == shifts["OFF"]["id"] for c in ro["cells"])
t = lambda h, m: f"{d.isoformat()}T{h:02d}:{m:02d}:00+00:00"
call("POST", f"{H}/attendance", {"id": U(), "employeeId": a["id"], "clockIn": t(8, 25), "clockOut": t(18, 30), "reason": ""}, expect=400)
rec = call("POST", f"{H}/attendance", {"id": U(), "employeeId": a["id"], "clockIn": t(8, 25), "clockOut": t(18, 30), "reason": "Biometric reader was down"})
assert rec["lateMinutes"] == 25 and rec["workedMinutes"] == 545 and rec["overtimeMinutes"] == 90, rec
rec = call("POST", f"{H}/attendance/{rec['id']}/overtime", {"approve": True, "note": None}, token=gm)
assert rec["overtimeApproved"]
brec = call("POST", f"{H}/attendance", {"id": U(), "employeeId": b["id"], "clockIn": t(9, 0), "clockOut": t(14, 0), "reason": "Casual shift from the paper register"})
assert brec["workedMinutes"] == 300

# Clocking: wrong PIN, PIN, too soon, badge; biometric import
call("POST", f"{H}/clock", {"employeeNumber": a["number"], "pin": "0000", "qrToken": None}, expect=400)
c1 = call("POST", f"{H}/clock", {"employeeNumber": a["number"].lower(), "pin": "4321", "qrToken": None})
assert c1["action"] == "in"
call("POST", f"{H}/clock", {"employeeNumber": a["number"], "pin": "4321", "qrToken": None}, expect=409)
c2 = call("POST", f"{H}/clock", {"employeeNumber": None, "pin": None, "qrToken": b["qrToken"]})
assert c2["action"] == "in" and c2["employeeName"] == "Yaw Mensah"
imp = call("POST", f"{H}/attendance/import", {"punches": [{"employeeNumber": a["number"], "at": f"{d.isoformat()}T08:01:00"}, {"employeeNumber": a["number"], "at": f"{d.isoformat()}T17:02:00"},
                                                          {"employeeNumber": "EMP-999999", "at": f"{d.isoformat()}T08:00:00"}]})
assert imp["records"] == 0 and imp["skipped"] == 1 and imp["unknown"] == ["EMP-999999"], imp
summ = next(x for x in call("GET", f"{H}/attendance/summary?from={d.isoformat()}&to={d.isoformat()}") if x["employeeId"] == a["id"])
assert summ["lateDays"] == 1 and summ["approvedOvertimeHours"] == 1.5, summ
print("attendance: late", rec["lateMinutes"], "min, overtime approved; clock-in", c1["employeeName"], "and badge", c2["employeeName"])

# Leave through the portal: over the balance refused; approved by someone else
types = {x["code"]: x["id"] for x in call("GET", f"{H}/leave-types", token=chef)}
nxt = today + datetime.timedelta(days=(7 - today.weekday()) % 7 + 7)
call("POST", f"{H}/me/leave", {"id": U(), "employeeId": None, "leaveTypeId": types["ANNUAL"], "from": nxt.isoformat(), "to": (nxt + datetime.timedelta(days=60)).isoformat(), "reason": "Long trip"}, token=chef, expect=400)
lv = call("POST", f"{H}/me/leave", {"id": U(), "employeeId": None, "leaveTypeId": types["ANNUAL"], "from": nxt.isoformat(), "to": (nxt + datetime.timedelta(days=1)).isoformat(),
                                    "reason": "Family funeral in Kumasi"}, token=chef)
call("POST", f"{H}/me/leave", {"id": U(), "employeeId": None, "leaveTypeId": types["SICK"], "from": nxt.isoformat(), "to": nxt.isoformat(), "reason": "x"}, token=chef, expect=409)
call("POST", f"{H}/leave/{lv['id']}/decide", {"approve": True, "note": None}, token=chef, expect=403)
lv = call("POST", f"{H}/leave/{lv['id']}/decide", {"approve": True, "note": "Condolences"}, token=gm)
assert lv["status"] == "Approved" and lv["days"] >= 1
print("leave", lv["days"], "day(s) approved by", lv["decidedByName"])

# A staff loan asked for in the portal, paid out on approval
ln = call("POST", f"{H}/me/loans", {"id": U(), "employeeId": None, "kind": "Loan", "amount": 1200, "instalment": 400, "startPeriod": d.year * 100 + d.month, "reason": "School fees"}, token=chef)
call("POST", f"{H}/loans/{ln['id']}/decide", {"approve": True, "note": None, "paidFromAccountId": None}, expect=400)
ln = call("POST", f"{H}/loans/{ln['id']}/decide", {"approve": True, "note": None, "paidFromAccountId": bank})
assert ln["status"] == "Active" and ln["balance"] == 1200
assert call("GET", "/accounting/journals?source=StaffLoan")["total"] >= 1

# Staff meals: the first is free, the second is charged; the same meal twice is refused
m1 = call("POST", f"{H}/meals", {"id": U(), "employeeId": None, "employeeNumber": a["number"], "qrToken": None, "meal": "Lunch", "note": None})
m2 = call("POST", f"{H}/meals", {"id": U(), "employeeId": None, "employeeNumber": None, "qrToken": a["qrToken"], "meal": "Supper", "note": None})
call("POST", f"{H}/meals", {"id": U(), "employeeId": a["id"], "employeeNumber": None, "qrToken": None, "meal": "Lunch", "note": None}, expect=409)
assert not m1["charged"] and m2["charged"] and m2["value"] == 25

# Payroll for the month of the attendance record
run = call("POST", f"{H}/payroll", {"year": d.year, "month": d.month})
slip = next(p for p in run["payslips"] if p["employeeId"] == a["id"])
ot = r2(D(4000) / D(176) * D("1.5") * D("1.5"))
gross = D(4300) + ot
meals = D(25) if today.month == d.month else D(0)
exp_paye = paye(gross - D(220))
assert D(str(slip["overtime"])) == ot and D(str(slip["gross"])) == gross, (slip["overtime"], slip["gross"])
assert slip["ssnitEmployee"] == 220 and slip["ssnitEmployer"] == 520 and D(str(slip["paye"])) == exp_paye, (slip["paye"], exp_paye)
assert slip["loanDeductions"] == 400 and D(str(slip["otherDeductions"])) == D(50) + meals, slip
assert D(str(slip["net"])) == gross - 220 - exp_paye - 50 - meals - 400, slip["net"]
cas = next(p for p in run["payslips"] if p["employeeId"] == b["id"])
assert cas["basic"] == 75 and cas["ssnitEmployee"] == 4.13 and cas["hoursWorked"] == 5, cas
call("POST", f"{H}/payroll/{run['id']}/approve", expect=403)
run = call("POST", f"{H}/payroll/{run['id']}/approve", token=gm)
assert run["status"] == "Approved" and run["journalId"]
assert call("GET", f"{H}/loans?employeeId={a['id']}")[0]["balance"] == 800
call("POST", f"{H}/attendance", {"id": rec["id"], "employeeId": a["id"], "clockIn": t(8, 0), "clockOut": t(17, 0), "reason": "late fix"}, expect=409)
call("POST", f"{H}/payroll", {"year": d.year, "month": d.month}, expect=409)
call("POST", f"{H}/payroll/{run['id']}/pay", {"paidFromAccountId": bank, "date": None}, token=gm, expect=403)
run = call("POST", f"{H}/payroll/{run['id']}/pay", {"paidFromAccountId": bank, "date": None})
assert run["status"] == "Paid"
print("payroll", f"{d.year}-{d.month:02d}", "gross", run["gross"], "PAYE", run["paye"], "net", run["net"], "— approved by", run["approvedByName"], "and paid")

# Appraisal shared and acknowledged; the portal shows payslip, loan and leave
ap = call("POST", f"{H}/appraisals", {"employeeId": a["id"], "period": f"{today.year} year-end", "date": None, "strengths": "Fast on the line", "improvements": "Timekeeping",
                                      "goals": "Train a junior cook", "scores": [{"criterion": "Quality", "score": 5, "comment": None}, {"criterion": "Punctuality", "score": 2, "comment": "Late in December"}]})
assert ap["overallScore"] == 3.5
call("POST", f"{H}/appraisals/{ap['id']}/share")
me = call("GET", f"{H}/me", token=chef)
assert me["employee"]["id"] == a["id"] and len(me["payslips"]) == 1 and me["loans"][0]["balance"] == 800 and len(me["appraisals"]) == 1, me.keys()
annual = next(x for x in me["leave"] if x["code"] == "ANNUAL")
assert annual["taken"] == lv["days"], annual
ack = call("POST", f"{H}/me/appraisals/{ap['id']}/acknowledge", {"comment": "Will work on timekeeping"}, token=chef)
assert ack["status"] == "Acknowledged"
call("GET", f"{H}/me", token=gm, expect=404)

tb = call("GET", "/accounting/reports/trial-balance")
assert round(tb["totalDebit"], 2) == round(tb["totalCredit"], 2)
sal = next((r for r in tb["rows"] if r["code"] == "2500"), None)
assert sal is None or round(sal["credit"] - sal["debit"], 2) == 0, sal     # net pay owed was cleared by the payment
print("hr smoke test passed")

import os, runpy
runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "smoke-vendors.py"), run_name="__main__")
