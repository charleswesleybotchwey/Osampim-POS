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

    public async Task<IReadOnlyList<UserRef>> WithPermissionAsync(string permission, Guid? branchId, CancellationToken ct)
    {
        var roleIds = (await _db.Roles.AsNoTracking().ToListAsync(ct))
            .Where(r => r.Permissions.Contains("*") || r.Permissions.Contains(permission)).Select(r => r.Id).ToList();
        var users = await _db.Users.AsNoTracking().Where(u => u.IsActive && u.Roles.Any(r => roleIds.Contains(r.RoleId)) && (branchId == null || u.BranchId == null || u.BranchId == branchId))
            .Select(u => new { u.Id, u.FullName, u.Username }).ToListAsync(ct);
        return users.Select(u => new UserRef(u.Id, string.IsNullOrWhiteSpace(u.FullName) ? u.Username : u.FullName)).OrderBy(u => u.Name).ToList();
    }

    public async Task<IReadOnlyList<RoleRef>> RolesAsync(CancellationToken ct) =>
        (await _db.Roles.AsNoTracking().Select(r => new { r.Id, r.Name }).ToListAsync(ct)).Select(r => new RoleRef(r.Id, r.Name)).OrderBy(r => r.Name).ToList();

    public async Task<IReadOnlyList<UserRef>> InRolesAsync(IReadOnlyCollection<Guid> roleIds, Guid? branchId, CancellationToken ct)
    {
        if (roleIds.Count == 0) return Array.Empty<UserRef>();
        var ids = roleIds.ToList();
        var users = await _db.Users.AsNoTracking().Where(u => u.IsActive && u.Roles.Any(r => ids.Contains(r.RoleId)) && (branchId == null || u.BranchId == null || u.BranchId == branchId))
            .Select(u => new { u.Id, u.FullName, u.Username }).ToListAsync(ct);
        return users.Select(u => new UserRef(u.Id, string.IsNullOrWhiteSpace(u.FullName) ? u.Username : u.FullName)).OrderBy(u => u.Name).ToList();
    }

    public async Task<IReadOnlyList<UserRef>> ActiveAsync(Guid? branchId, CancellationToken ct)
    {
        var users = await _db.Users.AsNoTracking().Where(u => u.IsActive && (branchId == null || u.BranchId == null || u.BranchId == branchId))
            .Select(u => new { u.Id, u.FullName, u.Username }).ToListAsync(ct);
        return users.Select(u => new UserRef(u.Id, string.IsNullOrWhiteSpace(u.FullName) ? u.Username : u.FullName)).OrderBy(u => u.Name).ToList();
    }
}
