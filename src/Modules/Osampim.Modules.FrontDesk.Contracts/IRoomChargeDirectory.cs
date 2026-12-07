namespace Osampim.Modules.FrontDesk.Contracts;

/// <summary>An in-house room an outlet may charge a bill to.</summary>
public sealed record RoomChargeTarget(Guid FolioId, string FolioNumber, Guid BranchId, string RoomNumber, string GuestName, DateOnly Departure, bool AllowCharges, bool IsOpen);

/// <summary>What the POS may know about in-house guests (FrontDesk implements it). The charge itself reaches the folio through the OrderClosed event.</summary>
public interface IRoomChargeDirectory
{
    Task<IReadOnlyList<RoomChargeTarget>> InHouseAsync(Guid companyId, Guid branchId, CancellationToken ct);
    Task<RoomChargeTarget?> FindAsync(Guid companyId, Guid folioId, CancellationToken ct);
}
