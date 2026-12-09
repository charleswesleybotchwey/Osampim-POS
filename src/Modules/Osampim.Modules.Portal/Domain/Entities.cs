using Osampim.Shared.Domain;

namespace Osampim.Modules.Portal.Domain;

/// <summary>RoomService: the hidden point behind room-service orders from guests' stay pages (one per outlet; it has no public code).</summary>
public enum QrKind { Table = 1, Pickup = 2, RoomService = 3 }
public enum RequestKind { Order = 1, CallWaiter = 2, Bill = 3 }
public enum RequestStatus { Pending = 1, Accepted = 2, Rejected = 3, Done = 4, Expired = 5 }
public enum EnquiryKind { Event = 1, Group = 2, General = 3 }
public enum EnquiryStatus { New = 1, Contacted = 2, Converted = 3, Closed = 4 }
public enum BookingState { Held = 1, Confirmed = 2, Cancelled = 3, Expired = 4, Completed = 5 }
public enum PushStatus { Pending = 1, Sent = 2, Failed = 3 }
public enum MappingKind { Room = 1, Rate = 2 }

/// <summary>The public booking site of one branch: what guests read, and what may be done online.</summary>
public sealed class Site
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Tagline { get; set; }
    public string? About { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? WhatsApp { get; set; }
    public string? HeroImageUrl { get; set; }
    public string? AccentColor { get; set; }
    public bool BookingEnabled { get; set; }
    /// <summary>Hours an unpaid online booking holds its rooms before it is released.</summary>
    public int HoldHours { get; set; } = 24;
    public string? PaymentInstructions { get; set; }
    public string? Terms { get; set; }
    public bool EnquiriesEnabled { get; set; } = true;
    public bool QrEnabled { get; set; }
    /// <summary>Off: the QR code shows the menu only (guests can still call a waiter or ask for the bill).</summary>
    public bool QrOrdering { get; set; } = true;
    public bool QrSendToKitchen { get; set; } = true;
    // Sprint 4.4 — what in-house guests see on their stay page
    public string? WifiName { get; set; }
    public string? WifiPassword { get; set; }
    /// <summary>"11:00" — shown to guests and the latest time offered without a late check-out.</summary>
    public string? CheckoutTime { get; set; }
    /// <summary>The outlet whose menu guests order room service from (null: no room service from the stay page).</summary>
    public Guid? RoomServiceOutletId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedByName { get; set; }
}

/// <summary>A picture uploaded for the site, room types or menu items, served publicly from /api/public/images/{id}.</summary>
public sealed class Image
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public int Size { get; set; }
    public byte[] Bytes { get; set; } = Array.Empty<byte>();
    public DateTimeOffset UploadedAt { get; set; }
    public string UploadedByName { get; set; } = string.Empty;
}

