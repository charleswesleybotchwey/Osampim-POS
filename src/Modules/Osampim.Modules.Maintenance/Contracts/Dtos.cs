using Osampim.Modules.Maintenance.Domain;

namespace Osampim.Modules.Maintenance.Dtos;

public sealed record SettingsDto(IReadOnlyList<string> Categories, IReadOnlyDictionary<string, int> ResponseHours, int ScheduleLeadDays);
public sealed record RoomDto(Guid Id, string Number, int Floor, string RoomType, bool IsOccupied);

// ---- assets ----
public sealed record AssetDto(Guid Id, Guid BranchId, string Code, string Name, string Category, string? Location, Guid? RoomId, string? RoomNumber, string? Serial, string? Make, string? Model,
    string? Supplier, DateOnly? PurchaseDate, decimal Cost, decimal SalvageValue, int UsefulLifeMonths, DateOnly? DepreciationStart, decimal MonthlyDepreciation, decimal AccumulatedDepreciation,
    decimal BookValue, DateOnly? DepreciatedTo, DateOnly? WarrantyUntil, bool UnderWarranty, AssetStatus Status, DateOnly? DisposedOn, decimal DisposalProceeds, string? MeterUnit, decimal CurrentMeter,
    bool IsCritical, string? Notes, int OpenTickets, decimal RepairCost);
public sealed record SaveAssetRequest(string Code, string Name, string Category, string? Location, Guid? RoomId, string? Serial, string? Make, string? Model, string? Supplier,
    DateOnly? PurchaseDate, decimal Cost, decimal SalvageValue, int UsefulLifeMonths, DateOnly? DepreciationStart, DateOnly? WarrantyUntil, string? MeterUnit, bool IsCritical, string? Notes,
    /// <summary>New assets: the money account that paid for it, or null to bring it in at opening balance (existing assets).</summary>
    Guid? PaidFromAccountId = null, AssetStatus? Status = null);
public sealed record DisposeAssetRequest(DateOnly Date, decimal Proceeds, Guid? AccountId, string Reason);
public sealed record AssetHistoryDto(AssetDto Asset, IReadOnlyList<TicketSummaryDto> Tickets, IReadOnlyList<ScheduleDto> Schedules, IReadOnlyList<FuelDto> Fuel, IReadOnlyList<DepreciationEntryDto> Depreciation);
public sealed record DepreciationEntryDto(int Year, int Month, decimal Amount);
public sealed record DepreciationRunDto(Guid Id, int Year, int Month, decimal Total, int Assets, DateTimeOffset PostedAt, string PostedByName, IReadOnlyList<DepreciationPreviewLine> Lines);
public sealed record DepreciationPreviewLine(Guid AssetId, string Code, string Name, decimal Amount, int Months, decimal BookValueAfter);
public sealed record DepreciationPreviewDto(int Year, int Month, decimal Total, IReadOnlyList<DepreciationPreviewLine> Lines, bool AlreadyPosted);
public sealed record RunDepreciationRequest(int Year, int Month);

// ---- tickets ----
public sealed record TicketSummaryDto(Guid Id, string Number, string Title, string Category, TicketPriority Priority, TicketStatus Status, string? Location, string? RoomNumber, Guid? AssetId,
    string? AssetName, string? AssignedToName, string ReportedByName, DateTimeOffset ReportedAt, DateTimeOffset? DueAt, bool Overdue, bool RoomBlocked, DateOnly? BlockedUntil, int Photos, decimal TotalCost,
    bool Preventive);
public sealed record TicketLogDto(DateTimeOffset At, string ByName, string Kind, string Text, int Minutes, decimal Amount);
public sealed record TicketPartDto(Guid Id, string ItemName, decimal Qty, decimal Amount, string StockDocumentNumber, DateTimeOffset IssuedAt);
public sealed record PhotoDto(Guid Id, string Name, string ContentType, DateTimeOffset UploadedAt);
public sealed record TicketDto(TicketSummaryDto Summary, string? Description, Guid? RoomId, Guid? AssignedTo, DateTimeOffset? StartedAt, DateTimeOffset? ResolvedAt, DateTimeOffset? ClosedAt,
    string? Resolution, int LabourMinutes, decimal LabourCost, decimal PartsCost, decimal ExternalCost, IReadOnlyList<PhotoDto> PhotoList, IReadOnlyList<TicketLogDto> Log, IReadOnlyList<TicketPartDto> Parts);
