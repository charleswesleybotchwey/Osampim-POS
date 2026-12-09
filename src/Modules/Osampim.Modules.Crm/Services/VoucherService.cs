using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.Crm.Domain;
using Osampim.Modules.Crm.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Crm.Services;

/// <summary>
/// Gift and promotional vouchers (a liability until used: account 2310, key pay.Voucher) and coupons (discount codes).
/// Selling a gift voucher posts Dr money / Cr vouchers outstanding; a promotional one Dr loyalty and marketing cost / Cr vouchers outstanding.
/// Using one at the POS is the Voucher payment method; what expires unused goes to income (gift) or back off the cost (promotional).
/// </summary>
public sealed class VoucherService
{
    private readonly CrmDbContext _db;
    private readonly CrmContext _ctx;
    public VoucherService(CrmDbContext db, CrmContext ctx) { _db = db; _ctx = ctx; }
    private Guid CompanyId => _ctx.CompanyId;

    public static VoucherDto ToDto(Voucher v, IEnumerable<VoucherUse> uses) => new(v.Id, v.Code, v.Kind, v.Value, v.Balance, v.GuestId, v.IssuedToName, v.ExpiresOn, v.Status, v.Price,
        v.IssuedAt, v.IssuedByName, v.Note, v.CancelReason, uses.OrderBy(u => u.At).Select(u => new VoucherUseDto(u.Id, u.Amount, u.Reference, u.At, u.ReversedAt != null)).ToList());

    /// <summary>Accepts the code with or without dashes and spaces.</summary>
    public static string VoucherKey(string code)
    {
        var c = CrmMath.NormaliseCode(code).Replace("-", "");
        return c.Length == 10 && c.StartsWith("GV") ? $"GV-{c[2..6]}-{c[6..]}" : CrmMath.NormaliseCode(code);
    }

