using System.Globalization;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Hr.Services;

/// <summary>Who, where and when for HR services, and the HR/payroll settings.</summary>
public sealed class HrContext
{
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly IBranchDirectory _branches;
    private readonly ISettingsReader _settings;
    private readonly IUserDirectory _users;
    private string? _name;

    public HrContext(ICurrentUser user, IClock clock, IBranchDirectory branches, ISettingsReader settings, IUserDirectory users, INumberSequences numbers)
    {
        _user = user; _clock = clock; _branches = branches; _settings = settings; _users = users; Numbers = numbers;
    }

    public INumberSequences Numbers { get; }
    public Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    public Guid? UserId => _user.UserId;
    public bool Has(string permission) => _user.Has(permission);
    public DateTimeOffset Now => _clock.UtcNow;
    public DateTime LocalNow => _clock.Now.DateTime;
    public DateOnly Today => DateOnly.FromDateTime(_clock.Now.DateTime);
    public DateTime Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, _clock.TimeZone).DateTime;
    public DateTimeOffset FromLocal(DateTime local) => new(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), _clock.TimeZone.GetUtcOffset(local));

    public async Task<Guid> BranchAsync(CancellationToken ct) =>
        _user.BranchId ?? (await _branches.GetDefaultAsync(ct))?.BranchId ?? throw new InvalidOperationException("No branch is set up.");

    public async Task<string> UserNameAsync(CancellationToken ct)
    {
        if (_name is not null) return _name;
        if (_user.UserId is { } id && (await _users.GetNamesAsync(new[] { id }, ct)).TryGetValue(id, out var n)) return _name = n;
        return _name = _user.Username ?? "System";
    }

    public Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IEnumerable<Guid> ids, CancellationToken ct) => _users.GetNamesAsync(ids, ct);

    public async Task<string?> SettingAsync(string key, CancellationToken ct) => await _settings.GetAsync(_user.BranchId, key, ct);

    public async Task<decimal> NumberAsync(string key, decimal fallback, CancellationToken ct) =>
        decimal.TryParse(await SettingAsync(key, ct), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v >= 0 ? v : fallback;

    public async Task<HrMath.PayRules> PayRulesAsync(CancellationToken ct) => new(
        await NumberAsync("hr.ssnit_employee_percent", 5.5m, ct), await NumberAsync("hr.ssnit_employer_percent", 13m, ct),
        HrMath.ParseBands(await SettingAsync("hr.paye_bands", ct)), await NumberAsync("hr.nonresident_paye_percent", 25m, ct),
        await NumberAsync("hr.monthly_hours", 176m, ct), await NumberAsync("hr.overtime_multiplier", 1.5m, ct));

    public async Task<ISet<DayOfWeek>> WorkDaysAsync(CancellationToken ct) => HrMath.ParseWorkDays(await SettingAsync("hr.work_days", ct));
}
