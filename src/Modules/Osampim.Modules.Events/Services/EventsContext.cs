using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Events.Services;

public sealed class EventsContext
{
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly IBranchDirectory _branches;
    private readonly IUserDirectory _users;
    private readonly ISettingsReader _settings;
    private readonly IPayablesGateway _accounts;
    private readonly ITaxDirectory _taxes;
    private string? _name;

    public EventsContext(ICurrentUser user, IClock clock, IBranchDirectory branches, IUserDirectory users, INumberSequences numbers, ISettingsReader settings, IPayablesGateway accounts,
        IJournalPoster journals, ITaxDirectory taxes)
    {
        _user = user; _clock = clock; _branches = branches; _users = users; _settings = settings; _accounts = accounts; _taxes = taxes; Numbers = numbers; Journals = journals;
    }

    public INumberSequences Numbers { get; }
    public IJournalPoster Journals { get; }
    public Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    public Guid? UserId => _user.UserId;
    public bool Has(string permission) => _user.Has(permission);
    public DateTimeOffset Now => _clock.UtcNow;
    public DateOnly Today => DateOnly.FromDateTime(_clock.Now.DateTime);
    public DateOnly DateOf(DateTimeOffset at) => DateOnly.FromDateTime(at.ToOffset(_clock.Now.Offset).DateTime);

    public async Task<Guid> BranchAsync(CancellationToken ct) =>
        _user.BranchId ?? (await _branches.GetDefaultAsync(ct))?.BranchId ?? throw new InvalidOperationException("No branch is set up.");

    public async Task<string> UserNameAsync(CancellationToken ct)
    {
        if (_name is not null) return _name;
        if (_user.UserId is { } id && (await _users.GetNamesAsync(new[] { id }, ct)).TryGetValue(id, out var n)) return _name = n;
        return _name = _user.Username ?? "System";
    }

    public async Task<string> SettingAsync(string key, string fallback, CancellationToken ct) => await _settings.GetAsync(await BranchAsync(ct), key, ct) ?? fallback;
    public async Task<decimal> DepositPercentAsync(CancellationToken ct) => decimal.TryParse(await SettingAsync("events.deposit_percent", "50", ct), out var p) ? p : 50;
    public async Task<int> IntSettingAsync(string key, int fallback, CancellationToken ct) => int.TryParse(await SettingAsync(key, fallback.ToString(), ct), out var v) ? v : fallback;
    public async Task<bool> PricesIncludeTaxAsync(CancellationToken ct) => bool.TryParse(await SettingAsync("events.prices_include_tax", "false", ct), out var b) && b;
    public Task<IReadOnlyList<TaxComponentInfo>> TaxesAsync(CancellationToken ct) => _taxes.GetActiveAsync(CompanyId, ct);

    public async Task<PayableAccountInfo?> MoneyAccountAsync(Guid id, CancellationToken ct) =>
        (await _accounts.AccountsAsync(ct)).FirstOrDefault(a => a.Id == id && a.SubType is "Cash" or "Bank" or "MobileMoney" or "PettyCash");
    public async Task<IReadOnlyList<PayableAccountInfo>> MoneyAccountsAsync(CancellationToken ct) =>
        (await _accounts.AccountsAsync(ct)).Where(a => a.SubType is "Cash" or "Bank" or "MobileMoney" or "PettyCash").ToList();
}
