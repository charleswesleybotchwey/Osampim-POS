using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Vendors.Domain;
using Osampim.Modules.Vendors.Dtos;
using Osampim.Modules.Vendors.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Vendors.Services;

/// <summary>Vendors and tenants: registration, their outlets and users, contracts, documents, meters and readings, one-off charges.</summary>
public sealed class VendorService
{
    private readonly VendorsDbContext _db;
    private readonly VendorContext _ctx;
    public const int MaxDocumentBytes = 5 * 1024 * 1024;

    public VendorService(VendorsDbContext db, VendorContext ctx) { _db = db; _ctx = ctx; }

    public static ContractDto ContractDto(VendorContract c, DateOnly today)
    {
        var active = c.Status == ContractStatus.Active && c.StartDate <= today && (c.EndDate is null || c.EndDate >= today);
        return new ContractDto(c.Id, c.VendorId, c.Number, c.StartDate, c.EndDate, c.Rent, c.RentPeriod, VendorMath.R2(VendorMath.MonthlyRent(c.Rent, c.RentPeriod)), c.RevenueSharePercent,
            c.MinimumMonthlyCommission, c.CommissionOnNetSales, c.SecurityDeposit, c.Status, c.TerminatedOn, c.Notes, active,
            c.EndDate is { } e && c.Status == ContractStatus.Active ? e.DayNumber - today.DayNumber : null);
    }

    /// <summary>What each vendor is owed (positive) or owes (negative) on issued statements.</summary>
    public async Task<Dictionary<Guid, decimal>> BalancesAsync(CancellationToken ct) =>
        (await _db.Statements.AsNoTracking().Where(s => s.CompanyId == _ctx.CompanyId && s.Status == StatementStatus.Issued).Select(s => new { s.VendorId, Left = s.Net - s.Settled }).ToListAsync(ct))
            .GroupBy(x => x.VendorId).ToDictionary(g => g.Key, g => g.Sum(x => x.Left));

    public async Task<IReadOnlyList<VendorSummaryDto>> ListAsync(bool includeInactive, CancellationToken ct)
    {
        var q = _db.Vendors.AsNoTracking().Where(v => v.CompanyId == _ctx.CompanyId);
        if (!includeInactive) q = q.Where(v => v.IsActive);
        var vendors = await q.OrderBy(v => v.Name).ToListAsync(ct);
        var outlets = await _ctx.OutletsAsync(ct);
        var links = await _db.Outlets.AsNoTracking().Where(o => o.CompanyId == _ctx.CompanyId).ToListAsync(ct);
        var contracts = await _db.Contracts.AsNoTracking().Where(c => c.CompanyId == _ctx.CompanyId).ToListAsync(ct);
        var balances = await BalancesAsync(ct);
        var last = (await _db.Statements.AsNoTracking().Where(s => s.CompanyId == _ctx.CompanyId && s.Status != StatementStatus.Draft && s.Status != StatementStatus.Cancelled)
            .Select(s => new { s.VendorId, s.PeriodTo }).ToListAsync(ct)).GroupBy(x => x.VendorId).ToDictionary(g => g.Key, g => g.Max(x => x.PeriodTo));
        var today = _ctx.Today;
        return vendors.Select(v =>
        {
            var current = contracts.Where(c => c.VendorId == v.Id && c.Status == ContractStatus.Active).OrderByDescending(c => c.StartDate).FirstOrDefault();
            return new VendorSummaryDto(v.Id, v.Code, v.Name, v.BusinessType, v.ContactName, v.Phone, v.IsActive,
                links.Where(l => l.VendorId == v.Id).Select(l => new OutletRef(l.OutletId, outlets.GetValueOrDefault(l.OutletId)?.Name ?? "?")).ToList(),
                current is null ? null : ContractDto(current, today), balances.GetValueOrDefault(v.Id), last.TryGetValue(v.Id, out var d) ? d : null);
        }).ToList();
    }

