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
    string? AppVersion, DateTimeOffset? LastSeenAt, string? LastIpAddress, string? ReceiptPrinter, bool AllowOffline);
public sealed record SaveTerminalRequest(Guid OutletId, string Code, string Name, bool IsActive = true, string? ReceiptPrinter = null, bool AllowOffline = true);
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
