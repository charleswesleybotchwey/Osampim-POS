using Osampim.Shared.Domain;

namespace Osampim.Modules.Organisation.Domain;

/// <summary>The tenant: the legal entity that owns one or more branches. A single-hotel installation has exactly one row.</summary>
public sealed class Company : AuditableEntity
{
    public bool IsActive { get; set; } = true;
    public List<Branch> Branches { get; set; } = new();
    public string Name { get; set; } = string.Empty;
    public string? TradingName { get; set; }
    public string? TinNumber { get; set; }
    public string? VatRegistrationNumber { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Website { get; set; }
    public string? LogoUrl { get; set; }
    public string Currency { get; set; } = "GHS";
    public string TimeZone { get; set; } = "Africa/Accra";
}

/// <summary>A property / site. Every operational row belongs to a branch.</summary>
public sealed class Branch : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public Company Company { get; set; } = null!;
    public string Code { get; set; } = string.Empty;   // e.g. ACC, KSI
    public string Name { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsDefault { get; set; }
    public string Currency { get; set; } = "GHS";
    public string TimeZone { get; set; } = "Africa/Accra";
    /// <summary>Time of day when the business day rolls over (hotels: usually 06:00 after night audit).</summary>
    public TimeOnly BusinessDayStart { get; set; } = new(6, 0);
    public List<Outlet> Outlets { get; set; } = new();
}

public enum OutletType
{
    Restaurant = 1, Bar = 2, PoolBar = 3, RoomService = 4, Kitchen = 5, FrontDesk = 6, Spa = 7, Shop = 8,
    Laundry = 9, Events = 10, Vendor = 11, Store = 12, Other = 99
}

/// <summary>A point of sale / service area inside a branch (restaurant, main bar, pool bar, gift shop, a vendor's salon…).</summary>
public sealed class Outlet : AuditableEntity, IBranchScoped
{
    public Guid BranchId { get; set; }
    public Branch Branch { get; set; } = null!;
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public OutletType Type { get; set; }
    public bool IsActive { get; set; } = true;
    public bool TrackTables { get; set; }
    public bool SendToKitchen { get; set; }
    /// <summary>Set when a concessionaire (Vendors module) operates this outlet.</summary>
    public Guid? VendorId { get; set; }
    /// <summary>Receipt header/footer overrides; null = company defaults.</summary>
    public string? ReceiptHeader { get; set; }
    public string? ReceiptFooter { get; set; }
    public int SortOrder { get; set; }
    public List<Terminal> Terminals { get; set; } = new();
}

/// <summary>A registered device: POS PC, tablet, phone, kitchen display. Identified by a secret device key.</summary>
public sealed class Terminal : AuditableEntity, IBranchScoped
{
    public Guid BranchId { get; set; }
    public Guid OutletId { get; set; }
    public Outlet Outlet { get; set; } = null!;
    public string Code { get; set; } = string.Empty;   // T01, BAR-02 — prefixes offline receipt numbers
    public string Name { get; set; } = string.Empty;
    public string DeviceKeyHash { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public string? Platform { get; set; }              // windows | android | ios | web
    public string? AppVersion { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    public string? LastIpAddress { get; set; }
    public string? ReceiptPrinter { get; set; }        // printer name / IP for this terminal
    /// <summary>Sprint 5.3 — other hardware on this till (label printer, scale, pole display, customer screen, lock encoder), as JSON (TerminalHardware).</summary>
    public string? HardwareJson { get; set; }
    public bool AllowOffline { get; set; } = true;
    public int NextLocalSequence { get; set; } = 1;
    /// <summary>Reported by the device heartbeat: work waiting to reach the server, and items the server refused.</summary>
    public int PendingOperations { get; set; }
    public int FailedOperations { get; set; }
    public DateTimeOffset? LastSyncAt { get; set; }
}

public enum TaxMode { Flat = 1, Cascading = 2 }

/// <summary>
/// One tax/levy line. Ghana (2026): VAT 20% (NHIL and GETFund merged into it), Tourism Levy 1% on hospitality.
/// Rates and the flat/cascading mode are data so they can be changed without a release — confirm current
/// rates with GRA before go-live.
/// </summary>
public sealed class TaxComponent : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;   // VAT, TL, NHIL, GETF, COVID
    public string Name { get; set; } = string.Empty;
    public decimal Rate { get; set; }                  // 0.20 = 20 %
    public TaxMode Mode { get; set; } = TaxMode.Flat;
    /// <summary>Cascading components are applied in ascending order; each later component is charged on base + earlier components.</summary>
    public int ApplyOrder { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Whether menu/retail prices already include this tax (Ghana hospitality usually shows inclusive prices).</summary>
    public bool IncludedInPrice { get; set; } = true;
    public DateOnly? EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
}

/// <summary>Key/value configuration. BranchId null = global.</summary>
public sealed class Setting : AuditableEntity
{
    public Guid? BranchId { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string? Description { get; set; }
}

/// <summary>Monotonic numbering per branch and document type (invoice, receipt, PO, folio…).</summary>
public sealed class NumberSequence
{
    public Guid BranchId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Prefix { get; set; } = string.Empty;
    public long Next { get; set; } = 1;
    public int Padding { get; set; } = 6;
}
