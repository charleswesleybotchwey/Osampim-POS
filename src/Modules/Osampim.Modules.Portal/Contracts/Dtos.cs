using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Portal.Domain;

namespace Osampim.Modules.Portal.Dtos;

// ================= public: booking site =================

public sealed record BranchLinkDto(string Code, string Name);
public sealed record PublicSiteDto(string BranchCode, string BranchName, string Currency, string Title, string? Tagline, string? About, string? Address, string? Phone, string? Email,
    string? WhatsApp, string? HeroImageUrl, string? AccentColor, bool BookingEnabled, bool EnquiriesEnabled, string? Terms, string? PaymentInstructions, int HoldHours,
    IReadOnlyList<OnlineRoomType> RoomTypes, IReadOnlyList<BranchLinkDto> Branches);

public sealed record PublicRoomRequest(Guid RoomTypeId, Guid RatePlanId, int Adults, int Children, int Quantity = 1);
public sealed record PublicGuest(string FullName, string? Phone, string? Email, string? Nationality);
/// <summary><c>Website</c> is a trap field: people leave it empty, form-filling robots do not.</summary>
public sealed record PublicBookingRequest(string? Branch, DateOnly Arrival, DateOnly Departure, List<PublicRoomRequest> Rooms, PublicGuest Guest, string? SpecialRequests,
    TimeOnly? Eta, bool AcceptTerms, string? Website = null);
public sealed record PublicBookingCreatedDto(string Token, string Number, string Status);
public sealed record PublicBookingDto(string Token, OnlineBookingView Booking, string State, DateTimeOffset? HoldUntil, string Currency, string SiteTitle, string? PaymentInstructions,
    string? Phone, string? Email, string? WhatsApp, PublicPayOptions? Pay = null);
/// <summary>Paying the deposit online: offered when a gateway is set up and a deposit is still due.</summary>
public sealed record PublicPayOptions(decimal AmountDue, bool MobileMoney, bool Card, IReadOnlyList<string> Networks);
/// <summary>Channel: MobileMoney (prompt to the phone) or Link (card or mobile money on the provider's page).</summary>
public sealed record PublicPayRequest(string Channel, string? Phone, string? Network, string? Email);
public sealed record PublicOtpRequest(string Otp);
public sealed record PublicChargeDto(Guid Id, string Status, string? Message, string? CheckoutUrl, bool NeedsOtp, decimal Amount, string? Network, string? PhoneMasked);
public sealed record PublicCancelRequest(string? Reason);

public sealed record PublicEnquiryRequest(string? Branch, EnquiryKind Kind, string Name, string? Phone, string? Email, DateOnly? EventDate, int? Guests, string Message, string? Website = null);

// ================= public: QR =================

public sealed record PublicQrDto(string Token, QrKind Kind, string Label, string OutletName, string SiteTitle, string? AccentColor, string Currency, bool Ordering, PublicMenu Menu);
public sealed record RequestItemInput(Guid ProductId, int Qty, List<Guid>? ModifierIds, string? Notes);
public sealed record PublicRequestInput(RequestKind Kind, List<RequestItemInput>? Items, string? Name, string? Phone, string? Note, string? Website = null);
/// <summary>An item as the guest ordered it (kept with the request).</summary>
public sealed record RequestItem(Guid ProductId, string Name, int Qty, decimal UnitPrice, List<Guid> ModifierIds, List<string> Modifiers, string? Notes, decimal LineTotal);
public sealed record PublicRequestCreatedDto(Guid Id, string Key, RequestStatus Status);
public sealed record PublicRequestDto(Guid Id, RequestKind Kind, RequestStatus Status, DateTimeOffset CreatedAt, DateTimeOffset? HandledAt, string? RejectReason, string? OrderNumber,
    IReadOnlyList<RequestItem> Items, decimal EstimatedTotal);

// ================= staff =================