public sealed record PhotoUpload(string Name, string ContentType, string Data);
public sealed record CreateTicketRequest(Guid Id, string Title, string? Description, string Category, TicketPriority Priority, string? Location, Guid? RoomId, Guid? AssetId,
    bool BlockRoom, DateOnly? BlockUntil, Guid? AssignTo, IReadOnlyList<PhotoUpload>? Photos);
public sealed record UpdateTicketRequest(string Title, string? Description, string Category, TicketPriority Priority, string? Location);
public sealed record AssignRequest(Guid? UserId);
public sealed record TicketStatusRequest(TicketStatus Status, string? Note);
public sealed record WorkRequest(int Minutes, decimal LabourCost, string Note);
public sealed record CostRequest(Guid Id, string Description, decimal Amount, Guid? PaidFromAccountId);
public sealed record PartRequest(Guid Id, Guid LocationId, Guid ItemId, decimal Qty);
public sealed record NoteRequest(string Text);
public sealed record ResolveRequest(string Resolution);
public sealed record BlockRequest(bool Block, DateOnly? Until);
public sealed record DashboardDto(int Open, int Overdue, int Urgent, int Unassigned, int RoomsBlocked, int SchedulesDue, int WarrantiesEnding, decimal CostThisMonth,
    IReadOnlyList<TicketSummaryDto> Attention, IReadOnlyList<CategoryCount> ByCategory);
public sealed record CategoryCount(string Category, int Open, int Closed30, decimal Cost30, double? AverageHoursToResolve);

// ---- schedules ----
public sealed record ScheduleDto(Guid Id, Guid? AssetId, string? AssetName, string Title, string? Instructions, string Category, TicketPriority Priority, int EveryDays, decimal EveryMeter,
    DateOnly NextDue, DateOnly? LastDone, decimal LastMeter, Guid? AssignedTo, string? AssignedToName, bool IsActive, bool Due, Guid? OpenTicketId, string? OpenTicketNumber);
public sealed record SaveScheduleRequest(Guid? AssetId, string Title, string? Instructions, string Category, TicketPriority Priority, int EveryDays, decimal EveryMeter, DateOnly NextDue,
    Guid? AssignedTo, bool IsActive);
public sealed record GenerateResult(int Created, IReadOnlyList<string> Numbers);

// ---- meters and fuel ----
public sealed record UtilityMeterDto(Guid Id, string Name, UtilityKind Kind, string Unit, decimal Rate, decimal InitialReading, bool IsActive, decimal? LastReading, DateOnly? LastDate,
    decimal UnitsThisMonth, decimal UnitsLastMonth, decimal CostThisMonth);
public sealed record SaveUtilityMeterRequest(string Name, UtilityKind Kind, string? Unit, decimal Rate, decimal InitialReading, bool IsActive);
public sealed record UtilityReadingDto(Guid Id, Guid MeterId, string Meter, string Unit, DateOnly Date, decimal Reading, decimal Previous, decimal Units, decimal Cost, decimal? PerDay, string? Note, string RecordedByName);
public sealed record RecordUtilityRequest(Guid Id, Guid MeterId, DateOnly Date, decimal Reading, decimal? Rollover, string? Note);
public sealed record FuelDto(Guid Id, Guid AssetId, string AssetName, string? MeterUnit, DateOnly Date, decimal Litres, decimal UnitPrice, decimal Amount, decimal Meter, decimal? Consumption,
    string? Supplier, bool Posted, string? Note, string RecordedByName);
public sealed record RecordFuelRequest(Guid Id, Guid AssetId, DateOnly Date, decimal Litres, decimal UnitPrice, decimal Meter, string? Supplier, Guid? PaidFromAccountId, string? Note);
