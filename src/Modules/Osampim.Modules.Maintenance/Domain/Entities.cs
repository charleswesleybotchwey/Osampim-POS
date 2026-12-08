using Osampim.Shared.Domain;

namespace Osampim.Modules.Maintenance.Domain;

public enum AssetStatus { InService = 1, UnderRepair = 2, Retired = 3, Disposed = 4 }
public enum TicketPriority { Low = 1, Normal = 2, High = 3, Urgent = 4 }
public enum TicketStatus { Open = 1, Assigned = 2, InProgress = 3, OnHold = 4, Resolved = 5, Closed = 6, Cancelled = 7 }
public enum UtilityKind { Electricity = 1, Water = 2, Gas = 3, GeneratorHours = 4, Other = 5 }

/// <summary>Furniture, equipment, plant and vehicles the property owns: AC units, generators, vehicles, pool equipment…</summary>
public sealed class Asset : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string? Location { get; set; }
    public Guid? RoomId { get; set; }
    public string? Serial { get; set; }
    public string? Make { get; set; }
    public string? Model { get; set; }
    public string? Supplier { get; set; }
    public DateOnly? PurchaseDate { get; set; }
    public decimal Cost { get; set; }
    public decimal SalvageValue { get; set; }
    /// <summary>Straight-line life; 0 = not depreciated (land, small items).</summary>
    public int UsefulLifeMonths { get; set; }
    /// <summary>First month depreciated (first day of the month).</summary>
    public DateOnly? DepreciationStart { get; set; }
    public decimal AccumulatedDepreciation { get; set; }
    /// <summary>Last month depreciation was posted for (first day of the month).</summary>
    public DateOnly? DepreciatedTo { get; set; }
    public DateOnly? WarrantyUntil { get; set; }
    public AssetStatus Status { get; set; } = AssetStatus.InService;
    public DateOnly? DisposedOn { get; set; }
    public decimal DisposalProceeds { get; set; }
    /// <summary>Running-hours or odometer unit for generators and vehicles ("hours", "km"); null when not metered.</summary>
    public string? MeterUnit { get; set; }
    public decimal CurrentMeter { get; set; }
    public bool IsCritical { get; set; }
    public string? Notes { get; set; }
    public Guid? AcquisitionJournalId { get; set; }
    public Guid? DisposalJournalId { get; set; }
}

public sealed class DepreciationRun : Entity
{
    public DepreciationRun() { }
    public DepreciationRun(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal Total { get; set; }
    public int Assets { get; set; }
    public Guid? JournalId { get; set; }
    public DateTimeOffset PostedAt { get; set; }
    public string PostedByName { get; set; } = string.Empty;
    public List<DepreciationLine> Lines { get; set; } = new();
}

public sealed class DepreciationLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RunId { get; set; }
    public DepreciationRun Run { get; set; } = null!;
    public Guid AssetId { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>A fault or job: reported by anyone, assigned to a technician, worked, resolved and closed.</summary>
public sealed class Ticket : Entity
{
    public Ticket() { }
    public Ticket(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Category { get; set; } = string.Empty;
    public TicketPriority Priority { get; set; } = TicketPriority.Normal;
    public TicketStatus Status { get; set; } = TicketStatus.Open;
    public string? Location { get; set; }
    public Guid? RoomId { get; set; }
    public string? RoomNumber { get; set; }
    public Guid? AssetId { get; set; }
    public Guid? ScheduleId { get; set; }
    public Guid? ReportedBy { get; set; }
    public string ReportedByName { get; set; } = string.Empty;
    public DateTimeOffset ReportedAt { get; set; }
    public Guid? AssignedTo { get; set; }
    public string? AssignedToName { get; set; }
    public DateTimeOffset? DueAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public string? Resolution { get; set; }
    public Guid? RoomBlockId { get; set; }
    public DateOnly? BlockedUntil { get; set; }
    public int LabourMinutes { get; set; }
    public decimal LabourCost { get; set; }
    public decimal PartsCost { get; set; }
    public decimal ExternalCost { get; set; }
}

public sealed class TicketPhoto
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TicketId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public string Data { get; set; } = string.Empty;
    public DateTimeOffset UploadedAt { get; set; }
}

/// <summary>Repair history: notes, status changes, assignments, work done, parts and costs.</summary>
public sealed class TicketLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TicketId { get; set; }
    public DateTimeOffset At { get; set; }
    public string ByName { get; set; } = string.Empty;
    /// <summary>Note, Status, Assign, Work, Part, Cost.</summary>
    public string Kind { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public int Minutes { get; set; }
    public decimal Amount { get; set; }
    public Guid? JournalId { get; set; }
}

public sealed class TicketPart
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TicketId { get; set; }
    public Guid ItemId { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public decimal Qty { get; set; }
    public decimal Amount { get; set; }
    public Guid LocationId { get; set; }
    public Guid StockDocumentId { get; set; }
    public string StockDocumentNumber { get; set; } = string.Empty;
    public DateTimeOffset IssuedAt { get; set; }
}

/// <summary>Preventive maintenance: every N days and/or every N meter units (hours, km) of an asset.</summary>
public sealed class Schedule : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid? AssetId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Instructions { get; set; }
    public string Category { get; set; } = string.Empty;
    public TicketPriority Priority { get; set; } = TicketPriority.Normal;
    public int EveryDays { get; set; }
    public decimal EveryMeter { get; set; }
    public DateOnly NextDue { get; set; }
    public DateOnly? LastDone { get; set; }
    public decimal LastMeter { get; set; }
    public Guid? AssignedTo { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A property meter (main electricity, water, gas, generator hours) read by maintenance.</summary>
public sealed class UtilityMeter : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Name { get; set; } = string.Empty;
    public UtilityKind Kind { get; set; }
    public string Unit { get; set; } = string.Empty;
    public decimal Rate { get; set; }
    public decimal InitialReading { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class UtilityReading : Entity
{
    public UtilityReading() { }
    public UtilityReading(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid MeterId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Reading { get; set; }
    public decimal Previous { get; set; }
    public decimal Units { get; set; }
    public decimal Cost { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public string RecordedByName { get; set; } = string.Empty;
}

/// <summary>Fuel bought for a generator or vehicle, with its hour-meter/odometer reading at the fill.</summary>
public sealed class FuelLog : Entity
{
    public FuelLog() { }
    public FuelLog(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid AssetId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Litres { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public decimal Meter { get; set; }
    public string? Supplier { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? JournalId { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public string RecordedByName { get; set; } = string.Empty;
}
