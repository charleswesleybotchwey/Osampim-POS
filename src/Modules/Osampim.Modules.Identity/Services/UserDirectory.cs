using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Identity.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Identity.Services;

/// <summary>Names for reports. Deleted users are included so past sales keep the cashier's name.</summary>
public sealed class UserDirectory : IUserDirectory
{
    private readonly IdentityDbContext _db;
    public UserDirectory(IdentityDbContext db) => _db = db;

    public async Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<Guid, string>();
        return await _db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => string.IsNullOrWhiteSpace(u.FullName) ? u.Username : u.FullName, ct);
    }
}
