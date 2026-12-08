using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Accounting.Dtos;
using Osampim.Shared.Results;

namespace Osampim.Modules.Accounting.Services;

/// <summary>Procurement's view of suppliers and payables.</summary>
public sealed class PayablesGateway : IPayablesGateway
{
    private readonly PayablesService _payables;
    private readonly LedgerService _ledger;
    private readonly ChartService _chart;

    public PayablesGateway(PayablesService payables, LedgerService ledger, ChartService chart) { _payables = payables; _ledger = ledger; _chart = chart; }

    private static PayableSupplierInfo Map(SupplierDto s) => new(s.Id, s.Code, s.Name, s.ContactName, s.Phone, s.Email, s.PaymentTermsDays, s.IsActive, s.Balance);
    private static PayableBillInfo Map(BillDto b) => new(b.Id, b.Number, b.SupplierId, b.SupplierName, b.SupplierRef, b.BillDate, b.DueDate, b.Total, b.AmountPaid, b.Balance, b.Status.ToString(), b.Total < 0);
    private static Result<PayableBillInfo> Map(Result<BillDto> r) => r.IsSuccess ? Map(r.Value) : r.Error;

    public async Task<IReadOnlyList<PayableSupplierInfo>> SuppliersAsync(CancellationToken ct) => (await _payables.SuppliersAsync(ct)).Select(Map).ToList();

    public async Task<Result<PayableSupplierInfo>> SaveSupplierAsync(Guid? id, PayableSupplierSave r, CancellationToken ct)
    {
        Guid? expense = null;
        if (id is { } sid) expense = (await _payables.SuppliersAsync(ct)).FirstOrDefault(s => s.Id == sid)?.DefaultExpenseAccountId;
        var saved = await _payables.SaveSupplierAsync(id, new SaveSupplierRequest(r.Code, r.Name, r.Tin, r.ContactName, r.Phone, r.Email, r.Address, r.MomoNumber, r.BankDetails,
            r.PaymentTermsDays, expense, r.IsActive, r.Notes), ct);
        return saved.IsSuccess ? Map(saved.Value) : saved.Error;
    }

    public async Task<IReadOnlyList<PayableAccountInfo>> AccountsAsync(CancellationToken ct) =>
        (await _chart.AccountsAsync(ct)).Where(a => !a.IsGroup && a.IsActive).Select(a => new PayableAccountInfo(a.Id, a.Code, a.Name, a.Type.ToString(), a.SubType.ToString())).ToList();

    public async Task<bool> IsPostingAccountAsync(Guid accountId, CancellationToken ct) =>
        (await _ledger.ResolverAsync(_ledger.CompanyId, ct)).Account(accountId) is { IsGroup: false, IsActive: true };

    public async Task<PayableSupplierInfo?> SupplierAsync(Guid id, CancellationToken ct) => (await _payables.SuppliersAsync(ct)).Where(s => s.Id == id).Select(Map).FirstOrDefault();

    public async Task<Result<PayableBillInfo>> CreateBillAsync(PayableBillRequest r, CancellationToken ct)
    {
        var resolver = await _ledger.ResolverAsync(_ledger.CompanyId, ct);
        var lines = new List<BillLineRequest>();
        foreach (var l in r.Lines)
        {
            Guid id;
            if (l.AccountId is { } given)
            {
                var a = resolver.Account(given);
                if (a is null || a.IsGroup || !a.IsActive) return Error.Validation($"The account for \"{l.Description}\" is not an active posting account.");
                id = given;
            }
            else if (l.AccountKey is { } key) id = resolver.Resolve(key);
            else return Error.Validation("Each bill line needs an account.");
            lines.Add(new BillLineRequest(id, l.Description, l.Amount, l.TaxAmount));
        }
        return Map(await _payables.CreateBillCoreAsync(new CreateBillRequest(r.Id, r.SupplierId, r.SupplierRef, r.BillDate, r.DueDate, lines, r.Notes), r.IsDebitNote, ct));
    }

    public async Task<PayableBillInfo?> BillAsync(Guid id, CancellationToken ct) => (await _payables.BillAsync(id, ct)) is { } b ? Map(b) : null;

    public async Task<IReadOnlyList<PayableBillInfo>> BillsAsync(Guid? supplierId, bool openOnly, CancellationToken ct) =>
        (await _payables.BillsAsync(supplierId, openOnly, ct)).Select(Map).ToList();

    public async Task<Result<PayableBillInfo>> PayAsync(Guid billId, Guid paymentId, DateOnly? date, decimal amount, Guid paidFromAccountId, string? reference, CancellationToken ct) =>
        Map(await _payables.PayAsync(billId, new PayBillRequest(paymentId, date, amount, paidFromAccountId, reference), ct));

    public async Task<Result<PayableBillInfo>> ApplyDebitNoteAsync(Guid debitNoteId, Guid billId, decimal amount, CancellationToken ct) =>
        Map(await _payables.ApplyDebitNoteAsync(debitNoteId, billId, amount, ct));
}
