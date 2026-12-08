using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Organisation.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Organisation.Services;

public sealed class TerminalDirectory : ITerminalDirectory, IBranchDirectory
{
    private readonly OrganisationDbContext _db;
    private readonly IClock _clock;
    private readonly IHttpContextAccessor _http;

    public TerminalDirectory(OrganisationDbContext db, IClock clock, IHttpContextAccessor http)
    {
        _db = db; _clock = clock; _http = http;
    }

    public static string HashKey(string deviceKey) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(deviceKey.Trim())));
    public static string NewDeviceKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)); // 32 hex chars

    public async Task<TerminalInfo?> FindByDeviceKeyAsync(string deviceKey, CancellationToken ct)
    {
        var hash = HashKey(deviceKey);
        return await Query().Where(t => t.DeviceKeyHash == hash).Select(Projection).FirstOrDefaultAsync(ct);
    }

    public async Task<TerminalInfo?> FindByIdAsync(Guid terminalId, CancellationToken ct) =>
        await Query().Where(t => t.Id == terminalId).Select(Projection).FirstOrDefaultAsync(ct);

    public async Task TouchAsync(Guid terminalId, string? appVersion, CancellationToken ct)
    {
        var terminal = await _db.Terminals.FirstOrDefaultAsync(t => t.Id == terminalId, ct);
        if (terminal is null) return;
        terminal.LastSeenAt = _clock.UtcNow;
        terminal.LastIpAddress = _http.HttpContext?.Connection.RemoteIpAddress?.ToString();
        if (!string.IsNullOrWhiteSpace(appVersion)) terminal.AppVersion = appVersion.Length > 32 ? appVersion[..32] : appVersion;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<BranchInfo?> GetDefaultAsync(CancellationToken ct) =>
        await _db.Branches.AsNoTracking().Where(b => b.IsActive).OrderByDescending(b => b.IsDefault).ThenBy(b => b.Code)
            .Select(b => new BranchInfo(b.Id, b.CompanyId, b.Code, b.Name, b.Currency, b.TimeZone)).FirstOrDefaultAsync(ct);

    public async Task<BranchInfo?> FindAsync(Guid branchId, CancellationToken ct) =>
        await _db.Branches.AsNoTracking().Where(b => b.Id == branchId)
            .Select(b => new BranchInfo(b.Id, b.CompanyId, b.Code, b.Name, b.Currency, b.TimeZone)).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<OutletInfo>> ListOutletsAsync(Guid? branchId, CancellationToken ct)
    {
        var q = _db.Outlets.AsNoTracking().AsQueryable();
        if (branchId is not null) q = q.Where(o => o.BranchId == branchId);
        var rows = await q.OrderBy(o => o.SortOrder).ThenBy(o => o.Name).ToListAsync(ct);
        return rows.Select(o => new OutletInfo(o.Id, o.BranchId, o.Code, o.Name, o.Type.ToString(), o.IsActive, o.SendToKitchen, o.TrackTables)).ToList();
    }

    public async Task<IReadOnlyList<BranchInfo>> ListAsync(CancellationToken ct) =>
        await _db.Branches.AsNoTracking().Where(b => b.IsActive).OrderBy(b => b.Code)
            .Select(b => new BranchInfo(b.Id, b.CompanyId, b.Code, b.Name, b.Currency, b.TimeZone)).ToListAsync(ct);

    private IQueryable<Domain.Terminal> Query() => _db.Terminals.AsNoTracking().Include(t => t.Outlet).ThenInclude(o => o.Branch);

    private static readonly System.Linq.Expressions.Expression<Func<Domain.Terminal, TerminalInfo>> Projection =
        t => new TerminalInfo(t.Id, t.Code, t.Name, t.OutletId, t.Outlet.Name, t.BranchId, t.Outlet.Branch.Name, t.Outlet.Branch.CompanyId, t.IsActive && t.Outlet.IsActive);
}