public sealed record SiteDto(Guid? Id, Guid BranchId, string BranchCode, string Title, string? Tagline, string? About, string? Address, string? Phone, string? Email, string? WhatsApp,
    string? HeroImageUrl, string? AccentColor, bool BookingEnabled, int HoldHours, string? PaymentInstructions, string? Terms, bool EnquiriesEnabled, bool QrEnabled, bool QrOrdering,
    bool QrSendToKitchen, DateTimeOffset? UpdatedAt, string? UpdatedByName, string? PublicUrl,
    string? WifiName = null, string? WifiPassword = null, string? CheckoutTime = null, Guid? RoomServiceOutletId = null);
public sealed record SaveSiteRequest(Guid? BranchId, string Title, string? Tagline, string? About, string? Address, string? Phone, string? Email, string? WhatsApp, string? HeroImageUrl,
    string? AccentColor, bool BookingEnabled, int HoldHours, string? PaymentInstructions, string? Terms, bool EnquiriesEnabled, bool QrEnabled, bool QrOrdering, bool QrSendToKitchen,
    string? WifiName = null, string? WifiPassword = null, string? CheckoutTime = null, Guid? RoomServiceOutletId = null);

public sealed record UploadImageRequest(string FileName, string DataBase64);
public sealed record ImageDto(Guid Id, string Url, string FileName, string ContentType, int Size, DateTimeOffset UploadedAt);

public sealed record QrPointDto(Guid Id, Guid OutletId, Guid? TableId, QrKind Kind, string Label, string Token, string Path, bool IsActive, DateTimeOffset CreatedAt);
public sealed record GenerateQrRequest(Guid OutletId);
public sealed record AddPickupRequest(Guid OutletId, string Label);
public sealed record UpdateQrRequest(string Label, bool IsActive);

public sealed record GuestRequestDto(Guid Id, Guid OutletId, Guid? TableId, string Label, RequestKind Kind, RequestStatus Status, string? CustomerName, string? CustomerPhone,
    string? Note, IReadOnlyList<RequestItem> Items, int ItemCount, decimal EstimatedTotal, DateTimeOffset CreatedAt, DateTimeOffset? HandledAt, string? HandledByName,
    string? RejectReason, Guid? OrderId, string? OrderNumber);
public sealed record AcceptRequest(Guid? TargetOrderId, bool? SendToKitchen);
public sealed record RejectRequest(string Reason);
public sealed record OpenBillDto(Guid OrderId, string Number, decimal Total);

public sealed record OnlineBookingDto(Guid Id, Guid ReservationId, string Number, string GuestName, string? Email, string? Phone, DateOnly Arrival, DateOnly Departure,
    decimal GrandTotal, decimal DepositRequired, BookingState State, string LastStatus, DateTimeOffset? HoldUntil, DateTimeOffset CreatedAt, DateTimeOffset? ConfirmedAt, string Link);

public sealed record EnquiryDto(Guid Id, EnquiryKind Kind, string Name, string? Phone, string? Email, DateOnly? EventDate, int? Guests, string Message, EnquiryStatus Status,
    string? StaffNote, DateTimeOffset CreatedAt, DateTimeOffset? HandledAt, string? HandledByName);
public sealed record UpdateEnquiryRequest(EnquiryStatus Status, string? StaffNote);

public sealed record ChannelDto(Guid Id, Guid BranchId, string Name, string Source, string KeyPrefix, string? WebhookUrl, bool PushAvailability, bool PushReservations, int HorizonDays,
    bool IsActive, DateTimeOffset CreatedAt, DateTimeOffset? LastInboundAt, DateTimeOffset? LastPushAt, string? LastError, int PendingPushes, int FailedPushes);
public sealed record SaveChannelRequest(string Name, string Source, string? WebhookUrl, bool PushAvailability, bool PushReservations, int HorizonDays, bool IsActive = true);
/// <summary>The API key and webhook secret are shown once, when created or rotated.</summary>
public sealed record ChannelSecretsDto(ChannelDto Channel, string ApiKey, string WebhookSecret);
public sealed record MappingDto(MappingKind Kind, string ExternalCode, Guid InternalId, string? InternalCode, string? InternalName);
public sealed record SaveMappingRequest(MappingKind Kind, string ExternalCode, Guid InternalId);
public sealed record PushDto(Guid Id, string Topic, DateOnly? FromDate, DateOnly? ToDate, Guid? ReservationId, PushStatus Status, int Attempts, DateTimeOffset NextAttemptAt,
    string? LastError, int? ResponseCode, DateTimeOffset CreatedAt, DateTimeOffset? SentAt);
