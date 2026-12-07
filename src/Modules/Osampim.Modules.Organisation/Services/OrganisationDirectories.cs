using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Organisation.Persistence;

namespace Osampim.Modules.Organisation.Services;

/// <summary>Read-side contracts for other modules: taxes, settings, numbering.</summary>
public sealed class OrganisationDirectories : ITaxDirectory, ISettingsReader, INumberSequences
{
    private readonly OrganisationDbContext _db;
    public OrganisationDirectories(OrganisationDbContext db) => _db = db;

    public async Task<IReadOnlyList<TaxComponentInfo>> GetActiveAsync(Guid companyId, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var rows = await _db.TaxComponents.AsNoTracking()
            .Where(t => t.CompanyId == companyId && t.IsActive
                        && (t.EffectiveFrom == null || t.EffectiveFrom <= today)
                        && (t.EffectiveTo == null || t.EffectiveTo >= today))
            .OrderBy(t => t.ApplyOrder).ToListAsync(ct);
        return rows.ToInfos();
    }

    public async Task<string?> GetAsync(Guid? branchId, string key, CancellationToken ct)
    {
        var rows = await _db.Settings.AsNoTracking().Where(s => s.Key == key && (s.BranchId == null || s.BranchId == branchId)).ToListAsync(ct);
        return (rows.FirstOrDefault(r => r.BranchId != null) ?? rows.FirstOrDefault())?.Value;
    }

    public async Task<IReadOnlyDictionary<string, string>> GetAllAsync(Guid? branchId, CancellationToken ct)
    {
        var rows = await _db.Settings.AsNoTracking().Where(s => s.BranchId == null || s.BranchId == branchId).ToListAsync(ct);
        var merged = rows.Where(s => s.BranchId == null).ToDictionary(s => s.Key, s => s.Value);
        foreach (var s in rows.Where(s => s.BranchId != null)) merged[s.Key] = s.Value;
        return merged;
    }

    public async Task<string> NextAsync(Guid branchId, string kind, string prefix, CancellationToken ct)
    {
        // Atomic upsert-and-increment; safe under concurrent terminals. Executed as-is (ToListAsync without
        // further operators) because PostgreSQL does not allow INSERT … RETURNING inside a subquery.
        var rows = await _db.Database.SqlQueryRaw<long>(
            """
            INSERT INTO org.number_sequences (branch_id, kind, prefix, next, padding)
            VALUES ({0}, {1}, {2}, 2, 6)
            ON CONFLICT (branch_id, kind) DO UPDATE SET next = org.number_sequences.next + 1
            RETURNING org.number_sequences.next - 1 AS "Value"
            """, branchId, kind, prefix).ToListAsync(ct);
        var next = rows[0];
        return $"{prefix}-{next.ToString().PadLeft(6, '0')}";
    }
}
