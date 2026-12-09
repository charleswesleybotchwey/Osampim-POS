using Osampim.Shared.Domain;

namespace Osampim.Modules.FrontDesk.Domain;

// Sprint 2.5 — housekeeping and laundry. Kept in the FrontDesk module: rooms, stays and folios live here.

public enum HkTaskKind { Departure = 1, Stayover = 2, Touchup = 3, Deep = 4, Turndown = 5 }
/// <summary>Pending → InProgress → Cleaned → Passed (inspection). A failed inspection sends the task back to Pending. Skipped = DND or refused.</summary>
public enum HkTaskStatus { Pending = 1, InProgress = 2, Cleaned = 3, Passed = 4, Skipped = 5 }
public enum LostItemStatus { Stored = 1, Returned = 2, Disposed = 3 }
public enum LaundryStatus { Received = 1, Processing = 2, Ready = 3, Delivered = 4, Cancelled = 5 }
public enum LaundryService { Wash = 1, DryClean = 2, Press = 3 }
/// <summary>Where linen is: in the linen store, out on the floors (rooms, trolleys), or at the laundry.</summary>
public enum LinenState { Store = 1, Floors = 2, Laundry = 3 }
/// <summary>Purchase (+store), Issue (store → floors), Soiled (floors → laundry), Laundered (laundry → store), Discard (out of any state).</summary>
public enum LinenMoveKind { Purchase = 1, Issue = 2, Soiled = 3, Laundered = 4, Discard = 5 }

/// <summary>One cleaning job on one room for a business date, with its checklist.</summary>
public sealed class HousekeepingTask : AuditableEntity, IBranchScoped
{
    public HousekeepingTask() { }
    public HousekeepingTask(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid RoomId { get; set; }
    public string RoomNumber { get; set; } = string.Empty;
    public int Floor { get; set; }
    public DateOnly Date { get; set; }
    public HkTaskKind Kind { get; set; }
    public HkTaskStatus Status { get; set; } = HkTaskStatus.Pending;
    /// <summary>Arrival expected in this room today: clean it first.</summary>
    public bool Priority { get; set; }
    public Guid? AssignedTo { get; set; }
    public string? AssignedName { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CleanedAt { get; set; }
    public Guid? CleanedBy { get; set; }
    public DateTimeOffset? InspectedAt { get; set; }
    public Guid? InspectedBy { get; set; }
    public string? InspectorName { get; set; }
    public string? InspectionNote { get; set; }
    public int FailCount { get; set; }
    public string? SkipReason { get; set; }
    public string? Notes { get; set; }
    public List<HousekeepingTaskItem> Items { get; set; } = new();
}

public sealed class HousekeepingTaskItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TaskId { get; set; }
    public HousekeepingTask Task { get; set; } = null!;
    public string Label { get; set; } = string.Empty;
    public bool Done { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>The checklist copied onto every new task of a kind.</summary>
public sealed class HousekeepingChecklist : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public HkTaskKind Kind { get; set; }
    public List<string> Items { get; set; } = new();
}

public sealed class MinibarItem : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    /// <summary>How many of it a stocked minibar holds.</summary>
    public int Par { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Minibar consumption found in a room and charged to the guest's folio (one posting, idempotent by id).</summary>
public sealed class MinibarCharge
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid RoomId { get; set; }
    public string RoomNumber { get; set; } = string.Empty;
    public Guid StayId { get; set; }
    public Guid FolioId { get; set; }
    public decimal Total { get; set; }
    public DateTimeOffset PostedAt { get; set; }
    public Guid? PostedBy { get; set; }
    public List<MinibarChargeLine> Lines { get; set; } = new();
}

public sealed class MinibarChargeLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ChargeId { get; set; }
    public MinibarCharge Charge { get; set; } = null!;
    public Guid ItemId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Qty { get; set; }
    public decimal Price { get; set; }
}

public sealed class LostItem : AuditableEntity, IBranchScoped
{
    public LostItem() { }
    public LostItem(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public DateOnly FoundOn { get; set; }
    public Guid? RoomId { get; set; }
    public string? RoomNumber { get; set; }
    /// <summary>Where it was found when not in a room (pool, restaurant…).</summary>
    public string? Place { get; set; }
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = "Other";
    public string FoundBy { get; set; } = string.Empty;
    public string? StoredAt { get; set; }
    public LostItemStatus Status { get; set; } = LostItemStatus.Stored;
    public string? GuestName { get; set; }
    public string? ContactPhone { get; set; }
    public string? ReturnedTo { get; set; }
    public DateTimeOffset? ReturnedAt { get; set; }
    public Guid? ClosedBy { get; set; }
    public string? Notes { get; set; }
}

public sealed class LaundryPrice : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal? WashPrice { get; set; }
    public decimal? DryCleanPrice { get; set; }
    public decimal? PressPrice { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A guest's laundry bag: received from the room, charged to the folio when delivered back.</summary>
public sealed class LaundryOrder : AuditableEntity, IBranchScoped
{
    public LaundryOrder() { }
    public LaundryOrder(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid RoomId { get; set; }
    public string RoomNumber { get; set; } = string.Empty;
    public Guid StayId { get; set; }
    public Guid FolioId { get; set; }
    public string GuestName { get; set; } = string.Empty;
    public LaundryStatus Status { get; set; } = LaundryStatus.Received;
    public bool Express { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset DueAt { get; set; }
    public DateTimeOffset? ReadyAt { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
    public decimal Subtotal { get; set; }
    public decimal ExpressCharge { get; set; }
    public decimal Total { get; set; }
    public string? Notes { get; set; }
    public List<LaundryOrderLine> Lines { get; set; } = new();
}

public sealed class LaundryOrderLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public LaundryOrder Order { get; set; } = null!;
    public string ItemName { get; set; } = string.Empty;
    public LaundryService Service { get; set; }
    public int Qty { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public string? Note { get; set; }
}

public sealed class LinenType : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>Pieces needed per room in use (par); the property needs about 3 sets: on the bed, in the laundry, in the store.</summary>
    public decimal ParPerRoom { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class LinenMovement
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid LinenTypeId { get; set; }
    public LinenMoveKind Kind { get; set; }
    /// <summary>For discards: which pile it came out of.</summary>
    public LinenState? FromState { get; set; }
    public int Qty { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset At { get; set; }
    public Guid? By { get; set; }
    public string? ByName { get; set; }
}

// ======================= Sprint 4.4: guest self-service =======================

public enum StayRequestKind { Cleaning = 1, Towels = 2, Amenities = 3, Turndown = 4, Maintenance = 5, LateCheckout = 6, WakeUp = 7, Transport = 8, Concierge = 9, Checkout = 10 }
public enum StayRequestStatus { New = 1, InProgress = 2, Done = 3, Declined = 4, Cancelled = 5 }

/// <summary>Something an in-house guest asked for from their stay page. Cleaning-type requests open a housekeeping task; maintenance ones a ticket.</summary>
public sealed class StayRequest : Entity, IBranchScoped
{
    public StayRequest() { }
    public StayRequest(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid StayId { get; set; }
    public Guid RoomId { get; set; }
    public string RoomNumber { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
    public StayRequestKind Kind { get; set; }
    public string? Details { get; set; }
    public DateTimeOffset? RequestedFor { get; set; }
    public StayRequestStatus Status { get; set; } = StayRequestStatus.New;
    public string? Response { get; set; }
    public Guid? HousekeepingTaskId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? HandledAt { get; set; }
    public Guid? HandledBy { get; set; }
    public string? HandledByName { get; set; }
}
