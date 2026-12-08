using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Procurement.Domain;
using Osampim.Modules.Procurement.Dtos;
using Osampim.Modules.Procurement.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Procurement.Services;

/// <summary>Who, where and when for procurement services, the procurement settings and department budget checks.</summary>
public sealed class ProcurementContext
{
    private readonly ProcurementDbContext _db;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly IBranchDirectory _branches;
    private readonly ISettingsReader _settings;
    private readonly IUserDirectory _users;
    private string? _name;

    public ProcurementContext(ProcurementDbContext db, ICurrentUser user, IClock clock, IBranchDirectory branches, ISettingsReader settings, IUserDirectory users, INumberSequences numbers)
    {
        _db = db; _user = user; _clock = clock; _branches = branches; _settings = settings; _users = users; Numbers = numbers;
    }

    public INumberSequences Numbers { get; }
    public Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    public Guid? UserId => _user.UserId;
    public bool Has(string permission) => _user.Has(permission);
    public DateTimeOffset Now => _clock.UtcNow;
    public DateOnly Today => DateOnly.FromDateTime(_clock.Now.DateTime);
    public DateOnly LocalDate(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, _clock.TimeZone).DateTime);

    public async Task<Guid> BranchAsync(CancellationToken ct) =>
        _user.BranchId ?? (await _branches.GetDefaultAsync(ct))?.BranchId ?? throw new InvalidOperationException("No branch is set up.");

    public async Task<string> UserNameAsync(CancellationToken ct)
    {
        if (_name is not null) return _name;
        if (_user.UserId is { } id && (await _users.GetNamesAsync(new[] { id }, ct)).TryGetValue(id, out var n)) return _name = n;
        return _name = _user.Username ?? "System";
    }

    // ================= settings =================

    private async Task<string?> SettingAsync(string key, CancellationToken ct) => await _settings.GetAsync(_user.BranchId, key, ct);

    private async Task<decimal> NumberAsync(string key, decimal fallback, CancellationToken ct) =>
        decimal.TryParse(await SettingAsync(key, ct), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v >= 0 ? v : fallback;

    public async Task<ProcurementSettingsDto> SettingsAsync(CancellationToken ct)
    {
        var depts = (await SettingAsync("procurement.departments", ct) ?? "Kitchen,Bar,Housekeeping,Front Office,Maintenance,Administration")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var control = (await SettingAsync("procurement.budget_control", ct))?.Trim().ToLowerInvariant();
        return new ProcurementSettingsDto(depts, await NumberAsync("procurement.po_approval_limit", 5000m, ct), await NumberAsync("procurement.quotes_required_above", 10000m, ct),
            (int)await NumberAsync("procurement.min_quotes", 3m, ct), await NumberAsync("procurement.invoice_tolerance_percent", 2m, ct),
            await NumberAsync("procurement.default_tax_percent", 20m, ct), control is "block" or "off" ? control : "warn", await NumberAsync("procurement.over_receipt_percent", 0m, ct));
    }

    // ================= budgets =================

    /// <summary>
    /// Spending against the department's budget covering <paramref name="date"/> (a monthly budget if there is one, else the yearly one): approved requisitions not yet
    /// ordered and open orders not yet invoiced count as committed; posted invoices as spent. Amounts are before recoverable tax. Null when there is no budget.
    /// </summary>
    public async Task<BudgetCheckDto?> BudgetCheckAsync(string department, DateOnly date, decimal thisDocument, Guid? excludeRequisition, Guid? excludeOrder, CancellationToken ct)
    {
        var budgets = await _db.Budgets.AsNoTracking().Where(b => b.CompanyId == CompanyId && b.Year == date.Year && b.Department == department).ToListAsync(ct);
        var budget = budgets.FirstOrDefault(b => b.Month == date.Month) ?? budgets.FirstOrDefault(b => b.Month == null);
        if (budget is null) return null;
        var (committed, spent) = await UseAsync(budget, excludeRequisition, excludeOrder, ct);
        var use = ProcurementMath.Use(budget.Amount, committed, spent, thisDocument);
        return new BudgetCheckDto(department, budget.Year, budget.Month, budget.Amount, use.Committed, use.Spent, ProcurementMath.R2(thisDocument), use.Remaining, use.UsedPercent, use.Over);
    }

    public (DateOnly From, DateOnly To) Period(Budget b) => b.Month is { } m
        ? (new DateOnly(b.Year, m, 1), new DateOnly(b.Year, m, 1).AddMonths(1).AddDays(-1))
        : (new DateOnly(b.Year, 1, 1), new DateOnly(b.Year, 12, 31));

    private static bool InRange(DateOnly d, DateOnly from, DateOnly to) => d >= from && d <= to;

    public async Task<(decimal Committed, decimal Spent)> UseAsync(Budget b, Guid? excludeRequisition, Guid? excludeOrder, CancellationToken ct)
    {
        var (start, end) = Period(b);
        var openStatuses = new[] { PurchaseOrderStatus.PendingApproval, PurchaseOrderStatus.Approved, PurchaseOrderStatus.PartReceived, PurchaseOrderStatus.Received };
        var orders = await _db.Orders.AsNoTracking().Where(o => o.CompanyId == b.CompanyId && o.Department == b.Department && o.OrderDate >= start && o.OrderDate <= end
                && openStatuses.Contains(o.Status) && o.Id != excludeOrder)
            .Select(o => new { o.Subtotal, Invoiced = o.Lines.Sum(l => l.InvoicedValue) }).ToListAsync(ct);
        var reqs = await _db.Requisitions.AsNoTracking().Where(r => r.CompanyId == b.CompanyId && r.Department == b.Department && r.Status == RequisitionStatus.Approved && r.Id != excludeRequisition)
            .Select(r => new { r.EstimatedTotal, r.SubmittedAt, r.CreatedAt }).ToListAsync(ct);
        var committed = orders.Sum(o => Math.Max(0, o.Subtotal - o.Invoiced))
                      + reqs.Where(r => InRange(LocalDate(r.SubmittedAt ?? r.CreatedAt), start, end)).Sum(r => r.EstimatedTotal);
        var spent = await (from i in _db.Invoices.AsNoTracking()
                           join o in _db.Orders.AsNoTracking() on i.OrderId equals o.Id
                           where i.CompanyId == b.CompanyId && o.Department == b.Department && i.Status == InvoiceStatus.Posted && i.InvoiceDate >= start && i.InvoiceDate <= end
                           select i).SumAsync(i => i.Subtotal, ct);
        return (committed, spent);
    }
}
