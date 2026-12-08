namespace Osampim.Modules.Accounting.Contracts;

/// <summary>One side of a journal line. Accounts are named by mapping key (e.g. "ap", "pay.Cash", "tax.VAT") or given by id.</summary>
public sealed record JournalPostLine(string? AccountKey, Guid? AccountId, decimal Debit, decimal Credit, string? Description = null, Guid? OutletId = null,
    string? PartyType = null, Guid? PartyId = null, string? PartyName = null);

/// <summary>A journal raised by another module. Idempotent by (Source, SourceKey); dated into the first open period when its own is locked.</summary>
public sealed record JournalPostRequest(Guid CompanyId, Guid BranchId, DateOnly Date, string Source, string SourceKey, string Description, IReadOnlyList<JournalPostLine> Lines,
    string? Reference = null);

/// <summary>Posting into the general ledger for other modules (procurement, payroll, vendors). Accounting implements it.</summary>
public interface IJournalPoster
{
    /// <returns>The journal id (an existing one when the source was already posted).</returns>
    Task<Guid> PostAsync(JournalPostRequest request, CancellationToken ct);
}
