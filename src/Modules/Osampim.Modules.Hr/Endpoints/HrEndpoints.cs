using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Hr.Domain;
using Osampim.Modules.Hr.Dtos;
using Osampim.Modules.Hr.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Hr.Endpoints;

public static class HrEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/hr").WithTags("HR");
        string V = Permissions.HrView, M = Permissions.EmployeesManage;

        g.MapGet("/settings", async (EmployeeService s, CancellationToken ct) => Results.Ok(await s.SettingsAsync(ct))).RequireAuthorization(V);

        // Employees
        g.MapGet("/employees", async (string? search, string? department, EmployeeStatus? status, EmployeeService s, CancellationToken ct) => Results.Ok(await s.ListAsync(search, department, status, ct))).RequireAuthorization(V);
        g.MapGet("/employees/{id:guid}", async (Guid id, EmployeeService s, CancellationToken ct) => (await s.GetAsync(id, ct)).ToHttp()).RequireAuthorization(V);
        g.MapPost("/employees", async (SaveEmployeeRequest r, EmployeeService s, CancellationToken ct) => (await s.SaveAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/employees/{id:guid}", async (Guid id, SaveEmployeeRequest r, EmployeeService s, CancellationToken ct) => (await s.SaveAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/employees/{id:guid}/pin", async (Guid id, SetPinRequest r, EmployeeService s, CancellationToken ct) => (await s.SetPinAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/employees/{id:guid}/badge", async (Guid id, EmployeeService s, CancellationToken ct) => (await s.NewBadgeAsync(id, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/employees/{id:guid}/terminate", async (Guid id, TerminateRequest r, EmployeeService s, CancellationToken ct) => (await s.TerminateAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/employees/{id:guid}/reinstate", async (Guid id, EmployeeService s, CancellationToken ct) => (await s.ReinstateAsync(id, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/employees/{id:guid}/structure", async (Guid id, ApplyStructureRequest r, EmployeeService s, CancellationToken ct) => (await s.ApplyStructureAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/employees/{id:guid}/leave-balances", async (Guid id, int? year, LeaveService s, HrContext c, CancellationToken ct) => Results.Ok(await s.BalancesAsync(id, year ?? c.Today.Year, ct))).RequireAuthorization(V);

        // Setup
        g.MapGet("/components", async (EmployeeService s, CancellationToken ct) => Results.Ok(await s.ComponentsAsync(ct))).RequireAuthorization(V);
        g.MapPost("/components", async (SaveComponentRequest r, EmployeeService s, CancellationToken ct) => (await s.SaveComponentAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/components/{id:guid}", async (Guid id, SaveComponentRequest r, EmployeeService s, CancellationToken ct) => (await s.SaveComponentAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/structures", async (EmployeeService s, CancellationToken ct) => Results.Ok(await s.StructuresAsync(ct))).RequireAuthorization(V);
        g.MapPost("/structures", async (SaveStructureRequest r, EmployeeService s, CancellationToken ct) => (await s.SaveStructureAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/structures/{id:guid}", async (Guid id, SaveStructureRequest r, EmployeeService s, CancellationToken ct) => (await s.SaveStructureAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/shifts", async (EmployeeService s, CancellationToken ct) => Results.Ok(await s.ShiftsAsync(ct))).RequireAuthorization(V);
        g.MapPost("/shifts", async (SaveShiftRequest r, EmployeeService s, CancellationToken ct) => (await s.SaveShiftAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.RostersManage);
        g.MapPut("/shifts/{id:guid}", async (Guid id, SaveShiftRequest r, EmployeeService s, CancellationToken ct) => (await s.SaveShiftAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.RostersManage);
        g.MapGet("/holidays", async (int? year, EmployeeService s, HrContext c, CancellationToken ct) => Results.Ok(await s.HolidaysAsync(year ?? c.Today.Year, ct))).RequireAuthorization(V);
        g.MapPost("/holidays", async (SaveHolidayRequest r, EmployeeService s, CancellationToken ct) => (await s.AddHolidayAsync(r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapDelete("/holidays/{id:guid}", async (Guid id, EmployeeService s, CancellationToken ct) => (await s.DeleteHolidayAsync(id, ct)).ToHttp()).RequireAuthorization(M);
        g.MapGet("/leave-types", async (EmployeeService s, CancellationToken ct) => Results.Ok(await s.LeaveTypesAsync(ct))).RequireAuthorization(Permissions.HrSelfService);
        g.MapPost("/leave-types", async (SaveLeaveTypeRequest r, EmployeeService s, CancellationToken ct) => (await s.SaveLeaveTypeAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/leave-types/{id:guid}", async (Guid id, SaveLeaveTypeRequest r, EmployeeService s, CancellationToken ct) => (await s.SaveLeaveTypeAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);

        // Attendance and rosters
        g.MapPost("/clock", async (ClockRequest r, AttendanceService s, CancellationToken ct) => (await s.ClockAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.AttendanceClock);
        g.MapGet("/attendance", async (DateOnly from, DateOnly to, Guid? employeeId, AttendanceService s, CancellationToken ct) => Results.Ok(await s.ListAsync(from, to, employeeId, ct))).RequireAuthorization(V);
        g.MapGet("/attendance/summary", async (DateOnly from, DateOnly to, AttendanceService s, CancellationToken ct) => Results.Ok(await s.SummaryAsync(from, to, ct))).RequireAuthorization(V);
        g.MapPost("/attendance", async (SaveAttendanceRequest r, AttendanceService s, CancellationToken ct) => (await s.SaveAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.AttendanceManage);
        g.MapPost("/attendance/{id:guid}/overtime", async (Guid id, DecisionRequest r, AttendanceService s, CancellationToken ct) => (await s.ApproveOvertimeAsync(id, r.Approve, ct)).ToHttp()).RequireAuthorization(Permissions.AttendanceManage);
        g.MapPost("/attendance/import", async (ImportPunchesRequest r, AttendanceService s, CancellationToken ct) => Results.Ok(await s.ImportAsync(r, ct))).RequireAuthorization(Permissions.AttendanceManage);
        g.MapGet("/roster", async (DateOnly from, DateOnly? to, string? department, AttendanceService s, CancellationToken ct) => Results.Ok(await s.RosterAsync(from, to ?? from.AddDays(6), department, ct))).RequireAuthorization(V);
        g.MapPut("/roster", async (SaveRosterRequest r, AttendanceService s, CancellationToken ct) => (await s.SaveRosterAsync(r, ct)).ToHttp(n => Results.Ok(new { saved = n }))).RequireAuthorization(Permissions.RostersManage);
        g.MapPost("/roster/copy", async (CopyRosterRequest r, AttendanceService s, CancellationToken ct) => (await s.CopyWeekAsync(r, ct)).ToHttp(n => Results.Ok(new { saved = n }))).RequireAuthorization(Permissions.RostersManage);

        // Leave
        g.MapGet("/leave", async (LeaveStatus? status, Guid? employeeId, int? year, LeaveService s, CancellationToken ct) => Results.Ok(await s.ListAsync(status, employeeId, year, ct))).RequireAuthorization(V);
        g.MapPost("/leave", async (CreateLeaveRequest r, LeaveService s, CancellationToken ct) =>
            r.EmployeeId is { } eid ? (await s.RequestAsync(r, eid, ct)).ToHttp() : Results.BadRequest(new { detail = "Choose the employee." })).RequireAuthorization(Permissions.LeaveApprove);
        g.MapPost("/leave/{id:guid}/decide", async (Guid id, DecisionRequest r, LeaveService s, CancellationToken ct) => (await s.DecideAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.LeaveApprove);
        g.MapPost("/leave/{id:guid}/cancel", async (Guid id, LeaveService s, CancellationToken ct) => (await s.CancelAsync(id, null, ct)).ToHttp()).RequireAuthorization(Permissions.LeaveApprove);

        // Payroll, loans, meals
        g.MapGet("/payroll", async (int? year, PayrollService s, CancellationToken ct) => Results.Ok(await s.RunsAsync(year, ct))).RequireAuthorization(Permissions.PayrollView);
        g.MapGet("/payroll/{id:guid}", async (Guid id, PayrollService s, CancellationToken ct) => (await s.RunAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.PayrollView);
        g.MapPost("/payroll", async (PrepareRunRequest r, PayrollService s, CancellationToken ct) => (await s.PrepareAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.PayrollRun);
        g.MapDelete("/payroll/{id:guid}", async (Guid id, PayrollService s, CancellationToken ct) => (await s.DeleteDraftAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.PayrollRun);
        g.MapPost("/payroll/{id:guid}/approve", async (Guid id, PayrollService s, CancellationToken ct) => (await s.ApproveAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.PayrollApprove);
        g.MapPost("/payroll/{id:guid}/pay", async (Guid id, PayRunRequest r, PayrollService s, CancellationToken ct) => (await s.PayAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.PayrollPay);
        g.MapGet("/loans", async (LoanStatus? status, Guid? employeeId, PayrollService s, CancellationToken ct) => Results.Ok(await s.LoansAsync(status, employeeId, ct))).RequireAuthorization(Permissions.PayrollView);
        g.MapPost("/loans", async (CreateLoanRequest r, PayrollService s, CancellationToken ct) =>
            r.EmployeeId is { } eid ? (await s.RequestLoanAsync(r, eid, ct)).ToHttp() : Results.BadRequest(new { detail = "Choose the employee." })).RequireAuthorization(Permissions.PayrollRun);
        g.MapPost("/loans/{id:guid}/decide", async (Guid id, DecideLoanRequest r, PayrollService s, CancellationToken ct) => (await s.DecideLoanAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.PayrollApprove);
        g.MapGet("/meals", async (DateOnly from, DateOnly to, Guid? employeeId, PayrollService s, CancellationToken ct) => Results.Ok(await s.MealsAsync(from, to, employeeId, ct))).RequireAuthorization(V);
        g.MapPost("/meals", async (RecordMealRequest r, PayrollService s, CancellationToken ct) => (await s.RecordMealAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.AttendanceClock);

        // Appraisals
        g.MapGet("/appraisals", async (Guid? employeeId, PeopleService s, CancellationToken ct) => Results.Ok(await s.AppraisalsAsync(employeeId, false, ct))).RequireAuthorization(M);
        g.MapPost("/appraisals", async (SaveAppraisalRequest r, PeopleService s, CancellationToken ct) => (await s.SaveAppraisalAsync(null, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPut("/appraisals/{id:guid}", async (Guid id, SaveAppraisalRequest r, PeopleService s, CancellationToken ct) => (await s.SaveAppraisalAsync(id, r, ct)).ToHttp()).RequireAuthorization(M);
        g.MapPost("/appraisals/{id:guid}/share", async (Guid id, PeopleService s, CancellationToken ct) => (await s.ShareAppraisalAsync(id, ct)).ToHttp()).RequireAuthorization(M);

        // Self service
        string S = Permissions.HrSelfService;
        g.MapGet("/me", async (PeopleService s, CancellationToken ct) => (await s.MeDtoAsync(ct)).ToHttp()).RequireAuthorization(S);
        // Sprint 4.4: notice board, shift swaps, details changes
        g.MapGet("/me/portal", async (StaffPortalService s, CancellationToken ct) => (await s.MineAsync(ct)).ToHttp()).RequireAuthorization(S);
        g.MapPost("/me/notices/{id:guid}/read", async (Guid id, bool? acknowledge, StaffPortalService s, CancellationToken ct) => (await s.ReadAsync(id, acknowledge == true, ct)).ToHttp()).RequireAuthorization(S);
        g.MapPost("/me/swaps", async (CreateSwapRequest r, StaffPortalService s, CancellationToken ct) => (await s.RequestSwapAsync(r, ct)).ToHttp()).RequireAuthorization(S);
        g.MapPost("/me/swaps/{id:guid}/{action:regex(^(accept|decline|cancel)$)}", async (Guid id, string action, StaffPortalService s, CancellationToken ct) => (await s.AnswerSwapAsync(id, action, ct)).ToHttp()).RequireAuthorization(S);
        g.MapPost("/me/profile-changes", async (CreateProfileChangeRequest r, StaffPortalService s, CancellationToken ct) => (await s.RequestChangeAsync(r, ct)).ToHttp()).RequireAuthorization(S);
        g.MapPost("/me/profile-changes/{id:guid}/cancel", async (Guid id, StaffPortalService s, CancellationToken ct) => (await s.CancelChangeAsync(id, ct)).ToHttp()).RequireAuthorization(S);
        g.MapGet("/notices", async (StaffPortalService s, CancellationToken ct) => Results.Ok(await s.ListAsync(ct))).RequireAuthorization(Permissions.AnnouncementsManage);
        g.MapGet("/notices/{id:guid}/readers", async (Guid id, StaffPortalService s, CancellationToken ct) => Results.Ok(await s.ReadersAsync(id, ct))).RequireAuthorization(Permissions.AnnouncementsManage);
        g.MapPost("/notices", async (SaveAnnouncementRequest r, StaffPortalService s, CancellationToken ct) => (await s.SaveAnnouncementAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.AnnouncementsManage);
        g.MapPut("/notices/{id:guid}", async (Guid id, SaveAnnouncementRequest r, StaffPortalService s, CancellationToken ct) => (await s.SaveAnnouncementAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.AnnouncementsManage);
        g.MapDelete("/notices/{id:guid}", async (Guid id, StaffPortalService s, CancellationToken ct) => (await s.DeleteAnnouncementAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.AnnouncementsManage);
        g.MapGet("/swaps", async (string? status, StaffPortalService s, CancellationToken ct) => Results.Ok(await s.SwapsAsync(status, ct))).RequireAuthorization(Permissions.RostersManage);
        g.MapPost("/swaps/{id:guid}/decide", async (Guid id, DecisionRequest r, StaffPortalService s, CancellationToken ct) => (await s.DecideSwapAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.RostersManage);
        g.MapGet("/profile-changes", async (string? status, StaffPortalService s, CancellationToken ct) => Results.Ok(await s.ChangesAsync(status, ct))).RequireAuthorization(Permissions.EmployeesManage);
        g.MapPost("/profile-changes/{id:guid}/decide", async (Guid id, DecisionRequest r, StaffPortalService s, CancellationToken ct) => (await s.DecideChangeAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.EmployeesManage);
        g.MapPost("/me/clock", async (PeopleService s, CancellationToken ct) => (await s.ClockAsync(ct)).ToHttp()).RequireAuthorization(Permissions.AttendanceClock);
        g.MapPost("/me/leave", async (CreateLeaveRequest r, PeopleService s, CancellationToken ct) => (await s.RequestLeaveAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.LeaveRequest);
        g.MapPost("/me/leave/{id:guid}/cancel", async (Guid id, PeopleService s, CancellationToken ct) => (await s.CancelLeaveAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.LeaveRequest);
        g.MapPost("/me/loans", async (CreateLoanRequest r, PeopleService s, CancellationToken ct) => (await s.RequestLoanAsync(r, ct)).ToHttp()).RequireAuthorization(S);
        g.MapPost("/me/appraisals/{id:guid}/acknowledge", async (Guid id, AcknowledgeRequest r, PeopleService s, CancellationToken ct) => (await s.AcknowledgeAsync(id, r, ct)).ToHttp()).RequireAuthorization(S);
    }
}
