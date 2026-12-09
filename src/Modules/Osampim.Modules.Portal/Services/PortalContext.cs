using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Portal.Services;

/// <summary>The signed-in staff member's company, branch and name, and the property's clock and settings.</summary>
public sealed class PortalContext
{
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly IUserDirectory _users;
    private string? _name;

    public PortalContext(ICurrentUser user, IClock clock, IBranchDirectory branches, IUserDirectory users, ISettingsReader settings)
    {
        _user = user; _clock = clock; Branches = branches; _users = users; Settings = settings;
    }

    public IBranchDirectory Branches { get; }
    public ISettingsReader Settings { get; }
    public ICurrentUser User => _user;
    public Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    public Guid? UserId => _user.UserId;
    public bool Has(string permission) => _user.Has(permission);
    public DateTimeOffset Now => _clock.UtcNow;
    public DateOnly Today => DateOnly.FromDateTime(_clock.Now.DateTime);
    public TimeZoneInfo TimeZone => _clock.TimeZone;

    public async Task<Guid> BranchAsync(Guid? requested, CancellationToken ct)
    {
        if (requested is { } r && (_user.BranchId is null || _user.BranchId == r)) return r;
        return _user.BranchId ?? (await Branches.GetDefaultAsync(ct))?.BranchId ?? throw new InvalidOperationException("No branch is set up.");
    }

    public async Task<string> UserNameAsync(CancellationToken ct)
    {
        if (_name is not null) return _name;
        if (_user.UserId is { } id && (await _users.GetNamesAsync(new[] { id }, ct)).TryGetValue(id, out var n)) return _name = n;
        return _name = _user.Username ?? "System";
    }

    /// <summary>The address guests use to reach this server from the internet (Settings → System, crm.messaging.public_url).</summary>
    public async Task<string?> PublicUrlAsync(Guid? branchId, CancellationToken ct)
    {
        var url = await Settings.GetAsync(branchId, "crm.messaging.public_url", ct);
        return string.IsNullOrWhiteSpace(url) ? null : url.Trim().TrimEnd('/');
    }
}
