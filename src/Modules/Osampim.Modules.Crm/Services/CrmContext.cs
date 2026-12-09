using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Security;

namespace Osampim.Modules.Crm.Services;

/// <summary>The signed-in user's view of CRM (company, branch, permissions, settings).</summary>
public sealed class CrmContext
{
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly IBranchDirectory _branches;
    private readonly IUserDirectory _users;
    private readonly IPayablesGateway _accounts;
    private string? _name;

    public CrmContext(ICurrentUser user, IClock clock, IBranchDirectory branches, IUserDirectory users, INumberSequences numbers, ISettingsReader settings, IPayablesGateway accounts,
        IJournalPoster journals, IGuestDirectory guests)
    {
        _user = user; _clock = clock; _branches = branches; _users = users; _accounts = accounts; Numbers = numbers; Settings = settings; Journals = journals; Guests = guests;
    }

    public INumberSequences Numbers { get; }
    public ISettingsReader Settings { get; }
    public IJournalPoster Journals { get; }
    public IGuestDirectory Guests { get; }
    public Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    public Guid? UserId => _user.UserId;
    public bool Has(string permission) => _user.Has(permission);
    /// <summary>Phone numbers and e-mail addresses are shown in full to CRM managers only.</summary>
    public bool SeesContacts => _user.Has(Permissions.CrmManage);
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

    public async Task<IReadOnlyList<UserRef>> StaffAsync(string permission, CancellationToken ct) => await _users.WithPermissionAsync(permission, null, ct);

    public async Task<string?> UserNameOfAsync(Guid id, CancellationToken ct) => (await _users.GetNamesAsync(new[] { id }, ct)).GetValueOrDefault(id);

    public async Task<IReadOnlyList<PayableAccountInfo>> MoneyAccountsAsync(CancellationToken ct) =>
        (await _accounts.AccountsAsync(ct)).Where(a => a.SubType is "Cash" or "Bank" or "MobileMoney" or "PettyCash").ToList();
}