public sealed record ChannelLogDto(Guid Id, string Action, string? ExternalReference, bool Ok, string Message, Guid? ReservationId, DateTimeOffset At);
public sealed record ChannelActivityDto(IReadOnlyList<PushDto> Pushes, IReadOnlyList<ChannelLogDto> Inbound);
public sealed record PushNowRequest(DateOnly? From, DateOnly? To);
public sealed record TestResultDto(bool Ok, int? StatusCode, string Message);

public sealed record OverviewDto(int PendingRequests, int HeldBookings, int BookingsToday, int NewEnquiries, int ActiveChannels, int FailedPushes, bool SiteReady, bool BookingEnabled, bool QrEnabled);
public sealed record RunResultDto(int Expired, int Pushed, int Failed, int StaleRequests);

// ================= channel API =================

public sealed record ChannelGuestInput(string Name, string? Phone, string? Email, string? Nationality);
public sealed record ChannelRoomInput(string RoomCode, string RateCode, DateOnly Arrival, DateOnly Departure, int Adults, int Children, decimal? Amount, string? GuestName);
/// <summary>action: new, modify or cancel. A "new" for a reference we already hold is treated as a modification (channels resend).</summary>
public sealed record ChannelReservationInput(string Action, string Reference, ChannelGuestInput? Guest, List<ChannelRoomInput>? Rooms, string? Notes, decimal? AmountPaid, string? Reason);
public sealed record ChannelReservationResultDto(bool Ok, string ReservationNumber, string Status, bool Created, IReadOnlyList<string> Warnings);
public sealed record ChannelProductDto(string Kind, string Code, string Name, string? MappedCode, int? MaxOccupancy);
public sealed record AriRateOut(string RateCode, IReadOnlyList<decimal> Amounts);
public sealed record AriRoomOut(string RoomCode, string Name, int Rooms, IReadOnlyList<int> Available, IReadOnlyList<AriRateOut> Rates);
/// <summary>Availability and rates sent to (or fetched by) a channel: one value per night From..To-1. A rate of 0 closes that night.</summary>
public sealed record AriPayload(string Event, string Branch, DateOnly From, DateOnly To, string Currency, IReadOnlyList<AriRoomOut> RoomTypes);
public sealed record ReservationPayload(string Event, string Branch, string Number, string Status, string Source, string? ExternalReference, DateOnly Arrival, DateOnly Departure);

// ================= public: the guest's stay page (Sprint 4.4) =================

public sealed record GuideEntryPublicDto(Guid Id, string Category, string Title, string Body, string? Hours, string? Phone, string? Url);
/// <summary>PayOptions is null when nothing is due or online payment is off. RoomService: the page may show the room-service menu.</summary>
public sealed record PublicStayDto(string GuestName, string RoomNumber, string RoomType, DateOnly Arrival, DateOnly Departure, string Status, bool DoNotDisturb, string Currency,
    string HotelName, string? AccentColor, string? Phone, string? WhatsApp, string? WifiName, string? WifiPassword, string? CheckoutTime, string FolioNumber, decimal Balance,
    IReadOnlyList<GuestFolioLine> Folio, PublicPayOptions? PayOptions, IReadOnlyList<GuestRequestView> Requests, bool RoomService, IReadOnlyList<PublicRequestDto> Orders,
    IReadOnlyList<GuideEntryPublicDto> Guide);
public sealed record PublicDndRequest(bool On);
/// <summary>Id is made by the page, so a repeated tap sends the same order once.</summary>
public sealed record PublicRoomServiceRequest(Guid Id, List<RequestItemInput>? Items, string? Note);

// ================= staff: the hotel guide =================

public sealed record GuideEntryDto(Guid Id, Guid BranchId, string Category, string Title, string Body, string? Hours, string? Phone, string? Url, int SortOrder, bool IsActive,
    DateTimeOffset UpdatedAt, string? UpdatedByName);
public sealed record SaveGuideEntryRequest(Guid? BranchId, string Category, string Title, string Body, string? Hours, string? Phone, string? Url, int SortOrder, bool IsActive);
