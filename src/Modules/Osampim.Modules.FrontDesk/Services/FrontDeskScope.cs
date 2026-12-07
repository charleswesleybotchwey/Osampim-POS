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

    public Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");

    public async Task<Guid> BranchIdAsync(CancellationToken ct)
    {
        if (_user.BranchId is { } b) return b;
        _branch ??= (await _branches.GetDefaultAsync(ct))?.BranchId ?? throw new InvalidOperationException("No branch is set up.");
        return _branch.Value;
    }
}
