using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Accounting.Domain;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Sales.Events;

namespace Osampim.Modules.Accounting.Services;

/// <summary>Pure accounting rules (unit tested): balancing, allocation, tax splits, ageing, bank matching, locked periods, and the automatic journals.</summary>
public static class AccountingMath
{
    public static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// One tax account's month. A tax owed grows with credits and is cleared by debits (paid over, or reversed sales);
    /// an input tax to claim grows with debits and is cleared by credits.
    /// </summary>
    public static Osampim.Modules.Accounting.Dtos.TaxReturnLine TaxLine(Guid id, string code, string name, bool input, IEnumerable<Osampim.Modules.Accounting.Dtos.TaxMovement> lines)
    {
        var mine = lines.Where(l => l.AccountId == id).ToList();
        decimal Up(Osampim.Modules.Accounting.Dtos.TaxMovement l) => input ? l.Debit : l.Credit;
        decimal Down(Osampim.Modules.Accounting.Dtos.TaxMovement l) => input ? l.Credit : l.Debit;
        var opening = R2(mine.Where(l => !l.InMonth).Sum(l => Up(l) - Down(l)));
        var charged = R2(mine.Where(l => l.InMonth).Sum(Up));
        var cleared = R2(mine.Where(l => l.InMonth).Sum(Down));
        return new(id, code, name, input, opening, charged, cleared, R2(opening + charged - cleared));
    }

    public static bool IsBalanced(IEnumerable<(decimal Debit, decimal Credit)> lines)
    {
        var l = lines.ToList();
        return l.Count >= 2 && l.All(x => x.Debit >= 0 && x.Credit >= 0 && (x.Debit == 0) != (x.Credit == 0)) && R2(l.Sum(x => x.Debit)) == R2(l.Sum(x => x.Credit));
    }

    /// <summary>Debit-normal accounts (assets, expenses) grow with debits; the others with credits.</summary>
    public static decimal Balance(AccountType type, decimal debit, decimal credit) => type is AccountType.Asset or AccountType.Expense ? debit - credit : credit - debit;

    /// <summary>Shares an amount in proportion to weights; rounding goes to the largest share so the parts add up exactly.</summary>
    public static decimal[] Allocate(decimal amount, IReadOnlyList<decimal> weights)
    {
        var parts = new decimal[weights.Count];
        if (weights.Count == 0) return parts;
        var total = weights.Sum();
        if (total == 0) { parts[0] = amount; return parts; }
        for (var i = 0; i < weights.Count; i++) parts[i] = R2(amount * weights[i] / total);
        var diff = R2(amount - parts.Sum());
        if (diff != 0) { var big = Array.IndexOf(weights.ToArray(), weights.Max()); parts[big] += diff; }
        return parts;
    }

    /// <summary>A tax total split over the active components by rate (for folio postings, which keep one tax figure).</summary>
    public static IReadOnlyList<(string Code, decimal Amount)> SplitTax(decimal tax, IReadOnlyList<(string Code, decimal Rate)> components)
    {
        if (tax == 0) return Array.Empty<(string, decimal)>();
        if (components.Count == 0) return new[] { ("default", tax) };
        var parts = Allocate(tax, components.Select(c => c.Rate).ToList());
        return components.Select((c, i) => (c.Code, parts[i])).Where(x => x.Item2 != 0).ToList();
    }

    public static string AgeBucket(DateOnly due, DateOnly asOf)
    {
        var days = asOf.DayNumber - due.DayNumber;
        return days <= 0 ? "Current" : days <= 30 ? "1–30" : days <= 60 ? "31–60" : days <= 90 ? "61–90" : "90+";
    }
    public static readonly string[] Buckets = { "Current", "1–30", "31–60", "61–90", "90+" };

