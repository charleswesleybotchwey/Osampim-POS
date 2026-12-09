using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Dtos;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>City ledger: invoices raised to corporate accounts at check-out, their payments, voids, and each company's exposure.</summary>
public sealed class InvoiceService
{
    private readonly FrontDeskDbContext _db;
    private readonly FrontDeskScope _scope;
    private readonly FrontOfficeService _office;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly IGatewayCharges _gateway;
    private readonly ISettingsReader _settings;

    public InvoiceService(FrontDeskDbContext db, FrontDeskScope scope, FrontOfficeService office, ICurrentUser user, IClock clock, IGatewayCharges gateway, ISettingsReader settings)
    {
        _db = db; _scope = scope; _office = office; _user = user; _clock = clock; _gateway = gateway; _settings = settings;
    }

    private DateOnly Today => DateOnly.FromDateTime(_clock.Now.DateTime);

    public async Task<IReadOnlyList<InvoiceDto>> ListAsync(Guid? corporateId, bool openOnly, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var q = _db.CorporateInvoices.AsNoTracking().Include(i => i.Lines).Include(i => i.Payments).Where(i => i.BranchId == branch);
        if (corporateId is not null) q = q.Where(i => i.CorporateAccountId == corporateId);
        if (openOnly) q = q.Where(i => i.Status == InvoiceStatus.Open || i.Status == InvoiceStatus.PartPaid);
        var list = await q.OrderByDescending(i => i.IssueDate).ThenByDescending(i => i.Number).Take(500).ToListAsync(ct);
        return await MapAsync(list, ct);
    }

    public async Task<InvoiceDto?> GetAsync(Guid id, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var inv = await _db.CorporateInvoices.AsNoTracking().Include(i => i.Lines).Include(i => i.Payments).FirstOrDefaultAsync(i => i.Id == id && i.BranchId == branch, ct);
        return inv is null ? null : (await MapAsync(new[] { inv }, ct))[0];
    }

    private async Task<IReadOnlyList<InvoiceDto>> MapAsync(IReadOnlyList<CorporateInvoice> list, CancellationToken ct)
    {
        var ids = list.Select(i => i.CorporateAccountId).Distinct().ToList();
        var corps = await _db.CorporateAccounts.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        return list.Select(i =>
        {
            var c = corps.GetValueOrDefault(i.CorporateAccountId);
            var balance = StayMath.R2(i.Total - i.AmountPaid);
            return new InvoiceDto(i.Id, i.Number, i.CorporateAccountId, c?.Name ?? "", c?.Tin, c?.Address, i.IssueDate, i.DueDate, i.Total, i.AmountPaid, balance, i.Status, i.Notes,
                AuditMath.DaysOverdue(i.DueDate, Today, i.Status == InvoiceStatus.Void ? 0 : balance) > 0,
                i.Lines.Select(l => new InvoiceLineDto(l.Id, l.FolioId, l.Description, l.Amount)).ToList(),
                i.Payments.OrderBy(p => p.ReceivedAt).Select(p => new InvoicePaymentDto(p.Id, p.Amount, p.Method, p.Reference, p.ReceivedAt, p.GatewayChargeId)).ToList());
        }).ToList();
    }

