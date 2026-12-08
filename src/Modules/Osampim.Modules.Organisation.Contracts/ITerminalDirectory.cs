namespace Osampim.Modules.Organisation.Contracts;

/// <summary>What other modules may know about a terminal/device without touching Organisation's tables.</summary>
public sealed record TerminalInfo(Guid TerminalId, string Code, string Name, Guid OutletId, string OutletName, Guid BranchId, string BranchName, Guid CompanyId, bool IsActive);

public interface ITerminalDirectory
{
    Task<TerminalInfo?> FindByDeviceKeyAsync(string deviceKey, CancellationToken ct);
    Task<TerminalInfo?> FindByIdAsync(Guid terminalId, CancellationToken ct);
    Task TouchAsync(Guid terminalId, string? appVersion, CancellationToken ct);
}

public sealed record BranchInfo(Guid BranchId, Guid CompanyId, string Code, string Name, string Currency, string TimeZone);

public sealed record OutletInfo(Guid OutletId, Guid BranchId, string Code, string Name, string Type, bool IsActive, bool SendToKitchen = true, bool TrackTables = false);

public interface IBranchDirectory
{
    Task<IReadOnlyList<OutletInfo>> ListOutletsAsync(Guid? branchId, CancellationToken ct);
    Task<BranchInfo?> GetDefaultAsync(CancellationToken ct);
    Task<BranchInfo?> FindAsync(Guid branchId, CancellationToken ct);
    Task<IReadOnlyList<BranchInfo>> ListAsync(CancellationToken ct);
}