    public async Task<IReadOnlyList<VoucherDto>> ListAsync(VoucherStatus? status, string? search, CancellationToken ct)
    {
        var q = _db.Vouchers.AsNoTracking().Where(v => v.CompanyId == CompanyId);
        if (status is { } s) q = q.Where(v => v.Status == s);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var like = $"%{search.Trim()}%"; var key = VoucherKey(search);
            q = q.Where(v => v.Code == key || EF.Functions.ILike(v.Code, like) || (v.IssuedToName != null && EF.Functions.ILike(v.IssuedToName, like)));
        }
        var list = await q.OrderByDescending(v => v.IssuedAt).Take(300).ToListAsync(ct);
        var ids = list.Select(v => v.Id).ToList();
        var uses = await _db.VoucherUses.AsNoTracking().Where(u => ids.Contains(u.VoucherId)).ToListAsync(ct);
        return list.Select(v => ToDto(v, uses.Where(u => u.VoucherId == v.Id))).ToList();
    }

    public async Task<Result<VoucherDto>> GetAsync(Guid? id, string? code, CancellationToken ct)
    {
        var key = code is null ? null : VoucherKey(code);
        var v = await _db.Vouchers.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == CompanyId && (id != null ? x.Id == id : x.Code == key), ct);
        if (v is null) return Error.NotFound("Voucher");
        return ToDto(v, await _db.VoucherUses.AsNoTracking().Where(u => u.VoucherId == v.Id).ToListAsync(ct));
    }

    public async Task<Result<VoucherDto>> IssueAsync(IssueVoucherRequest r, CancellationToken ct)
    {
        if (await _db.Vouchers.AnyAsync(v => v.Id == r.Id, ct)) return await GetAsync(r.Id, null, ct);
        var value = CrmMath.R2(r.Value); var price = r.Kind == VoucherKind.Promotional ? 0m : CrmMath.R2(r.Price);
        if (value <= 0) return Error.Validation("Enter the voucher's value.");
        if (price < 0 || price > value) return Error.Validation("The price is between nothing and the voucher's value.");
        if (r.Kind == VoucherKind.Gift && price <= 0) return Error.Validation("Enter what the buyer paid, or issue a promotional voucher.");
        if (r.ExpiresOn is { } exp && exp < _ctx.Today) return Error.Validation("The expiry date has passed.");
        if (price > 0 && (r.PaidFromAccountId is null || (await _ctx.MoneyAccountsAsync(ct)).All(a => a.Id != r.PaidFromAccountId))) return Error.Validation("Choose the cash, bank or mobile money account the payment went into.");
        string? toName = r.IssuedToName?.Trim();
        if (r.GuestId is { } gid)
        {
            var g = (await _ctx.Guests.GetAsync(CompanyId, new[] { gid }, ct)).GetValueOrDefault(gid);
            if (g is null) return Error.Validation("Guest not found.");
            toName ??= g.FullName;
        }
        var branch = await _ctx.BranchAsync(ct);
        string code;
        do code = CrmMath.VoucherCode(); while (await _db.Vouchers.AnyAsync(v => v.CompanyId == CompanyId && v.Code == code, ct));
        var who = await _ctx.UserNameAsync(ct);
        var lines = new List<JournalPostLine>();
        if (price > 0) lines.Add(new JournalPostLine(null, r.PaidFromAccountId, price, 0, $"Gift voucher {code} sold"));
        if (value > price) lines.Add(new JournalPostLine("loyalty_cost", null, value - price, 0, r.Kind == VoucherKind.Gift ? $"Voucher {code} discount" : $"Promotional voucher {code}"));
        lines.Add(new JournalPostLine("pay.Voucher", null, 0, value, $"Voucher {code}"));
        var journal = await _ctx.Journals.PostAsync(new JournalPostRequest(CompanyId, branch, _ctx.Today, "Voucher", $"issue:{r.Id:N}",
            $"{(r.Kind == VoucherKind.Gift ? "Gift" : "Promotional")} voucher {code}{(toName is null ? "" : $" for {toName}")}", lines, code), ct);
        var voucher = new Voucher(r.Id)
        {
            CompanyId = CompanyId, BranchId = branch, Code = code, Kind = r.Kind, Value = value, Balance = value, GuestId = r.GuestId, IssuedToName = LoyaltyEngine.Cut(toName, 128) is { Length: > 0 } n ? n : null,
            ExpiresOn = r.ExpiresOn, Price = price, PaidAccountId = price > 0 ? r.PaidFromAccountId : null, JournalId = journal, IssuedAt = _ctx.Now, IssuedByName = who,
            Note = string.IsNullOrWhiteSpace(r.Note) ? null : LoyaltyEngine.Cut(r.Note.Trim(), 256)
        };
        _db.Vouchers.Add(voucher);
        await _db.SaveChangesAsync(ct);
        return ToDto(voucher, Array.Empty<VoucherUse>());
    }

    public async Task<Result<VoucherDto>> CancelAsync(Guid id, CancelRequest r, CancellationToken ct)
    {
        var v = await _db.Vouchers.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (v is null) return Error.NotFound("Voucher");
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Say why the voucher is cancelled.");
        if (v.Status != VoucherStatus.Active) return Error.Conflict($"Voucher {v.Code} is {v.Status.ToString().ToLowerInvariant()}.");
        if (v.Balance != v.Value) return Error.Conflict($"Voucher {v.Code} has been used; only unused vouchers can be cancelled.");
        if (v.Price > 0 && (r.RefundFromAccountId is null || (await _ctx.MoneyAccountsAsync(ct)).All(a => a.Id != r.RefundFromAccountId)))
            return Error.Validation("Choose the account the buyer's money is refunded from.");
        var lines = new List<JournalPostLine> { new("pay.Voucher", null, v.Value, 0, $"Voucher {v.Code} cancelled") };
        if (v.Price > 0) lines.Add(new JournalPostLine(null, r.RefundFromAccountId, 0, v.Price, $"Voucher {v.Code} refunded"));
        if (v.Value > v.Price) lines.Add(new JournalPostLine("loyalty_cost", null, 0, v.Value - v.Price, $"Voucher {v.Code} cancelled"));
        await _ctx.Journals.PostAsync(new JournalPostRequest(CompanyId, v.BranchId, _ctx.Today, "Voucher", $"cancel:{v.Id:N}", $"Voucher {v.Code} cancelled: {r.Reason.Trim()}", lines, v.Code), ct);
        v.Status = VoucherStatus.Cancelled; v.Balance = 0; v.CancelReason = LoyaltyEngine.Cut(r.Reason.Trim(), 256);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(v.Id, null, ct);
    }

    // ---------- coupons ----------
    public static CouponDto ToDto(Coupon c, int uses, decimal given) => new(c.Id, c.Code, c.Description, c.DiscountType, c.DiscountValue, c.MinSpend, c.MaxDiscount, c.ValidFrom, c.ValidTo,
        c.UsageLimit, c.PerGuestLimit, c.MembersOnly, c.IsActive, uses, given);

    public async Task<IReadOnlyList<CouponDto>> CouponsAsync(CancellationToken ct)
    {
        var list = await _db.Coupons.AsNoTracking().Where(c => c.CompanyId == CompanyId).OrderByDescending(c => c.IsActive).ThenBy(c => c.Code).ToListAsync(ct);
        var ids = list.Select(c => c.Id).ToList();
        var uses = await _db.CouponUses.AsNoTracking().Where(u => ids.Contains(u.CouponId)).GroupBy(u => u.CouponId)
            .Select(g => new { g.Key, N = g.Count(), D = g.Sum(x => x.Discount) }).ToDictionaryAsync(x => x.Key, ct);
        return list.Select(c => ToDto(c, uses.GetValueOrDefault(c.Id)?.N ?? 0, uses.GetValueOrDefault(c.Id)?.D ?? 0)).ToList();
    }

    public async Task<Result<CouponDto>> SaveCouponAsync(Guid? id, SaveCouponRequest r, CancellationToken ct)
    {
        var code = CrmMath.NormaliseCode(r.Code ?? "");
        if (code.Length < 3 || code.Length > 24 || !code.All(ch => char.IsLetterOrDigit(ch) || ch == '-')) return Error.Validation("The code is 3 to 24 letters, digits or dashes.");
        if (string.IsNullOrWhiteSpace(r.Description)) return Error.Validation("Describe the offer.");
        if (r.DiscountValue <= 0 || (r.DiscountType == DiscountKind.Percent && r.DiscountValue > 100)) return Error.Validation("The discount is above nothing (and at most 100%).");
        if (r.ValidFrom is { } f && r.ValidTo is { } t && t < f) return Error.Validation("The coupon ends before it starts.");
        if (r.UsageLimit is <= 0 || r.PerGuestLimit is <= 0 || r.MinSpend < 0 || r.MaxDiscount is < 0) return Error.Validation("Limits and amounts cannot be negative.");
        if (await _db.Coupons.AnyAsync(c => c.CompanyId == CompanyId && c.Code == code && c.Id != id, ct)) return Error.Conflict($"Coupon {code} already exists.");
        var c = id is null ? new Coupon { CompanyId = CompanyId } : await _db.Coupons.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (c is null) return Error.NotFound("Coupon");
        if (id is null) _db.Coupons.Add(c);
        c.Code = code; c.Description = LoyaltyEngine.Cut(r.Description.Trim(), 128); c.DiscountType = r.DiscountType; c.DiscountValue = CrmMath.R2(r.DiscountValue); c.MinSpend = CrmMath.R2(r.MinSpend);
        c.MaxDiscount = r.MaxDiscount is > 0 ? CrmMath.R2(r.MaxDiscount.Value) : null; c.ValidFrom = r.ValidFrom; c.ValidTo = r.ValidTo; c.UsageLimit = r.UsageLimit; c.PerGuestLimit = r.PerGuestLimit;
        c.MembersOnly = r.MembersOnly; c.IsActive = r.IsActive;
        await _db.SaveChangesAsync(ct);
        var uses = await _db.CouponUses.AsNoTracking().Where(u => u.CouponId == c.Id).ToListAsync(ct);
        return ToDto(c, uses.Count, uses.Sum(u => u.Discount));
    }
}

