using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Osampim.Modules.Accounting.Domain;
using Osampim.Modules.Accounting.Dtos;
using Osampim.Modules.Accounting.Services;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Accounting.Endpoints;

public static class AccountingEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/accounting").WithTags("Accounting");
        string V = Permissions.AccountingView;

        // Chart and posting map
        g.MapGet("/accounts", async (ChartService s, CancellationToken ct) => Results.Ok(await s.AccountsAsync(ct))).RequireAuthorization(V);
        g.MapPost("/accounts", async (SaveAccountRequest r, ChartService s, CancellationToken ct) => (await s.SaveAccountAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.ChartManage);
        g.MapPut("/accounts/{id:guid}", async (Guid id, SaveAccountRequest r, ChartService s, CancellationToken ct) => (await s.SaveAccountAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.ChartManage);
        g.MapGet("/mappings", async (ChartService s, CancellationToken ct) => Results.Ok(await s.MappingsAsync(ct))).RequireAuthorization(V);
        g.MapPut("/mappings", async (SaveMappingsRequest r, ChartService s, CancellationToken ct) => (await s.SaveMappingsAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.ChartManage);

        // Journals
        g.MapGet("/journals", async (DateOnly? from, DateOnly? to, string? source, JournalStatus? status, string? search, int? page, int? pageSize, LedgerService s, CancellationToken ct) =>
            Results.Ok(await s.ListAsync(from, to, source, status, search, page ?? 1, pageSize ?? 50, ct))).RequireAuthorization(V);
        g.MapGet("/journals/{id:guid}", async (Guid id, LedgerService s, CancellationToken ct) => await s.GetAsync(id, ct) is { } j ? Results.Ok(j) : Results.NotFound()).RequireAuthorization(V);
        g.MapPost("/journals", async (SaveJournalRequest r, LedgerService s, CancellationToken ct) => (await s.SaveDraftAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.JournalPost);
        g.MapPut("/journals/{id:guid}", async (Guid id, SaveJournalRequest r, LedgerService s, CancellationToken ct) => (await s.SaveDraftAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.JournalPost);
        g.MapDelete("/journals/{id:guid}", async (Guid id, LedgerService s, CancellationToken ct) => (await s.DeleteDraftAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.JournalPost);
        g.MapPost("/journals/{id:guid}/post", async (Guid id, LedgerService s, CancellationToken ct) => (await s.PostDraftAsync(id, ct)).ToHttp()).RequireAuthorization(Permissions.JournalApprove);
        g.MapPost("/journals/{id:guid}/reverse", async (Guid id, ReverseRequest r, LedgerService s, CancellationToken ct) => (await s.ReverseAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.JournalApprove);
        g.MapPost("/auto-post", async (AutoPostService s, CancellationToken ct) => { var (n, notes) = await s.RunAsync(ct); return Results.Ok(new AutoPostResult(n, notes)); }).RequireAuthorization(Permissions.JournalPost);

        // Periods
        g.MapGet("/periods", async (LedgerService s, CancellationToken ct) => Results.Ok(await s.PeriodsAsync(ct))).RequireAuthorization(V);
        g.MapPut("/periods/{year:int}/{month:int}", async (int year, int month, LockPeriodRequest r, LedgerService s, CancellationToken ct) => (await s.SetLockAsync(year, month, r, ct)).ToHttp())
            .RequireAuthorization(Permissions.PeriodsManage);

        // Reports
        g.MapGet("/reports/tax-return", async (int year, int month, ChartService s, CancellationToken ct) =>
            year is < 2000 or > 2100 || month is < 1 or > 12 ? Results.Problem("Choose a month.", statusCode: 400) : Results.Ok(await s.TaxReturnAsync(year, month, ct))).RequireAuthorization(V);
        g.MapGet("/reports/trial-balance", async (DateOnly? from, DateOnly? to, ChartService s, LedgerService l, CancellationToken ct) => Results.Ok(await s.TrialBalanceAsync(from, to ?? l.Today, ct))).RequireAuthorization(V);
        g.MapGet("/reports/ledger/{accountId:guid}", async (Guid accountId, DateOnly? from, DateOnly? to, ChartService s, LedgerService l, CancellationToken ct) =>
            (await s.AccountLedgerAsync(accountId, from ?? new DateOnly(l.Today.Year, l.Today.Month, 1), to ?? l.Today, ct)).ToHttp()).RequireAuthorization(V);
        g.MapGet("/reports/receivables", async (DateOnly? asOf, ChartService s, CancellationToken ct) => Results.Ok(await s.ReceivablesAsync(asOf, ct))).RequireAuthorization(V);
        g.MapGet("/reports/payables", async (DateOnly? asOf, ChartService s, CancellationToken ct) => Results.Ok(await s.PayablesAsync(asOf, ct))).RequireAuthorization(V);
        // Financial statements, cost centres, budgets, year-end (Sprint 3.6)
        string SV = Permissions.StatementsView;
        g.MapGet("/statements/income", async (DateOnly from, DateOnly to, string? compare, Guid? costCentreId, bool? budget, StatementService s, CancellationToken ct) =>
            Results.Ok(await s.IncomeStatementAsync(from, to, compare, costCentreId, budget ?? false, ct))).RequireAuthorization(SV);
        g.MapGet("/statements/balance-sheet", async (DateOnly asOf, DateOnly? compareAsOf, StatementService s, CancellationToken ct) =>
            Results.Ok(await s.BalanceSheetAsync(asOf, compareAsOf, ct))).RequireAuthorization(SV);
        g.MapGet("/statements/cash-flow", async (DateOnly from, DateOnly to, StatementService s, CancellationToken ct) => Results.Ok(await s.CashFlowAsync(from, to, ct))).RequireAuthorization(SV);
        g.MapGet("/statements/departments", async (DateOnly from, DateOnly to, StatementService s, CancellationToken ct) => Results.Ok(await s.DepartmentsAsync(from, to, ct))).RequireAuthorization(SV);
        g.MapGet("/cost-centres", async (BudgetService s, CancellationToken ct) => Results.Ok(await s.CentresAsync(ct))).RequireAuthorization(V);
        g.MapPost("/cost-centres", async (SaveCostCentreRequest r, BudgetService s, CancellationToken ct) => (await s.SaveCentreAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.ChartManage);
        g.MapPut("/cost-centres/{id:guid}", async (Guid id, SaveCostCentreRequest r, BudgetService s, CancellationToken ct) => (await s.SaveCentreAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.ChartManage);
        g.MapGet("/budgets", async (int year, Guid? costCentreId, BudgetService s, CancellationToken ct) => Results.Ok(await s.BudgetAsync(year, costCentreId, ct))).RequireAuthorization(SV);
        g.MapPut("/budgets", async (SaveBudgetRequest r, BudgetService s, CancellationToken ct) => (await s.SaveBudgetAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.BudgetsManage);
        g.MapPost("/budgets/seed", async (SeedBudgetRequest r, BudgetService s, CancellationToken ct) => (await s.SeedAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.BudgetsManage);
        g.MapGet("/year-end", async (YearEndService s, CancellationToken ct) => Results.Ok(await s.YearsAsync(ct))).RequireAuthorization(Permissions.PeriodsManage);
        g.MapPost("/year-end/{year:int}/close", async (int year, YearEndService s, CancellationToken ct) => (await s.CloseAsync(year, ct)).ToHttp()).RequireAuthorization(Permissions.PeriodsManage);
        g.MapPost("/year-end/{year:int}/reopen", async (int year, ReopenYearRequest r, YearEndService s, CancellationToken ct) => (await s.ReopenAsync(year, r, ct)).ToHttp()).RequireAuthorization(Permissions.PeriodsManage);

        // Payables
        g.MapGet("/suppliers", async (PayablesService s, CancellationToken ct) => Results.Ok(await s.SuppliersAsync(ct))).RequireAuthorization(V);
        g.MapPost("/suppliers", async (SaveSupplierRequest r, PayablesService s, CancellationToken ct) => (await s.SaveSupplierAsync(null, r, ct)).ToHttp()).RequireAuthorization(Permissions.ExpenseCreate);
        g.MapPut("/suppliers/{id:guid}", async (Guid id, SaveSupplierRequest r, PayablesService s, CancellationToken ct) => (await s.SaveSupplierAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.ExpenseCreate);
        g.MapGet("/bills", async (Guid? supplierId, bool? open, PayablesService s, CancellationToken ct) => Results.Ok(await s.BillsAsync(supplierId, open ?? false, ct))).RequireAuthorization(V);
        g.MapPost("/bills", async (CreateBillRequest r, PayablesService s, CancellationToken ct) => (await s.CreateBillAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.ExpenseCreate);
        g.MapPost("/bills/{id:guid}/pay", async (Guid id, PayBillRequest r, PayablesService s, CancellationToken ct) => (await s.PayAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.ExpenseApprove);
        g.MapPost("/bills/{id:guid}/void", async (Guid id, VoidBillRequest r, PayablesService s, CancellationToken ct) => (await s.VoidAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.ExpenseApprove);

        // Petty cash
        g.MapGet("/petty-cash/funds", async (TreasuryService s, CancellationToken ct) => Results.Ok(await s.FundsAsync(ct))).RequireAuthorization(Permissions.PettyCash);
        g.MapGet("/petty-cash/vouchers", async (Guid? fundId, VoucherStatus? status, TreasuryService s, CancellationToken ct) => Results.Ok(await s.VouchersAsync(fundId, status, ct))).RequireAuthorization(Permissions.PettyCash);
        g.MapPost("/petty-cash/vouchers", async (CreateVoucherRequest r, TreasuryService s, CancellationToken ct) => (await s.CreateVoucherAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.PettyCash);
        g.MapPost("/petty-cash/vouchers/{id:guid}/decide", async (Guid id, DecideVoucherRequest r, TreasuryService s, CancellationToken ct) => (await s.DecideAsync(id, r, ct)).ToHttp()).RequireAuthorization(Permissions.ExpenseApprove);
        g.MapPost("/petty-cash/top-ups", async (TopUpRequest r, TreasuryService s, CancellationToken ct) => (await s.TopUpAsync(r, ct)).ToHttp()).RequireAuthorization(Permissions.PettyCash);

        // Bank reconciliation
        string B = Permissions.BankReconcile;
        g.MapGet("/bank/{id:guid}", async (Guid id, TreasuryService s, CancellationToken ct) => (await s.WorkspaceAsync(id, ct)).ToHttp()).RequireAuthorization(B);
        g.MapPost("/bank/{id:guid}/statement", async (Guid id, ImportStatementRequest r, TreasuryService s, CancellationToken ct) => (await s.ImportAsync(id, r, ct)).ToHttp(n => Results.Ok(new { added = n }))).RequireAuthorization(B);
        g.MapPost("/bank/{id:guid}/match", async (Guid id, MatchRequest r, TreasuryService s, CancellationToken ct) => (await s.MatchAsync(id, r, ct)).ToHttp()).RequireAuthorization(B);
        g.MapPost("/bank/{id:guid}/unmatch/{lineId:guid}", async (Guid id, Guid lineId, TreasuryService s, CancellationToken ct) => (await s.UnmatchAsync(id, lineId, ct)).ToHttp()).RequireAuthorization(B);
        g.MapPost("/bank/{id:guid}/auto-match", async (Guid id, TreasuryService s, CancellationToken ct) => (await s.AutoMatchAsync(id, ct)).ToHttp(n => Results.Ok(new { matched = n }))).RequireAuthorization(B);
        g.MapPost("/bank/{id:guid}/lines/{lineId:guid}/post", async (Guid id, Guid lineId, PostStatementLineRequest r, TreasuryService s, CancellationToken ct) =>
            (await s.PostStatementLineAsync(id, lineId, r, ct)).ToHttp()).RequireAuthorization(B);
        g.MapPost("/bank/{id:guid}/reconcile", async (Guid id, ReconcileRequest r, TreasuryService s, CancellationToken ct) => (await s.ReconcileAsync(id, r, ct)).ToHttp()).RequireAuthorization(B);
        g.MapGet("/bank/{id:guid}/reconciliations", async (Guid id, TreasuryService s, CancellationToken ct) => Results.Ok(await s.ReconciliationsAsync(id, ct))).RequireAuthorization(B);
    }
}
