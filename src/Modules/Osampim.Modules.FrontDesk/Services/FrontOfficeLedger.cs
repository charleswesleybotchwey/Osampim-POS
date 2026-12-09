using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Persistence;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>Folio postings of an audited business date, deposits and company payments received since the previous audit, and open company invoices.</summary>
public sealed class FrontOfficeLedger : IFrontOfficeLedger
{
    private readonly FrontDeskDbContext _db;
    public FrontOfficeLedger(FrontDeskDbContext db) => _db = db;

    public async Task<IReadOnlyList<AuditedDay>> AuditsAsync(Guid branchId, DateOnly? after, CancellationToken ct)
    {
        var audits = await _db.NightAudits.AsNoTracking().Where(a => a.BranchId == branchId).OrderBy(a => a.BusinessDate)
            .Select(a => new { a.Id, a.CompanyId, a.BranchId, a.BusinessDate, a.RunAt }).ToListAsync(ct);
        var list = new List<AuditedDay>();
        for (var i = 0; i < audits.Count; i++)
        {
            var a = audits[i];
            if (after is not null && a.BusinessDate <= after) continue;
            list.Add(new AuditedDay(a.Id, a.CompanyId, a.BranchId, a.BusinessDate, a.RunAt, i > 0 ? audits[i - 1].RunAt : null));
        }
        return list;
    }

    public async Task<IReadOnlyList<FrontOfficeLedgerRow>> DayAsync(AuditedDay day, CancellationToken ct)
    {
        var postings = await _db.FolioPostings.AsNoTracking().Where(p => p.BusinessDate == day.BusinessDate && p.Folio.BranchId == day.BranchId)
            .Select(p => new { p.Kind, p.SourceType, p.SourceId, p.Method, Gateway = p.GatewayChargeId != null, p.Amount, p.TaxAmount }).ToListAsync(ct);
        var invoiceIds = postings.Where(p => p.Kind == PostingKind.CityLedger && p.SourceId != null).Select(p => p.SourceId!.Value).Distinct().ToList();
        var invoices = await _db.CorporateInvoices.AsNoTracking().Where(i => invoiceIds.Contains(i.Id)).Select(i => new { i.Id, i.CorporateAccountId }).ToDictionaryAsync(i => i.Id, i => i.CorporateAccountId, ct);
        var corpNames = await _db.CorporateAccounts.AsNoTracking().Where(c => c.CompanyId == day.CompanyId).ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var rows = postings.Where(p => p.Kind is not (PostingKind.Pos or PostingKind.Transfer))
            .Select(p =>
            {
                Guid? corp = p.Kind == PostingKind.CityLedger && p.SourceId is { } inv && invoices.TryGetValue(inv, out var c) ? c : null;
                return new FrontOfficeLedgerRow(p.Kind.ToString(), p.Kind is PostingKind.Extra or PostingKind.Fee ? p.SourceType : null, p.Gateway ? "Gateway" : p.Method?.ToString(), corp,
                    corp is { } id ? corpNames.GetValueOrDefault(id) : null, p.Amount, p.TaxAmount);
            })
            .GroupBy(r => (r.Kind, r.SourceType, r.Method, r.CorporateAccountId, r.CorporateName))
            .Select(g => new FrontOfficeLedgerRow(g.Key.Kind, g.Key.SourceType, g.Key.Method, g.Key.CorporateAccountId, g.Key.CorporateName, g.Sum(r => r.Amount), g.Sum(r => r.TaxAmount)))
            .ToList();

        // Sprint 5.6: day use — the room revenue (taxes inside the price) and the money taken for it.
        var dayUse = await _db.DayUseCharges.AsNoTracking().Where(c => c.BranchId == day.BranchId && c.BusinessDate == day.BusinessDate && c.Stay.VoidedAt == null)
            .GroupBy(c => c.Method).Select(g => new { Method = g.Key, Amount = g.Sum(c => c.Amount), Tax = g.Sum(c => c.TaxAmount) }).ToListAsync(ct);
        foreach (var d in dayUse.Where(d => d.Amount != 0))
        {
            Merge(rows, new FrontOfficeLedgerRow("Room", null, null, null, null, d.Amount, d.Tax));
            Merge(rows, new FrontOfficeLedgerRow("Payment", null, d.Method.ToString(), null, null, -d.Amount, 0));
        }

        var from = day.PreviousRunAt ?? DateTimeOffset.MinValue;
        var deposits = await _db.ReservationDeposits.AsNoTracking()
            .Where(d => d.Reservation.BranchId == day.BranchId && d.ReceivedAt >= from && d.ReceivedAt < day.RunAt)
            .GroupBy(d => new { d.Method, Gateway = d.GatewayChargeId != null }).Select(g => new { g.Key.Method, g.Key.Gateway, Amount = g.Sum(d => d.Amount) }).ToListAsync(ct);
        rows.AddRange(deposits.Where(d => d.Amount != 0).Select(d => new FrontOfficeLedgerRow("DepositReceived", null, d.Gateway ? "Gateway" : d.Method.ToString(), null, null, d.Amount, 0)));

        var paid = await _db.InvoicePayments.AsNoTracking()
            .Where(p => p.Invoice.BranchId == day.BranchId && p.ReceivedAt >= from && p.ReceivedAt < day.RunAt)
            .GroupBy(p => new { p.Method, Gateway = p.GatewayChargeId != null, p.Invoice.CorporateAccountId }).Select(g => new { g.Key.Method, g.Key.Gateway, g.Key.CorporateAccountId, Amount = g.Sum(p => p.Amount) }).ToListAsync(ct);
        rows.AddRange(paid.Where(p => p.Amount != 0).Select(p => new FrontOfficeLedgerRow("InvoicePayment", null, p.Gateway ? "Gateway" : p.Method.ToString(), p.CorporateAccountId, corpNames.GetValueOrDefault(p.CorporateAccountId), p.Amount, 0)));
        return rows;
    }

    /// <summary>Adds to the row of the same kind, method and account when there is one, so each stays a single line.</summary>
    private static void Merge(List<FrontOfficeLedgerRow> rows, FrontOfficeLedgerRow add)
    {
        var i = rows.FindIndex(r => r.Kind == add.Kind && r.SourceType == add.SourceType && r.Method == add.Method && r.CorporateAccountId == add.CorporateAccountId);
        if (i < 0) rows.Add(add);
        else rows[i] = rows[i] with { Amount = rows[i].Amount + add.Amount, TaxAmount = rows[i].TaxAmount + add.TaxAmount };
    }

    public async Task<IReadOnlyList<OpenInvoice>> OpenInvoicesAsync(Guid companyId, CancellationToken ct)
    {
        var corpNames = await _db.CorporateAccounts.AsNoTracking().Where(c => c.CompanyId == companyId).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var list = await _db.CorporateInvoices.AsNoTracking()
            .Where(i => i.CompanyId == companyId && (i.Status == InvoiceStatus.Open || i.Status == InvoiceStatus.PartPaid))
            .Select(i => new { i.Id, i.Number, i.CorporateAccountId, i.IssueDate, i.DueDate, i.Total, i.AmountPaid }).ToListAsync(ct);
        return list.Select(i => new OpenInvoice(i.Id, i.Number, i.CorporateAccountId, corpNames.GetValueOrDefault(i.CorporateAccountId, "?"), i.IssueDate, i.DueDate, i.Total, i.AmountPaid)).ToList();
    }
}
