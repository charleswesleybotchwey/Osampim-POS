using Osampim.Shared.Results;

namespace Osampim.Modules.Sales.Events;

public sealed record TableRef(Guid Id, Guid OutletId, string Name, string AreaName, int Seats);

public sealed record IntakeLine(Guid ProductId, decimal Qty, IReadOnlyList<Guid> ModifierIds, string? Notes);

/// <summary>
/// An order taken outside the till (a guest's QR order) that staff have accepted. With a table it joins the table's open bill
/// (or <c>TargetOrderId</c>), otherwise a new takeaway bill is opened for the customer.
/// </summary>
public sealed record IntakeRequest(Guid OutletId, Guid? TableId, Guid? TargetOrderId, string? CustomerName, string? CustomerPhone, string? Note,
    IReadOnlyList<IntakeLine> Lines, bool SendToKitchen, Guid NewOrderId);

public sealed record IntakeResult(Guid OrderId, string Number, bool NewBill, bool Sent);
public sealed record OpenBillRef(Guid OrderId, string Number, decimal Total, Guid? WaiterId);

/// <summary>Puts accepted outside orders onto bills. Runs as the signed-in staff member, with their rights and outlet.</summary>
public interface IOrderIntake
{
    Task<IReadOnlyList<TableRef>> TablesAsync(Guid companyId, Guid outletId, CancellationToken ct);
    Task<TableRef?> TableAsync(Guid companyId, Guid tableId, CancellationToken ct);
    Task<IReadOnlyList<OpenBillRef>> OpenBillsAsync(Guid companyId, Guid tableId, CancellationToken ct);
    Task<Result<IntakeResult>> PlaceAsync(IntakeRequest request, CancellationToken ct);
}
