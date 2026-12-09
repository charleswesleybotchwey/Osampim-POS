namespace Osampim.Modules.FrontDesk.Contracts;

/// <summary>The guest record shared by every department: the front desk owns it (identity, ID documents, company link), CRM, POS and events read and extend it.</summary>
public sealed record GuestInfo(Guid Id, string FullName, string? Phone, string? Email, string? Nationality, string? Address, Guid? CorporateAccountId, string? CorporateName,
    bool IsVip, string? Notes, DateTimeOffset CreatedAt);

/// <summary>Contact details CRM, POS and events may set. ID documents stay with the front desk.</summary>
public sealed record GuestBasics(string FullName, string? Phone, string? Email, string? Nationality, string? Address, Guid? CorporateAccountId, string? Notes);

/// <summary>A booking or stay of the guest, for the guest's history.</summary>
public sealed record GuestStayInfo(Guid ReservationId, string Number, string Status, DateOnly Arrival, DateOnly Departure, string Rooms, decimal Total, Guid BranchId);

public interface IGuestDirectory
{
    Task<IReadOnlyDictionary<Guid, GuestInfo>> GetAsync(Guid companyId, IReadOnlyCollection<Guid> ids, CancellationToken ct);
    /// <summary>Name, phone or e-mail contains the text (phones also match without spaces or the leading 0/+233).</summary>
    Task<IReadOnlyList<GuestInfo>> SearchAsync(Guid companyId, string? search, int take, CancellationToken ct);
    /// <summary>Guests whose phone or e-mail is the same as the given ones (duplicate check).</summary>
    Task<IReadOnlyList<GuestInfo>> MatchesAsync(Guid companyId, string? phone, string? email, CancellationToken ct);
    /// <summary>Creates (id null) or updates the guest's contact details.</summary>
    Task<Osampim.Shared.Results.Result<GuestInfo>> SaveAsync(Guid companyId, Guid? id, GuestBasics basics, CancellationToken ct);
    Task SetVipAsync(Guid companyId, Guid guestId, bool vip, CancellationToken ct);
    Task<IReadOnlyList<GuestStayInfo>> StaysAsync(Guid companyId, Guid guestId, CancellationToken ct);
}
