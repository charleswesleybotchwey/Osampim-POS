using Microsoft.Extensions.Configuration;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Cloud.Services;

/// <summary>The caller, the clock and whether this server is the owners' cloud hub (Deployment:Mode = Cloud).</summary>
public sealed class CloudContext
{
    private readonly ICurrentUser _user;
    private readonly IUserDirectory _users;
    private readonly IConfiguration _config;
    private string? _name;

    public CloudContext(ICurrentUser user, IUserDirectory users, IClock clock, IConfiguration config, ISettingsReader settings, IBranchDirectory branches)
    {
        _user = user; _users = users; _config = config; Clock = clock; Settings = settings; Branches = branches;
    }

    public IClock Clock { get; }
    public ISettingsReader Settings { get; }
    public IBranchDirectory Branches { get; }
    public bool IsHub => string.Equals(_config["Deployment:Mode"], "Cloud", StringComparison.OrdinalIgnoreCase);
    public Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    public Guid? BranchId => _user.BranchId;
    public DateTimeOffset Now => Clock.UtcNow;
    public DateOnly Today => DateOnly.FromDateTime(Clock.Now.DateTime);

    public async Task<string> UserNameAsync(CancellationToken ct)
    {
        if (_name is not null) return _name;
        if (_user.UserId is { } id && (await _users.GetNamesAsync(new[] { id }, ct)).TryGetValue(id, out var n)) return _name = n;
        return _name = _user.Username ?? "System";
    }

    public async Task<CloudMath.AlertSettings> AlertSettingsAsync(CancellationToken ct)
    {
        async Task<decimal> D(string key, decimal fallback) => decimal.TryParse(await Settings.GetAsync(null, key, ct), System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0 ? v : fallback;
        return new CloudMath.AlertSettings((int)await D("cloud.offline_minutes", 30), await D("cloud.alert_cash_short", 50), (int)await D("cloud.alert_backlog", 500));
    }
}
