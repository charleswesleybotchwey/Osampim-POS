using Osampim.Shared.Domain;
using Osampim.Shared.Results;

namespace Osampim.Modules.FrontDesk.Contracts;

/// <summary>A line of the guest's bill as they see it: charges positive, payments and credits negative.</summary>
public sealed record GuestFolioLine(DateOnly Date, string Description, decimal Amount);

public sealed record GuestRequestView(Guid Id, string Kind, string? Details, DateTimeOffset? RequestedFor, string Status, string? Response, DateTimeOffset CreatedAt, DateTimeOffset? HandledAt);

/// <summary>What the guest's own stay page shows (reached with the private link given at check-in).</summary>
public sealed record GuestStayView(Guid StayId, Guid CompanyId, Guid BranchId, Guid FolioId, string FolioNumber, string GuestName, string RoomNumber, string RoomType, DateOnly Arrival,
    DateOnly Departure, string Status, bool DoNotDisturb, decimal Balance, IReadOnlyList<GuestFolioLine> Folio, IReadOnlyList<GuestRequestView> Requests);

/// <summary>
/// Kind: Cleaning, Towels, Amenities, Turndown, Maintenance, LateCheckout, WakeUp, Transport, Concierge, Checkout.
/// RequestedFor: the time for a wake-up call, late check-out, pick-up or express check-out.
/// </summary>
public sealed record GuestRequestInput(Guid Id, string Kind, string? Details, DateTimeOffset? RequestedFor);

/// <summary>The in-house guest's self-service (FrontDesk implements it). Every call is by the stay's private token; a checked-out stay is read-only.</summary>
public interface IGuestStays
{
    Task<GuestStayView?> StayAsync(string token, CancellationToken ct);
    Task<Result<GuestRequestView>> RequestAsync(string token, GuestRequestInput request, CancellationToken ct);
    Task<Result> CancelRequestAsync(string token, Guid requestId, CancellationToken ct);
    Task<Result> SetDoNotDisturbAsync(string token, bool on, CancellationToken ct);
    /// <summary>Records a payment the guest made from their page (purpose GuestFolio) once the gateway confirms it. Repeating is harmless.</summary>
    Task<Result> AddGatewayPaymentAsync(Guid companyId, Guid branchId, Guid folioId, Guid chargeId, CancellationToken ct);
}

/// <summary>A guest reported something not working in their room; Maintenance opens a ticket for it.</summary>
public sealed record GuestIssueReported(Guid CompanyId, Guid BranchId, Guid RequestId, Guid RoomId, string RoomNumber, string GuestName, string Details) : DomainEvent;