    /// <summary>The date a journal lands on: its own unless that month is locked, then the first day of the next open month.</summary>
    public static DateOnly EffectiveDate(DateOnly date, ISet<(int Year, int Month)> locked)
    {
        var d = date;
        for (var i = 0; i < 240 && locked.Contains((d.Year, d.Month)); i++) d = new DateOnly(d.Year, d.Month, 1).AddMonths(1);
        return d;
    }

    public sealed record BankItem(Guid Id, DateOnly Date, decimal Amount);

    /// <summary>Pairs statement lines with book lines of the same amount within a few days (closest date first); each line once.</summary>
    public static IReadOnlyList<(Guid StatementId, Guid BookId)> AutoMatch(IReadOnlyList<BankItem> statement, IReadOnlyList<BankItem> book, int days = 3)
    {
        var used = new HashSet<Guid>();
        var pairs = new List<(Guid, Guid)>();
        foreach (var s in statement.OrderBy(s => s.Date))
        {
            var candidates = book.Where(b => !used.Contains(b.Id) && b.Amount == s.Amount && Math.Abs(b.Date.DayNumber - s.Date.DayNumber) <= days)
                .OrderBy(b => Math.Abs(b.Date.DayNumber - s.Date.DayNumber)).ToList();
            if (candidates.Count == 0) continue;
            // Two book lines equally close with the same amount: leave it for a person.
            if (candidates.Count > 1 && Math.Abs(candidates[0].Date.DayNumber - s.Date.DayNumber) == Math.Abs(candidates[1].Date.DayNumber - s.Date.DayNumber)) continue;
            used.Add(candidates[0].Id); pairs.Add((s.Id, candidates[0].Id));
        }
        return pairs;
    }

    // ================= automatic journals (lines by mapping key) =================

    private sealed class Builder
    {
        public readonly List<JournalPostLine> Lines = new();
        /// <summary>Signed: + debit, − credit.</summary>
        public void Add(string key, decimal amount, string? description = null, Guid? outlet = null, string? partyType = null, Guid? partyId = null, string? partyName = null)
        {
            amount = R2(amount);
            if (amount == 0) return;
            Lines.Add(new JournalPostLine(key, null, amount > 0 ? amount : 0, amount < 0 ? -amount : 0, description, outlet, partyType, partyId, partyName));
        }
        /// <summary>Puts any rounding left over on the rounding account.</summary>
        public IReadOnlyList<JournalPostLine> Done()
        {
            var diff = R2(Lines.Sum(l => l.Debit) - Lines.Sum(l => l.Credit));
            if (diff != 0) Add("rounding", -diff, "Rounding");
            return Lines;
        }
    }

    /// <summary>
    /// A closed bill: debit each tender (with its tip), credit tips payable, service charge, each tax and the revenue split by category.
    /// </summary>
    public static IReadOnlyList<JournalPostLine> Sale(SaleLedgerData s)
    {
        var b = new Builder();
        foreach (var p in s.Payments.GroupBy(p => p.Method))
            b.Add($"pay.{p.Key}", p.Sum(x => x.Amount + x.Tip), p.Key is "MobileMoney" or "Gateway" ? string.Join(", ", p.Select(x => x.Provider).Where(x => x != null).Distinct()) : null, s.OutletId);
        var tips = s.Payments.Sum(p => p.Tip);
        b.Add("tips", -tips, "Tips", s.OutletId);
        b.Add("service_charge", -s.ServiceCharge, "Service charge", s.OutletId);
        foreach (var t in s.Taxes) b.Add($"tax.{t.Code}", -t.Amount, t.Name, s.OutletId);
        var net = s.Total - s.TaxTotal - s.ServiceCharge;
        var rev = s.Revenue.Where(r => r.Gross != 0).ToList();
        if (rev.Count == 0) b.Add("revenue.sales", -net, null, s.OutletId);
        else
        {
            var parts = Allocate(R2(net), rev.Select(r => Math.Abs(r.Gross)).ToList());
            for (var i = 0; i < rev.Count; i++) b.Add(rev[i].CategoryId is { } c ? $"revenue.category.{c}" : "revenue.sales", -parts[i], null, s.OutletId);
        }
        return b.Done();
    }