    public async Task<Result<InvoiceDto>> PayAsync(Guid id, InvoicePaymentRequest r, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var inv = await _db.CorporateInvoices.Include(i => i.Payments).FirstOrDefaultAsync(i => i.Id == id && i.BranchId == branch, ct);
        if (inv is null) return Error.NotFound("Invoice");
        if (inv.Payments.Any(p => p.Id == r.Id)) return (await GetAsync(id, ct))!;
        if (inv.Status is InvoiceStatus.Void or InvoiceStatus.Paid) return Error.Conflict($"Invoice {inv.Number} is {inv.Status}.");
        if (r.Amount <= 0) return Error.Validation("The amount must be positive.");
        var balance = StayMath.R2(inv.Total - inv.AmountPaid);
        if (r.Amount > balance + 0.004m) return Error.Validation($"Only GH₵{balance:N2} is due on {inv.Number}.");
        if (r.GatewayChargeId is not null && r.Method is not (DepositMethod.MobileMoney or DepositMethod.Card)) return Error.Validation("A gateway payment is mobile money or card.");
        if (r.GatewayChargeId is null && r.Method != DepositMethod.Cash && string.IsNullOrWhiteSpace(r.Reference)) return Error.Validation("Non-cash payments need the reference (cheque, transfer or MoMo id).");
        if (r.GatewayChargeId is null && r.Method == DepositMethod.MobileMoney && !_user.Has(Permissions.PaymentsManualVerify)
            && string.Equals(await _settings.GetAsync(branch, "payments.require_gateway_momo", ct), "true", StringComparison.OrdinalIgnoreCase) && (await _gateway.InfoAsync(inv.CompanyId, ct)).Enabled)
            return Error.Forbidden("Mobile money is taken with the payment prompt here. Recording it by hand needs a supervisor (payments.manual_verify).");
        var p = new InvoicePayment { Id = r.Id, Invoice = inv, InvoiceId = inv.Id, Amount = StayMath.R2(r.Amount), Method = r.Method, Reference = r.Reference?.Trim(),
            ReceivedAt = _clock.UtcNow, ReceivedBy = _user.UserId };
        if (r.GatewayChargeId is { } chargeId)
        {
            var claim = await _gateway.ClaimAsync(inv.CompanyId, chargeId, ChargePurposes.Invoice, inv.Id, p.Amount, p.Id, ct);
            if (!claim.IsSuccess) return claim.Error;
            p.GatewayChargeId = chargeId; p.Reference = claim.Value.Reference;
        }
        inv.Payments.Add(p); _db.InvoicePayments.Add(p);
        inv.AmountPaid = StayMath.R2(inv.AmountPaid + p.Amount);
        inv.Status = inv.AmountPaid >= inv.Total - 0.004m ? InvoiceStatus.Paid : InvoiceStatus.PartPaid;
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex)
        {
            if (p.GatewayChargeId is { } c) await _gateway.ReleaseAsync(inv.CompanyId, c, p.Id, ct);
            if (ex is DbUpdateConcurrencyException) return Error.Conflict("The invoice changed on another screen. Reload it.");
            throw;
        }
        return (await GetAsync(id, ct))!;
    }

    /// <summary>Voids an unpaid invoice: the amounts go back on the guest folios (reopened) to be settled another way.</summary>
    public async Task<Result<InvoiceDto>> VoidAsync(Guid id, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) return Error.Validation("A reason is required.");
        var branch = await _scope.BranchIdAsync(ct);
        var inv = await _db.CorporateInvoices.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id && i.BranchId == branch, ct);
        if (inv is null) return Error.NotFound("Invoice");
        if (inv.Status == InvoiceStatus.Void) return (await GetAsync(id, ct))!;
        if (inv.AmountPaid > 0) return Error.Conflict("Payments were received on this invoice; it cannot be voided.");
        var biz = (await _office.BusinessDayAsync(branch, ct)).Date;
        foreach (var line in inv.Lines.Where(l => l.FolioId != null))
        {
            var folio = await _db.Folios.FirstAsync(f => f.Id == line.FolioId, ct);
            _db.FolioPostings.Add(new FolioPosting
            {
                FolioId = folio.Id, BusinessDate = biz, Kind = PostingKind.CityLedger, Description = $"Invoice {inv.Number} voided: {reason.Trim()}",
                Amount = line.Amount, SourceType = "invoice", SourceId = inv.Id, PostedAt = _clock.UtcNow, PostedBy = _user.UserId, Note = reason.Trim()
            });
            folio.Balance = StayMath.R2(folio.Balance + line.Amount);
            folio.Status = FolioStatus.Open; folio.ClosedAt = null;
        }
        inv.Status = InvoiceStatus.Void;
        inv.Notes = string.IsNullOrWhiteSpace(inv.Notes) ? $"Void: {reason.Trim()}" : $"{inv.Notes}\nVoid: {reason.Trim()}";
        await _db.SaveChangesAsync(ct);
        return (await GetAsync(id, ct))!;
    }

    public async Task<IReadOnlyList<CorporateBalanceDto>> BalancesAsync(CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var open = await _db.CorporateInvoices.AsNoTracking().Where(i => i.BranchId == branch && (i.Status == InvoiceStatus.Open || i.Status == InvoiceStatus.PartPaid))
            .Select(i => new { i.CorporateAccountId, i.Total, i.AmountPaid, i.DueDate }).ToListAsync(ct);
        var corps = await _db.CorporateAccounts.AsNoTracking().Where(c => c.CompanyId == _scope.CompanyId).OrderBy(c => c.Name).ToListAsync(ct);
        return corps.Select(c =>
        {
            var mine = open.Where(i => i.CorporateAccountId == c.Id).ToList();
            return new CorporateBalanceDto(c.Id, c.Name, c.CreditLimit, StayMath.R2(mine.Sum(i => i.Total - i.AmountPaid)),
                StayMath.R2(mine.Where(i => AuditMath.DaysOverdue(i.DueDate, Today, i.Total - i.AmountPaid) > 0).Sum(i => i.Total - i.AmountPaid)), mine.Count);
        }).Where(b => b.OpenInvoices > 0 || b.CreditLimit > 0).ToList();
    }
}
