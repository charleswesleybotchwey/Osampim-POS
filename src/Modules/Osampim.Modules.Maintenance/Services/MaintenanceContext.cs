using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Security;

namespace Osampim.Modules.Maintenance.Services;

public sealed class MaintenanceContext
{
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly IBranchDirectory _branches;
    private readonly IUserDirectory _users;
    private readonly ISettingsReader _settings;
    private readonly IPayablesGateway _accounts;
    private string? _name;

    public MaintenanceContext(ICurrentUser user, IClock clock, IBranchDirectory branches, IUserDirectory users, INumberSequences numbers, ISettingsReader settings,
        IPayablesGateway accounts, IJournalPoster journals, IRoomBlocks rooms)
    {
        _user = user; _clock = clock; _branches = branches; _users = users; _settings = settings; _accounts = accounts; Numbers = numbers; Journals = journals; Rooms = rooms;
    }

    public INumberSequences Numbers { get; }
    public IJournalPoster Journals { get; }
    public IRoomBlocks Rooms { get; }
    public Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    public Guid? UserId => _user.UserId;
    public bool Has(string permission) => _user.Has(permission);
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
    public async Task<IReadOnlyList<UserRef>> TechniciansAsync(CancellationToken ct) => await _users.WithPermissionAsync(Permissions.MaintenanceManage, await BranchAsync(ct), ct);

    public async Task<string> SettingAsync(string key, string fallback, CancellationToken ct) => await _settings.GetAsync(await BranchAsync(ct), key, ct) ?? fallback;

    public async Task<IReadOnlyList<string>> CategoriesAsync(CancellationToken ct) =>
        (await SettingAsync("maintenance.categories", "Electrical,Plumbing,Air conditioning,Carpentry,Generator,Other", ct)).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>A cash, bank or mobile money account, or null if the id is not one.</summary>
    public async Task<PayableAccountInfo?> MoneyAccountAsync(Guid id, CancellationToken ct) =>
        (await _accounts.AccountsAsync(ct)).FirstOrDefault(a => a.Id == id && a.SubType is "Cash" or "Bank" or "MobileMoney" or "PettyCash");

    public async Task<IReadOnlyList<PayableAccountInfo>> MoneyAccountsAsync(CancellationToken ct) =>
        (await _accounts.AccountsAsync(ct)).Where(a => a.SubType is "Cash" or "Bank" or "MobileMoney" or "PettyCash").ToList();
}
