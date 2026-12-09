using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>Company and branch for the caller: the terminal's branch, or the default branch for head-office users.</summary>
public sealed class FrontDeskScope
{
    private readonly ICurrentUser _user;
    private readonly IBranchDirectory _branches;
    private Guid? _branch;

    public FrontDeskScope(ICurrentUser user, IBranchDirectory branches) { _user = user; _branches = branches; }

    private Guid? _company;

    public Guid CompanyId => _company ?? _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");

    /// <summary>
    /// For callers without a signed-in user (the booking site, channel managers): the rest of this request works for this company and branch.
    /// </summary>
    internal void ActFor(Guid companyId, Guid branchId) { _company = companyId; _branch = branchId; }
    internal bool IsActing => _company is not null;

    public async Task<Guid> BranchIdAsync(CancellationToken ct)
    {
        if (_company is not null && _branch is { } acting) return acting;
        if (_user.BranchId is { } b) return b;
        _branch ??= (await _branches.GetDefaultAsync(ct))?.BranchId ?? throw new InvalidOperationException("No branch is set up.");
        return _branch.Value;
    }
}
