using Osampim.Shared.Domain;

namespace Osampim.Modules.Vendors.Domain;

public enum RentPeriod { Monthly = 1, Quarterly = 2, Annual = 3 }
public enum ContractStatus { Active = 1, Terminated = 2 }
public enum MeterKind { Electricity = 1, Water = 2, Gas = 3 }
public enum StatementStatus { Draft = 1, Issued = 2, Settled = 3, Cancelled = 4 }

/// <summary>A concessionaire or tenant trading on the premises (salon, gift shop, car hire, a café in the lobby…).</summary>
public sealed class Vendor : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string BusinessType { get; set; } = string.Empty;
    public string? ContactName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Tin { get; set; }
    public string? BankName { get; set; }
    public string? BankAccount { get; set; }
    public string? MomoNumber { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

/// <summary>An outlet the vendor operates; its sales belong to the vendor and its users are confined to it.</summary>
public sealed class VendorOutlet
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid VendorId { get; set; }
    public Guid OutletId { get; set; }
}

/// <summary>A login belonging to the vendor (vendor portal, and confinement to the vendor's outlets).</summary>
public sealed class VendorUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid VendorId { get; set; }
    public Guid UserId { get; set; }
}

public sealed class VendorContract : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public Guid VendorId { get; set; }
    public string Number { get; set; } = string.Empty;
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public decimal Rent { get; set; }
    public RentPeriod RentPeriod { get; set; } = RentPeriod.Monthly;
    /// <summary>Hotel's share of the vendor's sales, %.</summary>
    public decimal RevenueSharePercent { get; set; }
    /// <summary>Least commission per month whatever the sales.</summary>
    public decimal MinimumMonthlyCommission { get; set; }
    /// <summary>Commission on sales before tax (true) or on everything collected.</summary>
    public bool CommissionOnNetSales { get; set; } = true;
    public decimal SecurityDeposit { get; set; }
    public ContractStatus Status { get; set; } = ContractStatus.Active;
    public DateOnly? TerminatedOn { get; set; }
    public string? Notes { get; set; }
}

/// <summary>A document kept on file (signed contract, business registration, tax clearance…), stored inline.</summary>
public sealed class VendorDocument : Entity
{
    public VendorDocument() { }
    public VendorDocument(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid VendorId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public int Size { get; set; }
    public string Data { get; set; } = string.Empty;
    public DateOnly? ExpiresOn { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
    public Guid? UploadedBy { get; set; }
}

public sealed class Meter : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public Guid VendorId { get; set; }
    public MeterKind Kind { get; set; }
    public string Serial { get; set; } = string.Empty;
    public string Unit { get; set; } = "kWh";
    public decimal Rate { get; set; }
    /// <summary>Fixed charge per statement month (service charge, meter rent).</summary>
    public decimal FixedCharge { get; set; }
    public decimal InitialReading { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class MeterReading : Entity
{
    public MeterReading() { }
    public MeterReading(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid MeterId { get; set; }
    public Guid VendorId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Reading { get; set; }
    public decimal Previous { get; set; }
    public decimal Units { get; set; }
    public decimal Rate { get; set; }
    public decimal Amount { get; set; }
    public Guid? StatementId { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public Guid? RecordedBy { get; set; }
}

/// <summary>A one-off charge (positive, e.g. damages, marketing levy) or credit (negative) to go on the vendor's next statement.</summary>
public sealed class VendorCharge : Entity
{
    public VendorCharge() { }
    public VendorCharge(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid VendorId { get; set; }
    public DateOnly Date { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public Guid? StatementId { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public Guid? RecordedBy { get; set; }
}

/// <summary>A period's account with the vendor: sales collected − commission − rent − utilities − charges = due to the vendor (or, if negative, owed by them).</summary>
public sealed class VendorStatement : Entity
{
    public VendorStatement() { }
    public VendorStatement(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid VendorId { get; set; }
    public string VendorName { get; set; } = string.Empty;
    public Guid? ContractId { get; set; }
    public DateOnly PeriodFrom { get; set; }
    public DateOnly PeriodTo { get; set; }
    public int Bills { get; set; }
    public decimal Sales { get; set; }
    public decimal Refunds { get; set; }
    public decimal Taxes { get; set; }
    public decimal CommissionBase { get; set; }
    public decimal CommissionPercent { get; set; }
    public decimal Commission { get; set; }
    public decimal Rent { get; set; }
    public decimal Utilities { get; set; }
    public decimal OtherCharges { get; set; }
    public decimal Net { get; set; }
    public decimal Settled { get; set; }
    public StatementStatus Status { get; set; } = StatementStatus.Draft;
    public DateTimeOffset PreparedAt { get; set; }
    public string PreparedByName { get; set; } = string.Empty;
    public DateTimeOffset? IssuedAt { get; set; }
    public string? IssuedByName { get; set; }
    public Guid? JournalId { get; set; }
    public List<StatementLine> Lines { get; set; } = new();
}

public sealed class StatementLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid StatementId { get; set; }
    public VendorStatement Statement { get; set; } = null!;
    /// <summary>Sales, Refunds, Commission, Rent, Utility, Charge.</summary>
    public string Kind { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>Money paid to the vendor (positive) or received from them (negative) against a statement.</summary>
public sealed class Settlement : Entity
{
    public Settlement() { }
    public Settlement(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid VendorId { get; set; }
    public Guid StatementId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public Guid AccountId { get; set; }
    public string? Reference { get; set; }
    public Guid? JournalId { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public string RecordedByName { get; set; } = string.Empty;
}
