using Osampim.Modules.Organisation.Domain;

namespace Osampim.Modules.Organisation.Contracts;

public sealed record CompanyDto(Guid Id, string Name, string? TradingName, string? TinNumber, string? VatRegistrationNumber, string? Address,
    string? Phone, string? Email, string? Website, string? LogoUrl, string Currency, string TimeZone);
public sealed record SaveCompanyRequest(string Name, string? TradingName, string? TinNumber, string? VatRegistrationNumber, string? Address,
    string? Phone, string? Email, string? Website, string? LogoUrl, string Currency = "GHS", string TimeZone = "Africa/Accra");

public sealed record BranchDto(Guid Id, Guid CompanyId, string Code, string Name, string? Address, string? Phone, string? Email, bool IsActive, bool IsDefault,
    string Currency, string TimeZone, TimeOnly BusinessDayStart, int OutletCount);
public sealed record SaveBranchRequest(string Code, string Name, string? Address, string? Phone, string? Email, bool IsActive = true,
    bool IsDefault = false, string Currency = "GHS", string TimeZone = "Africa/Accra", TimeOnly? BusinessDayStart = null);

public sealed record OutletDto(Guid Id, Guid BranchId, string Code, string Name, OutletType Type, bool IsActive, bool TrackTables, bool SendToKitchen,
    Guid? VendorId, string? ReceiptHeader, string? ReceiptFooter, int SortOrder, int TerminalCount);
public sealed record SaveOutletRequest(Guid BranchId, string Code, string Name, OutletType Type, bool IsActive = true, bool TrackTables = false,
    bool SendToKitchen = false, Guid? VendorId = null, string? ReceiptHeader = null, string? ReceiptFooter = null, int SortOrder = 0);

public sealed record TerminalDto(Guid Id, Guid BranchId, Guid OutletId, string OutletName, string Code, string Name, bool IsActive, string? Platform,
    string? AppVersion, DateTimeOffset? LastSeenAt, string? LastIpAddress, string? ReceiptPrinter, bool AllowOffline,
    int NextLocalSequence, int PendingOperations, int FailedOperations, DateTimeOffset? LastSyncAt, TerminalHardware? Hardware = null);

/// <summary>Sent by a registered device about once a minute so managers can see which tills are online and what is waiting to sync.</summary>
public sealed record TerminalHeartbeatRequest(string? AppVersion, string? Platform, int PendingOperations, int FailedOperations,
    DateTimeOffset? LastSyncAt, int? LastLocalSequence);
/// <summary>ServerTime lets the device correct its clock for offline timestamps; NextLocalSequence restores receipt numbering after a reinstall.</summary>
/// <summary>A cashier's offline step the server refused and a supervisor chose to drop. Kept in the audit log.</summary>
public sealed record DiscardedSyncItem(string Kind, string Url, string Label, decimal? Amount, DateTimeOffset CapturedAt, string? Cashier, string? Error,
    System.Text.Json.JsonElement? Body);
public sealed record DiscardedSyncRequest(string Reason, List<DiscardedSyncItem> Items);
public sealed record TerminalHeartbeatResponse(DateTimeOffset ServerTime, bool IsActive, bool AllowOffline, int NextLocalSequence);
public sealed record SaveTerminalRequest(Guid OutletId, string Code, string Name, bool IsActive = true, string? ReceiptPrinter = null, bool AllowOffline = true, TerminalHardware? Hardware = null);

/// <summary>
/// Sprint 5.3 — hardware on a till besides the receipt printer. LabelPrinter: a printer target like the receipt printer's ("TCP:10.0.0.9" or a Windows printer);
/// LabelLanguage: zpl (Zebra) or tspl (TSC, Xprinter and most cheap label printers). ScalePort/PolePort: a serial port (COM3, /dev/ttyUSB0) on the desktop app;
/// ScaleProtocol: continuous (the scale streams its weight), request-w (sends W, gets the weight) or request-enq (sends ENQ). CustomerScreen: a second
/// screen facing the customer. LockEncoder: this till has the room-lock encoder (set up on the PC itself).
/// </summary>
public sealed record TerminalHardware(string? LabelPrinter = null, string? LabelLanguage = null, int? LabelWidthMm = null, int? LabelHeightMm = null,
    string? ScalePort = null, int? ScaleBaud = null, string? ScaleProtocol = null, string? PolePort = null, int? PoleBaud = null, bool CustomerScreen = false, bool LockEncoder = false);
/// <summary>Returned once, on creation or key rotation. The key is not stored in clear text.</summary>
public sealed record TerminalCreatedDto(TerminalDto Terminal, string DeviceKey);

public sealed record TaxComponentDto(Guid Id, string Code, string Name, decimal Rate, TaxMode Mode, int ApplyOrder, bool IsActive, bool IncludedInPrice,
    DateOnly? EffectiveFrom, DateOnly? EffectiveTo);
public sealed record SaveTaxComponentRequest(string Code, string Name, decimal Rate, TaxMode Mode, int ApplyOrder, bool IsActive = true,
    bool IncludedInPrice = true, DateOnly? EffectiveFrom = null, DateOnly? EffectiveTo = null);

public sealed record SettingDto(Guid? BranchId, string Key, string Value, string? Description);
public sealed record SaveSettingsRequest(Guid? BranchId, Dictionary<string, string> Values);

/// <summary>Everything a terminal needs at start-up, cached offline.</summary>
public sealed record TerminalBootstrapDto(CompanyDto Company, BranchDto Branch, OutletDto Outlet, TerminalDto Terminal,
    IReadOnlyList<OutletDto> Outlets, IReadOnlyList<TaxComponentDto> Taxes, IReadOnlyDictionary<string, string> Settings);
