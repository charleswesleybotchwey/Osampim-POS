using Osampim.Modules.FrontDesk.Domain;

namespace Osampim.Modules.FrontDesk.Dtos;

// ---- housekeeping ----
public sealed record HkTaskItemDto(Guid Id, string Label, bool Done);
public sealed record HkTaskDto(Guid Id, Guid RoomId, string RoomNumber, int Floor, string RoomType, DateOnly Date, HkTaskKind Kind, HkTaskStatus Status, bool Priority,
    Guid? AssignedTo, string? AssignedName, DateTimeOffset? StartedAt, DateTimeOffset? CleanedAt, DateTimeOffset? InspectedAt, string? InspectorName, string? InspectionNote,
    int FailCount, string? SkipReason, string? Notes, bool DoNotDisturb, bool Occupied, string? GuestName, IReadOnlyList<HkTaskItemDto> Items);

/// <summary>One room on the housekeeping board.</summary>
public sealed record HkRoomDto(Guid RoomId, string Number, int Floor, string RoomType, HousekeepingStatus Housekeeping, bool Occupied, bool DoNotDisturb, DateTimeOffset? DndSince,
    string? Block, bool ArrivalToday, bool DepartureToday, string? GuestName, Guid? StayId, HkTaskDto? Task);

public sealed record HkBoardDto(DateOnly Date, IReadOnlyList<HkRoomDto> Rooms, int Dirty, int Clean, int Inspected, int Pending, int InProgress, int AwaitingInspection);

public sealed record GenerateTasksResult(int Departures, int Stayovers, int Total);
public sealed record CreateTaskRequest(Guid Id, Guid RoomId, HkTaskKind Kind, bool Priority = false, string? Notes = null, Guid? AssignedTo = null);
public sealed record AssignTasksRequest(List<Guid> TaskIds, Guid? UserId);
public sealed record AutoAssignRequest(List<Guid> UserIds);
public sealed record SkipTaskRequest(string Reason);
public sealed record InspectRequest(bool Passed, string? Note);
public sealed record DndRequest(bool On);
public sealed record ChecklistDto(HkTaskKind Kind, IReadOnlyList<string> Items);
public sealed record SaveChecklistRequest(HkTaskKind Kind, List<string> Items);
public sealed record StaffDto(Guid Id, string Name, int Jobs, int Credits, int Done);

// ---- minibar ----
public sealed record MinibarItemDto(Guid Id, string Name, decimal Price, int Par, int SortOrder, bool IsActive);
public sealed record SaveMinibarItemRequest(string Name, decimal Price, int Par, int SortOrder = 0, bool IsActive = true);
public sealed record MinibarLineRequest(Guid ItemId, int Qty);
public sealed record MinibarChargeRequest(Guid Id, Guid RoomId, List<MinibarLineRequest> Lines);
public sealed record MinibarChargeLineDto(Guid ItemId, string Name, int Qty, decimal Price);
public sealed record MinibarChargeDto(Guid Id, string RoomNumber, Guid FolioId, decimal Total, DateTimeOffset PostedAt, string? PostedByName, IReadOnlyList<MinibarChargeLineDto> Lines);
public sealed record MinibarConsumptionDto(Guid ItemId, string Name, int Qty, decimal Amount);

// ---- lost & found ----
public sealed record LostItemDto(Guid Id, string Number, DateOnly FoundOn, Guid? RoomId, string? RoomNumber, string? Place, string Description, string Category, string FoundBy,
    string? StoredAt, LostItemStatus Status, string? GuestName, string? ContactPhone, string? ReturnedTo, DateTimeOffset? ReturnedAt, string? Notes, int DaysHeld);
public sealed record SaveLostItemRequest(DateOnly? FoundOn, Guid? RoomId, string? Place, string Description, string Category, string FoundBy, string? StoredAt,
    string? GuestName, string? ContactPhone, string? Notes);
public sealed record ReturnLostItemRequest(string ReturnedTo, string? ContactPhone, string? Note);
public sealed record DisposeLostItemRequest(string Note);

// ---- laundry ----
public sealed record LaundryPriceDto(Guid Id, string Name, decimal? WashPrice, decimal? DryCleanPrice, decimal? PressPrice, int SortOrder, bool IsActive);
public sealed record SaveLaundryPriceRequest(string Name, decimal? WashPrice, decimal? DryCleanPrice, decimal? PressPrice, int SortOrder = 0, bool IsActive = true);
public sealed record LaundryLineRequest(string ItemName, LaundryService Service, int Qty, decimal UnitPrice, string? Note);
public sealed record CreateLaundryOrderRequest(Guid Id, Guid RoomId, bool Express, List<LaundryLineRequest> Lines, string? Notes);
public sealed record LaundryStatusRequest(LaundryStatus Status);
public sealed record LaundryLineDto(Guid Id, string ItemName, LaundryService Service, int Qty, decimal UnitPrice, decimal Amount, string? Note);
public sealed record LaundryOrderDto(Guid Id, string Number, Guid RoomId, string RoomNumber, Guid StayId, Guid FolioId, string GuestName, LaundryStatus Status, bool Express,
    DateTimeOffset ReceivedAt, DateTimeOffset DueAt, DateTimeOffset? ReadyAt, DateTimeOffset? DeliveredAt, decimal Subtotal, decimal ExpressCharge, decimal Total, string? Notes,
    bool Overdue, IReadOnlyList<LaundryLineDto> Lines);

// ---- linen ----
public sealed record LinenTypeDto(Guid Id, string Name, decimal ParPerRoom, int SortOrder, bool IsActive);
public sealed record SaveLinenTypeRequest(string Name, decimal ParPerRoom, int SortOrder = 0, bool IsActive = true);
public sealed record LinenMoveRequest(Guid Id, Guid LinenTypeId, LinenMoveKind Kind, int Qty, LinenState? FromState, string? Note);
public sealed record LinenSummaryDto(Guid LinenTypeId, string Name, decimal ParPerRoom, int Store, int Floors, int Laundry, int Discarded, int InCirculation, int Required, int Shortage);
public sealed record LinenMovementDto(Guid Id, Guid LinenTypeId, string LinenType, LinenMoveKind Kind, LinenState? FromState, int Qty, string? Note, DateTimeOffset At, string? ByName);
