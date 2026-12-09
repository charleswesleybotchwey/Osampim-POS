using Osampim.Modules.Accounting.Domain;

namespace Osampim.Modules.Accounting.Services;

/// <summary>Pure rules behind the financial statements: cash-flow classification, cost-centre attribution, comparison periods, year-end closing lines.</summary>
public static class StatementsMath
{
    public enum FlowSection { Operating, Investing, Financing }

    public static bool IsCash(AccountSubType s) => s is AccountSubType.Cash or AccountSubType.Bank or AccountSubType.MobileMoney or AccountSubType.PettyCash;

    /// <summary>
    /// Direct-method heading for the cash a journal moved. Asset purchases and disposals are investing; manual journals whose other side is equity are financing
    /// and those touching fixed assets investing; everything else is operating, labelled by where the money came from or went.
    /// </summary>
    public static (FlowSection Section, string Label) Classify(string source, bool touchesEquity, bool touchesFixedAssets) => source switch
    {
        "AssetAcquisition" => (FlowSection.Investing, "Purchase of property and equipment"),
        "AssetDisposal" => (FlowSection.Investing, "Proceeds from disposal of assets"),
        "Manual" or "Reversal" when touchesEquity => (FlowSection.Financing, "Capital introduced / drawings"),
        "Manual" or "Reversal" when touchesFixedAssets => (FlowSection.Investing, "Purchase of property and equipment"),
        "Sales" or "Refund" or "CashSession" => (FlowSection.Operating, "Receipts from outlet sales (net of refunds)"),
        "FrontOffice" => (FlowSection.Operating, "Receipts from guests and corporate accounts"),
        "EventPayment" or "EventCancellation" => (FlowSection.Operating, "Receipts from events"),
        "VendorStatement" or "VendorSettlement" => (FlowSection.Operating, "Settlements with vendors and tenants"),
        "Bill" or "BillPayment" or "BillVoid" or "DebitNote" or "GRN" => (FlowSection.Operating, "Payments to suppliers"),
        "Payroll" or "PayrollPayment" or "StaffLoan" => (FlowSection.Operating, "Payments to and on behalf of staff"),
        "PettyCash" or "PettyCashTopUp" => (FlowSection.Operating, "Petty cash expenses"),
        "Fuel" or "MaintenanceCost" => (FlowSection.Operating, "Fuel, repairs and maintenance"),
        "EventExpense" => (FlowSection.Operating, "Event costs"),
        "Bank" => (FlowSection.Operating, "Bank charges and direct receipts"),
        "Voucher" => (FlowSection.Operating, "Gift vouchers sold and refunded"),
        _ => (FlowSection.Operating, "Other operating receipts and payments"),
    };

    /// <summary>The cost centre a posted line belongs to: its own, else its outlet's, else its journal source's.</summary>
    public static Guid? Attribute(Guid? lineCentre, Guid? outletId, string source, IReadOnlyDictionary<Guid, Guid> byOutlet, IReadOnlyDictionary<string, Guid> bySource)
    {
        if (lineCentre is not null) return lineCentre;
        if (outletId is { } o && byOutlet.TryGetValue(o, out var c)) return c;
        return bySource.TryGetValue(source, out var s) ? s : null;
    }

    /// <summary>The period compared against: the same length immediately before, or the same dates a year earlier.</summary>
    public static (DateOnly From, DateOnly To)? Compare(DateOnly from, DateOnly to, string? mode) => mode switch
    {
        "previous" => (from.AddDays(-(to.DayNumber - from.DayNumber + 1)), from.AddDays(-1)),
        "year" => (from.AddYears(-1), to.AddYears(-1)),
        _ => null,
    };

    /// <summary>Budget for whole months inside the period, plus a share of a part month by days.</summary>
    public static decimal BudgetFor(IEnumerable<(int Year, int Month, decimal Amount)> budget, DateOnly from, DateOnly to)
    {
        decimal total = 0;
        foreach (var (y, m, amount) in budget)
        {
            var start = new DateOnly(y, m, 1); var end = start.AddMonths(1).AddDays(-1);
            var a = start > from ? start : from; var b = end < to ? end : to;
            if (b < a) continue;
            total += amount * (b.DayNumber - a.DayNumber + 1) / (end.DayNumber - start.DayNumber + 1);
        }
        return AccountingMath.R2(total);
    }

    /// <summary>
    /// Year-end closing lines: every income and expense account's balance for the year reversed, the net to retained earnings
    /// (a profit credits it, a loss debits it).
    /// </summary>
    public static (IReadOnlyList<(Guid AccountId, decimal Debit, decimal Credit)> Lines, decimal NetProfit) Closing(IEnumerable<(Guid AccountId, decimal Debit, decimal Credit)> profitAndLoss, Guid retainedEarnings)
    {
        var lines = new List<(Guid, decimal, decimal)>();
        decimal net = 0;
        foreach (var g in profitAndLoss.GroupBy(x => x.AccountId))
        {
            var bal = AccountingMath.R2(g.Sum(x => x.Debit - x.Credit));
            if (bal == 0) continue;
            lines.Add(bal > 0 ? (g.Key, 0m, bal) : (g.Key, -bal, 0m));
            net -= bal;
        }
        net = AccountingMath.R2(net);
        if (net > 0) lines.Add((retainedEarnings, 0, net));
        else if (net < 0) lines.Add((retainedEarnings, -net, 0));
        return (lines, net);
    }
}
