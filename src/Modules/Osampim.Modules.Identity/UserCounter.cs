using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Identity.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Identity;

/// <summary>Sprint 5.1 — active users, counted against the licence.</summary>
public sealed class UserCounter : ILicenceCounter
{
    private readonly IdentityDbContext _db;
    public UserCounter(IdentityDbContext db) { _db = db; }
    public string Limit => "users";
    public Task<int> CountAsync(CancellationToken ct) => _db.Users.AsNoTracking().CountAsync(u => u.IsActive, ct);
}