/// <summary>A printed QR code: a table (orders join the table's bill) or a pick-up counter (takeaway with the customer's name).</summary>
public sealed class QrPoint
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid OutletId { get; set; }
    public Guid? TableId { get; set; }
    public QrKind Kind { get; set; }
    public string Label { get; set; } = string.Empty;
    /// <summary>Unguessable code in the printed link; rotating it retires old prints.</summary>
    public string Token { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>What a guest sent from a QR code: an order for staff to accept, or a call for a waiter or the bill.</summary>
public sealed class GuestRequest : Entity
{
    public GuestRequest() { }
    public GuestRequest(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid OutletId { get; set; }
    public Guid QrPointId { get; set; }
    public Guid? TableId { get; set; }
    public string Label { get; set; } = string.Empty;
    public RequestKind Kind { get; set; }
    public RequestStatus Status { get; set; } = RequestStatus.Pending;
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public string? Note { get; set; }
    /// <summary>The items as the guest chose them, with names and prices at the time (JSON array of RequestItem).</summary>
    public string ItemsJson { get; set; } = "[]";
    public int ItemCount { get; set; }
    public decimal EstimatedTotal { get; set; }
    /// <summary>Lets the guest's phone follow the request without seeing anyone else's.</summary>
    public string AccessKey { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? HandledAt { get; set; }
    public Guid? HandledBy { get; set; }
    public string? HandledByName { get; set; }
    public string? RejectReason { get; set; }
    public Guid? OrderId { get; set; }
    public string? OrderNumber { get; set; }
    /// <summary>Room service: the stay that ordered (its page shows the order's progress).</summary>
    public Guid? StayId { get; set; }
}

/// <summary>A booking made on the site: the guest's private link and the deposit hold.</summary>
public sealed class OnlineBooking
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ReservationId { get; set; }
    public string Number { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
    public Guid GuestId { get; set; }
    public string GuestName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public DateOnly Arrival { get; set; }
    public DateOnly Departure { get; set; }
    public decimal GrandTotal { get; set; }
    public decimal DepositRequired { get; set; }
    public BookingState State { get; set; } = BookingState.Held;
    public DateTimeOffset? HoldUntil { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public string LastStatus { get; set; } = string.Empty;
}

/// <summary>A question from the site: an event, a group stay, or anything else. Staff follow up.</summary>
public sealed class Enquiry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public EnquiryKind Kind { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public DateOnly? EventDate { get; set; }
    public int? Guests { get; set; }
    public string Message { get; set; } = string.Empty;
    public EnquiryStatus Status { get; set; } = EnquiryStatus.New;
    public string? StaffNote { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? HandledAt { get; set; }
    public string? HandledByName { get; set; }
}

/// <summary>A channel manager (or OTA) connected to one branch: it calls our API with a key, and we push changes to its webhook.</summary>
public sealed class ChannelConnection
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>Booking source given to its reservations (BookingCom, Expedia, Airbnb, TravelAgent, Other).</summary>
    public string Source { get; set; } = "Other";
    /// <summary>First characters of the API key, to find the connection; the key itself is kept only as a hash.</summary>
    public string KeyPrefix { get; set; } = string.Empty;
    public string KeyHash { get; set; } = string.Empty;
    public string? WebhookUrl { get; set; }
    /// <summary>Signs webhook bodies (HMAC-SHA256) so the receiver can trust them.</summary>
    public string Secret { get; set; } = string.Empty;
    public bool PushAvailability { get; set; } = true;
    public bool PushReservations { get; set; } = true;
    public int HorizonDays { get; set; } = 365;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastInboundAt { get; set; }
    public DateTimeOffset? LastPushAt { get; set; }
    public string? LastError { get; set; }
}

/// <summary>The channel's code for one of our room types or rate plans.</summary>
public sealed class ChannelMapping
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConnectionId { get; set; }
    public MappingKind Kind { get; set; }
    public string ExternalCode { get; set; } = string.Empty;
    public Guid InternalId { get; set; }
}

/// <summary>A webhook waiting to go out: availability and rates for a date range (merged while pending), or a reservation change.</summary>
public sealed class ChannelPush
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConnectionId { get; set; }
    public Guid CompanyId { get; set; }
    public string Topic { get; set; } = string.Empty;
    public Guid? ReservationId { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public PushStatus Status { get; set; } = PushStatus.Pending;
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public string? LastError { get; set; }
    public int? ResponseCode { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
}

/// <summary>What a channel sent us, kept for troubleshooting.</summary>
public sealed class ChannelLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConnectionId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? ExternalReference { get; set; }
    public bool Ok { get; set; }
    public string Message { get; set; } = string.Empty;
    public Guid? ReservationId { get; set; }
    public DateTimeOffset At { get; set; }
}

/// <summary>Sprint 4.4 — the digital concierge: hotel information and local recommendations shown on guests' stay pages.</summary>
public sealed class GuideEntry : Entity
{
    public GuideEntry() { }
    public GuideEntry(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    /// <summary>Hotel, Dining, Wellness, Transport, Explore, Emergency.</summary>
    public string Category { get; set; } = "Hotel";
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string? Hours { get; set; }
    public string? Phone { get; set; }
    public string? Url { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedByName { get; set; }
}
