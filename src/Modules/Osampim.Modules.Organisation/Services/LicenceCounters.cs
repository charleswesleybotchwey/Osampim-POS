using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Organisation.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Organisation.Services;

/// <summary>Sprint 5.1 — branches and active tills/devices, counted against the licence.</summary>
public sealed class BranchCounter : ILicenceCounter
{
    private readonly OrganisationDbContext _db;
    public BranchCounter(OrganisationDbContext db) { _db = db; }
    public string Limit => "branches";
    public Task<int> CountAsync(CancellationToken ct) => _db.Branches.AsNoTracking().CountAsync(b => b.IsActive, ct);
}

public sealed class TerminalCounter : ILicenceCounter
{
    private readonly OrganisationDbContext _db;
    public TerminalCounter(OrganisationDbContext db) { _db = db; }
    public string Limit => "terminals";
    public Task<int> CountAsync(CancellationToken ct) => _db.Terminals.AsNoTracking().CountAsync(t => t.IsActive, ct);
}