    /// <summary>A refund: the bill's revenue, service and taxes taken back in proportion, money out of the refund method.</summary>
    public static IReadOnlyList<JournalPostLine> Refund(RefundLedgerData r)
    {
        var b = new Builder();
        var share = r.OrderTotal == 0 ? 0m : r.Amount / r.OrderTotal;
        b.Add($"pay.{r.Method}", -r.Amount, $"Refund {r.Number}", r.OutletId);
        b.Add("service_charge", r.OrderServiceCharge * share, "Service charge", r.OutletId);
        foreach (var t in r.Taxes) b.Add($"tax.{t.Code}", t.Amount * share, t.Name, r.OutletId);
        var net = R2(r.Amount - R2(r.OrderServiceCharge * share) - r.Taxes.Sum(t => R2(t.Amount * share)));
        var rev = r.Revenue.Where(x => x.Gross != 0).ToList();
        if (rev.Count == 0) b.Add("revenue.sales", net, null, r.OutletId);
        else
        {
            var parts = Allocate(net, rev.Select(x => Math.Abs(x.Gross)).ToList());
            for (var i = 0; i < rev.Count; i++) b.Add(rev[i].CategoryId is { } c ? $"revenue.category.{c}" : "revenue.sales", parts[i], null, r.OutletId);
        }
        return b.Done();
    }

    /// <summary>Drawer counted more (or less) than expected: cash against over/short.</summary>
    public static IReadOnlyList<JournalPostLine> CashVariance(decimal variance, Guid outletId, string number)
    {
        var b = new Builder();
        b.Add("pay.Cash", variance, $"Drawer {number} variance", outletId);
        b.Add("cash_over_short", -variance, $"Drawer {number} variance", outletId);
        return b.Done();
    }

    /// <summary>Where each kind of stock movement goes on the other side of the inventory account.</summary>
    public static string? StockCounterKey(string kind) => kind switch
    {
        "Opening" => "opening_equity",
        "Receipt" or "PurchaseReturn" => "grni",
        "Sale" or "SaleReturn" => "cogs",
        "Issue" => "stock_issues",
        "Wastage" or "Damage" or "Expiry" or "Breakage" => "stock_loss",
        "Adjustment" or "CountVariance" => "stock_variance",
        "BranchOut" or "BranchIn" => "stock_in_transit",   // between branches: out of one branch's stock into transit, then into the other's
        _ => null   // transfers stay inside the one inventory account
    };

    public static IReadOnlyList<JournalPostLine> Stock(IReadOnlyList<StockValueByKindLite> values)
    {
        var b = new Builder();
        foreach (var v in values)
        {
            if (StockCounterKey(v.Kind) is not { } counter) continue;
            b.Add("inventory", v.Value, $"Stock {v.Kind.ToLowerInvariant()}");
            b.Add(counter, -v.Value, $"Stock {v.Kind.ToLowerInvariant()}");
        }
        return b.Done();
    }

    public sealed record StockValueByKindLite(string Kind, decimal Value);