    public async Task<Result<VendorDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var v = await _db.Vendors.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        return v is null ? Error.NotFound("Vendor") : await ToDtoAsync(v, ct);
    }

    public async Task<VendorDto> ToDtoAsync(Vendor v, CancellationToken ct)
    {
        var outlets = await _ctx.OutletsAsync(ct);
        var links = await _db.Outlets.AsNoTracking().Where(o => o.VendorId == v.Id).ToListAsync(ct);
        var userIds = await _db.Users.AsNoTracking().Where(u => u.VendorId == v.Id).Select(u => u.UserId).ToListAsync(ct);
        var names = await _ctx.UserNamesAsync(userIds, ct);
        var contracts = await _db.Contracts.AsNoTracking().Where(c => c.VendorId == v.Id).OrderByDescending(c => c.StartDate).ToListAsync(ct);
        var docs = await _db.Documents.AsNoTracking().Where(d => d.VendorId == v.Id).OrderByDescending(d => d.UploadedAt)
            .Select(d => new DocumentDto(d.Id, d.Name, d.Kind, d.ContentType, d.Size, d.ExpiresOn, d.UploadedAt)).ToListAsync(ct);
        var meters = await MetersAsync(v.Id, ct);
        var balance = (await BalancesAsync(ct)).GetValueOrDefault(v.Id);
        return new VendorDto(v.Id, v.Code, v.Name, v.BusinessType, v.ContactName, v.Phone, v.Email, v.Tin, v.BankName, v.BankAccount, v.MomoNumber, v.IsActive, v.Notes,
            links.Select(l => new OutletRef(l.OutletId, outlets.GetValueOrDefault(l.OutletId)?.Name ?? "?")).ToList(),
            userIds.Select(u => new UserLink(u, names.GetValueOrDefault(u) ?? "?")).ToList(), contracts.Select(c => ContractDto(c, _ctx.Today)).ToList(), docs, meters, balance);
    }

    public async Task<Result<VendorDto>> SaveAsync(Guid? id, SaveVendorRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || string.IsNullOrWhiteSpace(r.BusinessType)) return Error.Validation("Enter the name and the kind of business.");
        var code = await Osampim.Shared.Codes.PickAsync(r.Code, r.Name, c => _db.Vendors.AnyAsync(x => x.CompanyId == _ctx.CompanyId && x.Code == c && x.Id != (id ?? Guid.Empty), ct));
        if (await _db.Vendors.AnyAsync(v => v.CompanyId == _ctx.CompanyId && v.Code == code && v.Id != (id ?? Guid.Empty), ct)) return Error.Conflict($"Code {code} is taken.");
        var outletIds = (r.OutletIds ?? new()).Distinct().ToList();
        var userIds = (r.UserIds ?? new()).Distinct().ToList();
        var outlets = await _ctx.OutletsAsync(ct);
        if (outletIds.Any(o => !outlets.ContainsKey(o))) return Error.Validation("An outlet was not found.");
        var takenOutlet = await _db.Outlets.AsNoTracking().Where(o => outletIds.Contains(o.OutletId) && o.VendorId != (id ?? Guid.Empty)).Select(o => o.OutletId).FirstOrDefaultAsync(ct);
        if (takenOutlet != Guid.Empty) return Error.Conflict($"{outlets[takenOutlet].Name} is already run by another vendor.");
        if (await _db.Users.AnyAsync(u => userIds.Contains(u.UserId) && u.VendorId != (id ?? Guid.Empty), ct)) return Error.Conflict("A login is already linked to another vendor.");
        if (userIds.Count > 0 && outletIds.Count == 0) return Error.Validation("Give the vendor an outlet before linking its users (they are confined to it).");
        Vendor? v = id is { } vid ? await _db.Vendors.FirstOrDefaultAsync(x => x.Id == vid && x.CompanyId == _ctx.CompanyId, ct) : null;
        if (id is not null && v is null) return Error.NotFound("Vendor");
        if (v is null) { v = new Vendor { CompanyId = _ctx.CompanyId }; _db.Vendors.Add(v); }
        v.Code = code; v.Name = r.Name.Trim(); v.BusinessType = r.BusinessType.Trim(); v.ContactName = r.ContactName?.Trim(); v.Phone = r.Phone?.Trim(); v.Email = r.Email?.Trim();
        v.Tin = r.Tin?.Trim(); v.BankName = r.BankName?.Trim(); v.BankAccount = r.BankAccount?.Trim(); v.MomoNumber = r.MomoNumber?.Trim(); v.IsActive = r.IsActive; v.Notes = r.Notes?.Trim();
        var curOutlets = await _db.Outlets.Where(o => o.VendorId == v.Id).ToListAsync(ct);
        _db.Outlets.RemoveRange(curOutlets.Where(o => !outletIds.Contains(o.OutletId)));
        foreach (var o in outletIds.Where(o => curOutlets.All(c => c.OutletId != o))) _db.Outlets.Add(new VendorOutlet { CompanyId = _ctx.CompanyId, VendorId = v.Id, OutletId = o });
        var curUsers = await _db.Users.Where(u => u.VendorId == v.Id).ToListAsync(ct);
        _db.Users.RemoveRange(curUsers.Where(u => !userIds.Contains(u.UserId)));
        foreach (var u in userIds.Where(u => curUsers.All(c => c.UserId != u))) _db.Users.Add(new VendorUser { CompanyId = _ctx.CompanyId, VendorId = v.Id, UserId = u });
        await _db.SaveChangesAsync(ct);
        return await ToDtoAsync(v, ct);
    }

    // ================= contracts =================

    public async Task<Result<ContractDto>> SaveContractAsync(Guid vendorId, Guid? id, SaveContractRequest r, CancellationToken ct)
    {
        if (!await _db.Vendors.AnyAsync(v => v.Id == vendorId && v.CompanyId == _ctx.CompanyId, ct)) return Error.NotFound("Vendor");
        if (r.EndDate is { } end && end < r.StartDate) return Error.Validation("The contract ends before it starts.");
        if (r.Rent < 0 || r.RevenueSharePercent is < 0 or > 100 || r.MinimumMonthlyCommission < 0 || r.SecurityDeposit < 0) return Error.Validation("Rent, deposit and minimum cannot be negative; the share is 0–100%.");
        if (r.Rent == 0 && r.RevenueSharePercent == 0 && r.MinimumMonthlyCommission == 0) return Error.Validation("Set a rent, a revenue share or both.");
        var others = await _db.Contracts.AsNoTracking().Where(c => c.VendorId == vendorId && c.Status == ContractStatus.Active && c.Id != (id ?? Guid.Empty)).ToListAsync(ct);
        if (others.Any(c => c.StartDate <= (r.EndDate ?? DateOnly.MaxValue) && (c.EndDate ?? DateOnly.MaxValue) >= r.StartDate))
            return Error.Conflict("Another active contract covers part of those dates; end it first.");
        VendorContract? c = id is { } cid ? await _db.Contracts.FirstOrDefaultAsync(x => x.Id == cid && x.VendorId == vendorId, ct) : null;
        if (id is not null && c is null) return Error.NotFound("Contract");
        if (c is not null && c.Status != ContractStatus.Active) return Error.Conflict("The contract has ended.");
        if (c is null)
        {
            var branch = await _ctx.BranchAsync(ct);
            c = new VendorContract { CompanyId = _ctx.CompanyId, VendorId = vendorId, Number = await _ctx.Numbers.NextAsync(branch, "VCON", "VC", ct) };
            _db.Contracts.Add(c);
        }
        else if (await _db.Statements.AnyAsync(s => s.ContractId == c.Id && s.Status != StatementStatus.Draft && s.Status != StatementStatus.Cancelled, ct)
                 && (c.Rent != r.Rent || c.RevenueSharePercent != r.RevenueSharePercent || c.StartDate != r.StartDate))
            return Error.Conflict("Statements have been issued under this contract; end it and start a new one to change its terms.");
        c.StartDate = r.StartDate; c.EndDate = r.EndDate; c.Rent = r.Rent; c.RentPeriod = r.RentPeriod; c.RevenueSharePercent = r.RevenueSharePercent;
        c.MinimumMonthlyCommission = r.MinimumMonthlyCommission; c.CommissionOnNetSales = r.CommissionOnNetSales; c.SecurityDeposit = r.SecurityDeposit; c.Notes = r.Notes?.Trim();
        await _db.SaveChangesAsync(ct);
        return ContractDto(c, _ctx.Today);
    }

    public async Task<Result<ContractDto>> TerminateContractAsync(Guid vendorId, Guid id, TerminateContractRequest r, CancellationToken ct)
    {
        var c = await _db.Contracts.FirstOrDefaultAsync(x => x.Id == id && x.VendorId == vendorId && x.CompanyId == _ctx.CompanyId, ct);
        if (c is null) return Error.NotFound("Contract");
        if (c.Status != ContractStatus.Active) return Error.Conflict("The contract has already ended.");
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Say why the contract ends.");
        if (r.Date < c.StartDate) return Error.Validation("It cannot end before it started.");
        c.Status = ContractStatus.Terminated; c.TerminatedOn = r.Date; c.EndDate = c.EndDate is { } e && e < r.Date ? e : r.Date;
        c.Notes = $"{c.Notes} Ended {r.Date:d MMM yyyy}: {r.Reason.Trim()}".Trim();
        await _db.SaveChangesAsync(ct);
        return ContractDto(c, _ctx.Today);
    }

    // ================= documents =================

    public async Task<Result<DocumentDto>> UploadAsync(Guid vendorId, UploadDocumentRequest r, CancellationToken ct)
    {
        if (!await _db.Vendors.AnyAsync(v => v.Id == vendorId && v.CompanyId == _ctx.CompanyId, ct)) return Error.NotFound("Vendor");
        if (string.IsNullOrWhiteSpace(r.Name) || string.IsNullOrWhiteSpace(r.Data)) return Error.Validation("Choose a file.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(r.Data); } catch (FormatException) { return Error.Validation("The file could not be read."); }
        if (bytes.Length > MaxDocumentBytes) return Error.Validation("Documents can be up to 5 MB.");
        var d = new VendorDocument(r.Id) { CompanyId = _ctx.CompanyId, VendorId = vendorId, Name = r.Name.Trim(), Kind = string.IsNullOrWhiteSpace(r.Kind) ? "Other" : r.Kind.Trim(),
            ContentType = Osampim.Shared.FileKinds.Document(bytes), Size = bytes.Length, Data = r.Data, ExpiresOn = r.ExpiresOn,
            UploadedAt = _ctx.Now, UploadedBy = _ctx.UserId };
        _db.Documents.Add(d);
        await _db.SaveChangesAsync(ct);
        return new DocumentDto(d.Id, d.Name, d.Kind, d.ContentType, d.Size, d.ExpiresOn, d.UploadedAt);
    }

    public async Task<(string Name, string ContentType, byte[] Bytes)?> DownloadAsync(Guid vendorId, Guid id, CancellationToken ct)
    {
        var d = await _db.Documents.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.VendorId == vendorId && x.CompanyId == _ctx.CompanyId, ct);
        return d is null ? null : (d.Name, d.ContentType, Convert.FromBase64String(d.Data));
    }

    public async Task<Result> DeleteDocumentAsync(Guid vendorId, Guid id, CancellationToken ct)
    {
        var d = await _db.Documents.FirstOrDefaultAsync(x => x.Id == id && x.VendorId == vendorId && x.CompanyId == _ctx.CompanyId, ct);
        if (d is null) return Result.Failure(Error.NotFound("Document"));
        _db.Documents.Remove(d);
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    // ================= meters and readings =================

    public async Task<IReadOnlyList<MeterDto>> MetersAsync(Guid? vendorId, CancellationToken ct)
    {
        var q = _db.Meters.AsNoTracking().Where(m => m.CompanyId == _ctx.CompanyId);
        if (vendorId is not null) q = q.Where(m => m.VendorId == vendorId);
        var meters = await q.OrderBy(m => m.Kind).ThenBy(m => m.Serial).ToListAsync(ct);
        var ids = meters.Select(m => m.Id).ToList();
        var last = (await _db.Readings.AsNoTracking().Where(r => ids.Contains(r.MeterId)).Select(r => new { r.MeterId, r.Date, r.Reading, r.RecordedAt }).ToListAsync(ct))
            .GroupBy(r => r.MeterId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Date).ThenByDescending(x => x.RecordedAt).First());
        return meters.Select(m => new MeterDto(m.Id, m.VendorId, m.Kind, m.Serial, m.Unit, m.Rate, m.FixedCharge, m.InitialReading, m.IsActive,
            last.GetValueOrDefault(m.Id)?.Reading, last.GetValueOrDefault(m.Id)?.Date)).ToList();
    }

    public async Task<Result<MeterDto>> SaveMeterAsync(Guid? id, SaveMeterRequest r, CancellationToken ct)
    {
        if (!await _db.Vendors.AnyAsync(v => v.Id == r.VendorId && v.CompanyId == _ctx.CompanyId, ct)) return Error.NotFound("Vendor");
        if (string.IsNullOrWhiteSpace(r.Serial)) return Error.Validation("Enter the meter number.");
        if (r.Rate < 0 || r.FixedCharge < 0 || r.InitialReading < 0) return Error.Validation("Rates and readings cannot be negative.");
        var serial = r.Serial.Trim().ToUpperInvariant();
        if (await _db.Meters.AnyAsync(m => m.CompanyId == _ctx.CompanyId && m.Serial == serial && m.Id != (id ?? Guid.Empty), ct)) return Error.Conflict($"Meter {serial} is already registered.");
        Meter? m = id is { } mid ? await _db.Meters.FirstOrDefaultAsync(x => x.Id == mid && x.CompanyId == _ctx.CompanyId, ct) : null;
        if (id is not null && m is null) return Error.NotFound("Meter");
        if (m is null) { m = new Meter { CompanyId = _ctx.CompanyId }; _db.Meters.Add(m); }
        else if (m.InitialReading != r.InitialReading && await _db.Readings.AnyAsync(x => x.MeterId == m.Id, ct)) return Error.Conflict("The meter has readings; its starting reading cannot change.");
        m.VendorId = r.VendorId; m.Kind = r.Kind; m.Serial = serial; m.Unit = string.IsNullOrWhiteSpace(r.Unit) ? (r.Kind == MeterKind.Electricity ? "kWh" : "m³") : r.Unit.Trim();
        m.Rate = r.Rate; m.FixedCharge = r.FixedCharge; m.InitialReading = r.InitialReading; m.IsActive = r.IsActive;
        await _db.SaveChangesAsync(ct);
        return (await MetersAsync(m.VendorId, ct)).First(x => x.Id == m.Id);
    }

    public async Task<IReadOnlyList<ReadingDto>> ReadingsAsync(Guid? vendorId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var q = _db.Readings.AsNoTracking().Where(r => r.CompanyId == _ctx.CompanyId);
        if (vendorId is not null) q = q.Where(r => r.VendorId == vendorId);
        if (from is not null) q = q.Where(r => r.Date >= from);
        if (to is not null) q = q.Where(r => r.Date <= to);
        var list = await q.OrderByDescending(r => r.Date).Take(500).ToListAsync(ct);
        var meters = await _db.Meters.AsNoTracking().Where(m => m.CompanyId == _ctx.CompanyId).ToDictionaryAsync(m => m.Id, ct);
        var vendors = await _db.Vendors.AsNoTracking().Where(v => v.CompanyId == _ctx.CompanyId).ToDictionaryAsync(v => v.Id, v => v.Name, ct);
        return list.Select(r => new ReadingDto(r.Id, r.MeterId, meters.GetValueOrDefault(r.MeterId)?.Serial ?? "?", meters.GetValueOrDefault(r.MeterId)?.Kind ?? MeterKind.Electricity,
            r.VendorId, vendors.GetValueOrDefault(r.VendorId) ?? "?", r.Date, r.Reading, r.Previous, r.Units, r.Rate, r.Amount, r.StatementId is not null, r.Note)).ToList();
    }

    /// <summary>Records a reading; units since the previous one (or the meter's starting reading) are charged at the meter's rate on the next statement.</summary>
    public async Task<Result<ReadingDto>> RecordReadingAsync(RecordReadingRequest r, CancellationToken ct)
    {
        if (await _db.Readings.AsNoTracking().AnyAsync(x => x.Id == r.Id, ct)) return (await ReadingsAsync(null, null, null, ct)).First(x => x.Id == r.Id);
        var m = await _db.Meters.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.MeterId && x.CompanyId == _ctx.CompanyId, ct);
        if (m is null) return Error.NotFound("Meter");
        if (!m.IsActive) return Error.Conflict($"Meter {m.Serial} is not in use.");
        if (r.Date > _ctx.Today) return Error.Validation("The reading date is in the future.");
        var prev = await _db.Readings.AsNoTracking().Where(x => x.MeterId == m.Id).OrderByDescending(x => x.Date).ThenByDescending(x => x.RecordedAt).FirstOrDefaultAsync(ct);
        if (prev is not null && r.Date < prev.Date) return Error.Validation($"The last reading was on {prev.Date:d MMM yyyy}; enter readings in order.");
        var previous = prev?.Reading ?? m.InitialReading;
        decimal units;
        try { units = VendorMath.Units(previous, r.Reading, r.Rollover ?? 0); }
        catch (ArgumentException) { return Error.Validation($"The reading {r.Reading:N2} is below the previous {previous:N2}. If the meter rolled over, give its maximum."); }
        var reading = new MeterReading(r.Id) { CompanyId = _ctx.CompanyId, MeterId = m.Id, VendorId = m.VendorId, Date = r.Date, Reading = r.Reading, Previous = previous, Units = units,
            Rate = m.Rate, Amount = VendorMath.R2(units * m.Rate), Note = r.Note?.Trim(), RecordedAt = _ctx.Now, RecordedBy = _ctx.UserId };
        _db.Readings.Add(reading);
        await _db.SaveChangesAsync(ct);
        return (await ReadingsAsync(m.VendorId, r.Date, r.Date, ct)).First(x => x.Id == reading.Id);
    }

    public async Task<Result> DeleteReadingAsync(Guid id, CancellationToken ct)
    {
        var r = await _db.Readings.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (r is null) return Result.Failure(Error.NotFound("Reading"));
        if (r.StatementId is not null) return Result.Failure(Error.Conflict("The reading is on a statement."));
        if (await _db.Readings.AnyAsync(x => x.MeterId == r.MeterId && (x.Date > r.Date || (x.Date == r.Date && x.RecordedAt > r.RecordedAt)), ct))
            return Result.Failure(Error.Conflict("Only the latest reading of a meter can be removed."));
        _db.Readings.Remove(r);
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    // ================= charges =================

    public async Task<IReadOnlyList<ChargeDto>> ChargesAsync(Guid? vendorId, bool unbilledOnly, CancellationToken ct)
    {
        var q = _db.Charges.AsNoTracking().Where(c => c.CompanyId == _ctx.CompanyId);
        if (vendorId is not null) q = q.Where(c => c.VendorId == vendorId);
        if (unbilledOnly) q = q.Where(c => c.StatementId == null);
        var list = await q.OrderByDescending(c => c.Date).Take(500).ToListAsync(ct);
        var vendors = await _db.Vendors.AsNoTracking().Where(v => v.CompanyId == _ctx.CompanyId).ToDictionaryAsync(v => v.Id, v => v.Name, ct);
        return list.Select(c => new ChargeDto(c.Id, c.VendorId, vendors.GetValueOrDefault(c.VendorId) ?? "?", c.Date, c.Description, c.Amount, c.StatementId is not null)).ToList();
    }

    public async Task<Result<ChargeDto>> AddChargeAsync(AddChargeRequest r, CancellationToken ct)
    {
        if (await _db.Charges.AsNoTracking().AnyAsync(x => x.Id == r.Id, ct)) return (await ChargesAsync(r.VendorId, false, ct)).First(x => x.Id == r.Id);
        if (!await _db.Vendors.AnyAsync(v => v.Id == r.VendorId && v.CompanyId == _ctx.CompanyId, ct)) return Error.NotFound("Vendor");
        if (string.IsNullOrWhiteSpace(r.Description) || r.Amount == 0) return Error.Validation("Describe the charge and give an amount (negative for a credit).");
        var c = new VendorCharge(r.Id) { CompanyId = _ctx.CompanyId, VendorId = r.VendorId, Date = r.Date, Description = r.Description.Trim(), Amount = VendorMath.R2(r.Amount),
            RecordedAt = _ctx.Now, RecordedBy = _ctx.UserId };
        _db.Charges.Add(c);
        await _db.SaveChangesAsync(ct);
        return (await ChargesAsync(r.VendorId, false, ct)).First(x => x.Id == c.Id);
    }

    public async Task<Result> DeleteChargeAsync(Guid id, CancellationToken ct)
    {
        var c = await _db.Charges.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (c is null) return Result.Failure(Error.NotFound("Charge"));
        if (c.StatementId is not null) return Result.Failure(Error.Conflict("The charge is on a statement."));
        _db.Charges.Remove(c);
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