/// <summary>Coupons, points and vouchers for the POS (Sales calls these through Crm.Contracts). Works for an explicit company.</summary>
public sealed class CrmWallet : ICoupons, ILoyaltyWallet
{
    private readonly CrmDbContext _db;
    private readonly LoyaltyEngine _loyalty;
    private readonly IClock _clock;
    public CrmWallet(CrmDbContext db, LoyaltyEngine loyalty, IClock clock) { _db = db; _loyalty = loyalty; _clock = clock; }

    public async Task<Result<CouponQuote>> QuoteAsync(Guid companyId, string code, Guid? guestId, decimal subtotal, Guid? excludeOrderId, CancellationToken ct)
    {
        var key = CrmMath.NormaliseCode(code ?? "");
        var c = await _db.Coupons.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId && x.Code == key, ct);
        if (c is null) return Error.Validation($"There is no coupon {key}.");
        var uses = await _db.CouponUses.AsNoTracking().CountAsync(u => u.CouponId == c.Id && u.Id != excludeOrderId, ct);
        var guestUses = guestId is null ? 0 : await _db.CouponUses.AsNoTracking().CountAsync(u => u.CouponId == c.Id && u.GuestId == guestId && u.Id != excludeOrderId, ct);
        var member = guestId is { } g && await _db.Profiles.AsNoTracking().AnyAsync(p => p.Id == g && p.MembershipNumber != null, ct);
        var problem = CrmMath.CouponProblem(c, _loyalty.Today, subtotal, uses, guestUses, guestId is not null, member);
        if (problem is not null) return Error.Conflict(problem);
        return new CouponQuote(c.Id, c.Code, c.Description, c.DiscountType.ToString(), c.DiscountValue, CrmMath.CouponDiscount(c.DiscountType, c.DiscountValue, subtotal, c.MaxDiscount));
    }

    public async Task RecordCouponAsync(CouponRedeemed e, CancellationToken ct)
    {
        if (await _db.CouponUses.AnyAsync(u => u.Id == e.OrderId, ct)) return;
        var key = CrmMath.NormaliseCode(e.Code);
        var c = await _db.Coupons.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == e.CompanyId && x.Code == key, ct);
        if (c is null) return;
        _db.CouponUses.Add(new CouponUse { Id = e.OrderId, CouponId = c.Id, GuestId = e.GuestId, OrderNumber = LoyaltyEngine.Cut(e.OrderNumber, 32), Discount = CrmMath.R2(e.Discount), At = e.At });
        await _db.SaveChangesAsync(ct);
    }

    public Task<Result<PointsRedemption>> RedeemPointsAsync(Guid companyId, Guid guestId, Guid paymentId, decimal amount, string reference, CancellationToken ct) =>
        _loyalty.RedeemAsync(companyId, guestId, paymentId, amount, reference, ct);

    public Task ReversePointsAsync(Guid companyId, Guid paymentId, string reason, CancellationToken ct) => _loyalty.ReverseRedemptionAsync(companyId, paymentId, reason, ct);

    public async Task<Result<decimal>> RedeemVoucherAsync(Guid companyId, string code, Guid paymentId, decimal amount, string reference, CancellationToken ct)
    {
        if (await _db.VoucherUses.AsNoTracking().FirstOrDefaultAsync(u => u.Id == paymentId, ct) is { } done)
            return (await _db.Vouchers.AsNoTracking().FirstAsync(v => v.Id == done.VoucherId, ct)).Balance;
        var key = VoucherService.VoucherKey(code ?? "");
        var v = await _db.Vouchers.FirstOrDefaultAsync(x => x.CompanyId == companyId && x.Code == key, ct);
        if (v is null) return Error.Validation($"There is no voucher {key}.");
        if (v.Status != VoucherStatus.Active) return Error.Conflict($"Voucher {v.Code} is {v.Status.ToString().ToLowerInvariant()}.");
        if (v.ExpiresOn is { } exp && exp < _loyalty.Today) return Error.Conflict($"Voucher {v.Code} expired on {exp:d MMM yyyy}.");
        amount = CrmMath.R2(amount);
        if (amount <= 0) return Error.Validation("Enter the amount to take from the voucher.");
        if (amount > v.Balance) return Error.Conflict($"Voucher {v.Code} has GH₵{v.Balance:N2} left.");
        _db.VoucherUses.Add(new VoucherUse { Id = paymentId, VoucherId = v.Id, Amount = amount, Reference = LoyaltyEngine.Cut(reference, 32), At = _clock.UtcNow });
        v.Balance = CrmMath.R2(v.Balance - amount);
        if (v.Balance == 0) v.Status = VoucherStatus.Redeemed;
        await _db.SaveChangesAsync(ct);
        return v.Balance;
    }

    public async Task ReverseVoucherAsync(Guid companyId, Guid paymentId, string reason, CancellationToken ct)
    {
        var u = await _db.VoucherUses.FirstOrDefaultAsync(x => x.Id == paymentId, ct);
        if (u is null || u.ReversedAt is not null) return;
        var v = await _db.Vouchers.FirstAsync(x => x.Id == u.VoucherId, ct);
        u.ReversedAt = _clock.UtcNow;
        v.Balance = CrmMath.R2(v.Balance + u.Amount);
        if (v.Status == VoucherStatus.Redeemed) v.Status = VoucherStatus.Active;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Unused balances of vouchers past their date: gift vouchers to income, promotional ones back off the marketing cost.</summary>
    public async Task<int> ExpireVouchersAsync(Guid companyId, IJournalPoster journals, CancellationToken ct)
    {
        var today = _loyalty.Today;
        var list = await _db.Vouchers.Where(v => v.CompanyId == companyId && v.Status == VoucherStatus.Active && v.ExpiresOn != null && v.ExpiresOn < today).ToListAsync(ct);
        foreach (var v in list)
        {
            if (v.Balance > 0)
                await journals.PostAsync(new JournalPostRequest(companyId, v.BranchId, today, "Voucher", $"expire:{v.Id:N}", $"Voucher {v.Code} expired unused", new[]
                {
                    new JournalPostLine("pay.Voucher", null, v.Balance, 0, $"Voucher {v.Code} expired"),
                    new JournalPostLine(v.Kind == VoucherKind.Gift ? "revenue.breakage" : "loyalty_cost", null, 0, v.Balance, $"Voucher {v.Code} expired"),
                }, v.Code), ct);
            v.Status = VoucherStatus.Expired; v.Balance = 0;
        }
        await _db.SaveChangesAsync(ct);
        return list.Count;
    }
}