    /// <summary>
    /// A night-audited business date: everything on folios goes through the guest ledger; room and extra revenue, taxes, allowances, payments,
    /// deposits and company billing to their own accounts; deposits and company payments received since the last audit too.
    /// </summary>
    public static IReadOnlyList<JournalPostLine> FrontOffice(IReadOnlyList<FrontOfficeLedgerRow> rows, IReadOnlyList<(string Code, decimal Rate)> taxes)
    {
        var b = new Builder();
        void Taxes(decimal tax, string what) { foreach (var (code, amt) in SplitTax(tax, taxes)) b.Add(code == "default" ? "tax.default" : $"tax.{code}", -amt, $"Tax on {what}"); }
        foreach (var r in rows)
        {
            switch (r.Kind)
            {
                case "Room":
                    b.Add("guest_ledger", r.Amount, "Room charges"); b.Add("revenue.rooms", -(r.Amount - r.TaxAmount), "Room revenue"); Taxes(r.TaxAmount, "rooms"); break;
                case "Extra":
                    var key = r.SourceType is { Length: > 0 } st ? $"revenue.{st}" : "revenue.folio_other";
                    b.Add("guest_ledger", r.Amount, $"{r.SourceType ?? "Guest"} charges"); b.Add(key, -(r.Amount - r.TaxAmount), r.SourceType ?? "Other guest services"); Taxes(r.TaxAmount, r.SourceType ?? "extras"); break;
                case "Fee":
                    b.Add("guest_ledger", r.Amount, "Fees"); b.Add("revenue.fees", -(r.Amount - r.TaxAmount), "Fees"); Taxes(r.TaxAmount, "fees"); break;
                case "Tax":
                    b.Add("guest_ledger", r.Amount, "Taxes added"); Taxes(r.Amount, "extras"); break;
                case "Adjustment":
                    b.Add("guest_ledger", r.Amount, "Allowances and corrections"); b.Add("revenue.allowances", -(r.Amount - r.TaxAmount), "Allowances"); Taxes(r.TaxAmount, "allowances"); break;
                case "Payment":
                case "Refund":
                    b.Add("guest_ledger", r.Amount, r.Kind == "Payment" ? "Folio payments" : "Folio refunds"); b.Add($"pay.{r.Method ?? "Cash"}", -r.Amount, r.Kind == "Payment" ? "Folio payments" : "Folio refunds"); break;
                case "Deposit":
                    b.Add("guest_ledger", r.Amount, "Deposits applied"); b.Add("deposits", -r.Amount, "Deposits applied"); break;
                case "CityLedger":
                    b.Add("guest_ledger", r.Amount, "Billed to companies");
                    b.Add("ar_city", -r.Amount, "Billed to company", partyType: r.CorporateAccountId is null ? null : "Corporate", partyId: r.CorporateAccountId, partyName: r.CorporateName); break;
                case "DepositReceived":
                    b.Add($"pay.{r.Method ?? "Cash"}", r.Amount, "Advance deposits"); b.Add("deposits", -r.Amount, "Advance deposits"); break;
                case "InvoicePayment":
                    b.Add($"pay.{r.Method ?? "BankTransfer"}", r.Amount, "Company payments");
                    b.Add("ar_city", -r.Amount, "Company payment", partyType: r.CorporateAccountId is null ? null : "Corporate", partyId: r.CorporateAccountId, partyName: r.CorporateName); break;
            }
        }
        return b.Done();
    }

    /// <summary>
    /// A sale or refund in a vendor's outlet is the vendor's turnover, not the hotel's: its revenue, taxes and service charge go to one line on
    /// "vendor_sales" (held for the vendor, party = vendor) until the vendor's statement takes the commission, rent and utilities out of it.
    /// </summary>
    public static IReadOnlyList<JournalPostLine> ForVendor(IReadOnlyList<JournalPostLine> lines, Osampim.Shared.Abstractions.VendorRef? vendor)
    {
        if (vendor is null) return lines;
        static bool Theirs(JournalPostLine l) => l.AccountKey is { } k && (k.StartsWith("revenue.") || k.StartsWith("tax.") || k == "service_charge");
        var net = lines.Where(Theirs).Sum(l => l.Credit - l.Debit);
        var rest = lines.Where(l => !Theirs(l)).ToList();
        if (net != 0)
            rest.Add(new JournalPostLine("vendor_sales", null, net < 0 ? -net : 0, net > 0 ? net : 0, $"Sales for {vendor.Name}", lines.FirstOrDefault()?.OutletId, "Vendor", vendor.Id, vendor.Name));
        return rest;
    }
}
