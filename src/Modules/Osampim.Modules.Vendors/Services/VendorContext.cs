using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Vendors.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Vendors.Services;

public sealed class VendorContext
{
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly IBranchDirectory _branches;
    private readonly IUserDirectory _users;
    private string? _name;

    public VendorContext(ICurrentUser user, IClock clock, IBranchDirectory branches, IUserDirectory users, INumberSequences numbers)
    {
        _user = user; _clock = clock; _branches = branches; _users = users; Numbers = numbers;
    }

    public INumberSequences Numbers { get; }
    public IBranchDirectory Branches => _branches;
    public Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    public Guid? UserId => _user.UserId;
    public DateTimeOffset Now => _clock.UtcNow;
    public DateOnly Today => DateOnly.FromDateTime(_clock.Now.DateTime);

    public async Task<Guid> BranchAsync(CancellationToken ct) =>
        _user.BranchId ?? (await _branches.GetDefaultAsync(ct))?.BranchId ?? throw new InvalidOperationException("No branch is set up.");

    public async Task<string> UserNameAsync(CancellationToken ct)
    {
        if (_name is not null) return _name;
        if (_user.UserId is { } id && (await _users.GetNamesAsync(new[] { id }, ct)).TryGetValue(id, out var n)) return _name = n;
        return _name = _user.Username ?? "System";
    }

    public Task<IReadOnlyDictionary<Guid, string>> UserNamesAsync(IEnumerable<Guid> ids, CancellationToken ct) => _users.GetNamesAsync(ids, ct);

    /// <summary>The company's outlets by id (name, branch), across its branches.</summary>
    public async Task<IReadOnlyDictionary<Guid, OutletInfo>> OutletsAsync(CancellationToken ct)
    {
        var branches = (await _branches.ListAsync(ct)).Where(b => b.CompanyId == CompanyId).Select(b => b.BranchId).ToHashSet();
        return (await _branches.ListOutletsAsync(null, ct)).Where(o => branches.Contains(o.BranchId)).ToDictionary(o => o.OutletId);
    }
}

/// <summary>Confines vendor users to their vendor's outlets; tells accounting which outlets are vendors'.</summary>
public sealed class OutletScope : IOutletScope
{
    private readonly VendorsDbContext _db;
    private readonly ICurrentUser _user;
    private IReadOnlySet<Guid>? _scope;
    private bool _loaded;

    public OutletScope(VendorsDbContext db, ICurrentUser user) { _db = db; _user = user; }

    public async Task<IReadOnlySet<Guid>?> RestrictedToAsync(CancellationToken ct)
    {
        if (_loaded) return _scope;
        _loaded = true;
        if (_user.UserId is not { } uid || _user.Has("*")) return _scope = null;
        var vendor = await _db.Users.AsNoTracking().Where(u => u.UserId == uid).Select(u => (Guid?)u.VendorId).FirstOrDefaultAsync(ct);
        if (vendor is null) return _scope = null;
        return _scope = (await _db.Outlets.AsNoTracking().Where(o => o.VendorId == vendor).Select(o => o.OutletId).ToListAsync(ct)).ToHashSet();
    }

    public async Task<VendorRef?> VendorForOutletAsync(Guid outletId, CancellationToken ct) =>
        await (from o in _db.Outlets.AsNoTracking()
               join v in _db.Vendors.AsNoTracking() on o.VendorId equals v.Id
               where o.OutletId == outletId
               select new VendorRef(v.Id, v.Name)).FirstOrDefaultAsync(ct);
}
