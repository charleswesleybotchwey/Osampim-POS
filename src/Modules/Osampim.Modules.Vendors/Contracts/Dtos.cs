using Osampim.Modules.Vendors.Domain;

namespace Osampim.Modules.Vendors.Dtos;

public sealed record ReasonRequest(string Reason);
public sealed record OutletRef(Guid Id, string Name);
public sealed record UserLink(Guid Id, string Name);

public sealed record VendorSummaryDto(Guid Id, string Code, string Name, string BusinessType, string? ContactName, string? Phone, bool IsActive, IReadOnlyList<OutletRef> Outlets,
    ContractDto? Contract, decimal Balance, DateOnly? LastStatementTo);
public sealed record VendorDto(Guid Id, string Code, string Name, string BusinessType, string? ContactName, string? Phone, string? Email, string? Tin, string? BankName, string? BankAccount,
    string? MomoNumber, bool IsActive, string? Notes, IReadOnlyList<OutletRef> Outlets, IReadOnlyList<UserLink> Users, IReadOnlyList<ContractDto> Contracts,
    IReadOnlyList<DocumentDto> Documents, IReadOnlyList<MeterDto> Meters, decimal Balance);
public sealed record SaveVendorRequest(string Code, string Name, string BusinessType, string? ContactName, string? Phone, string? Email, string? Tin, string? BankName, string? BankAccount,
    string? MomoNumber, bool IsActive, string? Notes, List<Guid> OutletIds, List<Guid> UserIds);

public sealed record ContractDto(Guid Id, Guid VendorId, string Number, DateOnly StartDate, DateOnly? EndDate, decimal Rent, RentPeriod RentPeriod, decimal MonthlyRent,
    decimal RevenueSharePercent, decimal MinimumMonthlyCommission, bool CommissionOnNetSales, decimal SecurityDeposit, ContractStatus Status, DateOnly? TerminatedOn, string? Notes,
    bool CurrentlyActive, int? DaysToExpiry);
public sealed record SaveContractRequest(DateOnly StartDate, DateOnly? EndDate, decimal Rent, RentPeriod RentPeriod, decimal RevenueSharePercent, decimal MinimumMonthlyCommission,
    bool CommissionOnNetSales, decimal SecurityDeposit, string? Notes);
public sealed record TerminateContractRequest(DateOnly Date, string Reason);

public sealed record DocumentDto(Guid Id, string Name, string Kind, string ContentType, int Size, DateOnly? ExpiresOn, DateTimeOffset UploadedAt);
public sealed record UploadDocumentRequest(Guid Id, string Name, string Kind, string ContentType, string Data, DateOnly? ExpiresOn);

public sealed record MeterDto(Guid Id, Guid VendorId, MeterKind Kind, string Serial, string Unit, decimal Rate, decimal FixedCharge, decimal InitialReading, bool IsActive,
    decimal? LastReading, DateOnly? LastReadingDate);
public sealed record SaveMeterRequest(Guid VendorId, MeterKind Kind, string Serial, string? Unit, decimal Rate, decimal FixedCharge, decimal InitialReading, bool IsActive = true);
public sealed record ReadingDto(Guid Id, Guid MeterId, string Serial, MeterKind Kind, Guid VendorId, string VendorName, DateOnly Date, decimal Reading, decimal Previous, decimal Units,
    decimal Rate, decimal Amount, bool Billed, string? Note);
public sealed record RecordReadingRequest(Guid Id, Guid MeterId, DateOnly Date, decimal Reading, decimal? Rollover, string? Note);

public sealed record ChargeDto(Guid Id, Guid VendorId, string VendorName, DateOnly Date, string Description, decimal Amount, bool Billed);
public sealed record AddChargeRequest(Guid Id, Guid VendorId, DateOnly Date, string Description, decimal Amount);

public sealed record StatementLineDto(string Kind, string Description, decimal Amount);
public sealed record SettlementDto(Guid Id, string Number, DateOnly Date, decimal Amount, Guid AccountId, string? Reference, string RecordedByName);
public sealed record StatementDto(Guid Id, string Number, Guid VendorId, string VendorName, DateOnly PeriodFrom, DateOnly PeriodTo, int Bills, decimal Sales, decimal Refunds, decimal Taxes,
    decimal CommissionBase, decimal CommissionPercent, decimal Commission, decimal Rent, decimal Utilities, decimal OtherCharges, decimal Net, decimal Settled, decimal Outstanding,
    StatementStatus Status, DateTimeOffset PreparedAt, string PreparedByName, DateTimeOffset? IssuedAt, string? IssuedByName, IReadOnlyList<StatementLineDto> Lines,
    IReadOnlyList<SettlementDto> Settlements);
public sealed record PrepareStatementRequest(Guid VendorId, DateOnly PeriodFrom, DateOnly PeriodTo);
public sealed record SettleRequest(Guid Id, decimal Amount, Guid AccountId, DateOnly? Date, string? Reference);

public sealed record SalesDayDto(DateOnly Date, Guid OutletId, string Outlet, int Bills, decimal Sales, decimal Refunds);
public sealed record PerformanceDto(Guid VendorId, string Code, string Name, string BusinessType, int Bills, decimal Sales, decimal AverageBill, decimal Commission, decimal Rent,
    decimal Utilities, decimal HotelIncome, decimal PreviousSales, decimal? GrowthPercent, decimal Balance);
public sealed record VendorPortalDto(VendorDto Vendor, IReadOnlyList<SalesDayDto> Sales, IReadOnlyList<StatementDto> Statements, IReadOnlyList<ReadingDto> Readings,
    IReadOnlyList<ChargeDto> Charges);
