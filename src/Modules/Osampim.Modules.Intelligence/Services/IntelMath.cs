using System.Globalization;
using System.Text.RegularExpressions;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Sales.Events;

namespace Osampim.Modules.Intelligence.Services;

public sealed record DayValue(DateOnly Date, decimal Value);
public sealed record ForecastDay(DateOnly Date, decimal Expected, decimal Low, decimal High, int Basis);
public sealed record PriceAdvice(decimal SuggestedRate, decimal ChangePercent, string Reason);
public sealed record ReorderAdvice(Guid ItemId, string Sku, string Name, string? Group, string Unit, decimal OnHand, decimal OnOrder, decimal DailyUse, decimal? DaysLeft,
    decimal SuggestedQty, decimal EstimatedCost, string Reason);
public sealed record FlagFinding(Guid UserId, string Kind, string Severity, decimal Value, decimal PeerValue, string Detail);

/// <summary>
/// Sprint 5.2 — the rules behind forecasts, pricing suggestions, purchasing suggestions and fraud flags. Everything is explainable arithmetic
/// on the hotel's own history; nothing here needs the AI service, and every suggestion is advice until a person acts on it.
/// </summary>
public static class IntelMath
{
    public static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    // ================= demand =================

    /// <summary>
    /// Each future day = the average of the same weekday over the last 8 weeks, times the recent trend (last 28 days against the 28 before,
    /// kept between −20% and +25%). The range is one standard deviation of those weekdays. Days without history fall back to the overall average.
    /// </summary>
    public static IReadOnlyList<ForecastDay> ForecastDaily(IReadOnlyList<DayValue> history, DateOnly from, int days)
    {
        var byDate = history.GroupBy(h => h.Date).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
        var last = from.AddDays(-1);
        decimal Window(int startBack, int length)
        {
            var vals = Enumerable.Range(startBack, length).Select(i => last.AddDays(-i)).Where(byDate.ContainsKey).Select(d => byDate[d]).ToList();
            return vals.Count == 0 ? 0 : vals.Average();
        }
        var recent = Window(0, 28);
        var before = Window(28, 28);
        var trend = recent > 0 && before > 0 ? Math.Clamp(recent / before, 0.8m, 1.25m) : 1m;
        var overall = byDate.Count == 0 ? 0 : byDate.Values.Average();
        var result = new List<ForecastDay>();
        for (var i = 0; i < days; i++)
        {
            var day = from.AddDays(i);
            var same = Enumerable.Range(1, 8).Select(w => day.AddDays(-7 * w)).Where(d => d <= last && byDate.ContainsKey(d)).Select(d => byDate[d]).ToList();
            var baseValue = same.Count > 0 ? same.Average() : overall;
            var sd = same.Count > 1 ? (decimal)Math.Sqrt(same.Select(v => Math.Pow((double)(v - same.Average()), 2)).Average()) : baseValue * 0.25m;
            var expected = R2(baseValue * trend);
            result.Add(new ForecastDay(day, expected, R2(Math.Max(0, expected - sd)), R2(expected + sd), same.Count));
        }
        return result;
    }

    // ================= occupancy =================

    /// <summary>
    /// Expected occupancy (%) of a night: what is already booked, plus some of the gap to what the same weekday usually reaches —
    /// all of it three weeks out or more, none of it on the night itself (late bookings are already in the books by then).
    /// </summary>
    public static decimal ForecastOccupancy(int onBooks, int rooms, IReadOnlyList<decimal> sameWeekdayPercents, int daysOut)
    {
        if (rooms <= 0) return 0;
        var otb = 100m * onBooks / rooms;
        if (sameWeekdayPercents.Count == 0 || daysOut <= 0) return Math.Clamp(R2(otb), 0, 100);
        var usual = sameWeekdayPercents.Average();
        var weight = Math.Min(daysOut, 21) / 21m;
        return Math.Clamp(R2(otb + Math.Max(0, usual - otb) * weight), 0, 100);
    }

    // ================= pricing =================

    /// <summary>
    /// Raise when the night is filling (70/80/90/95% → +5/10/15/20%), lower when it is close and still empty
    /// (within 7 days and ≤30% → −10%, within 14 days and ≤40% → −5%). Never more than <paramref name="maxChangePercent"/>; rounded to 5 (or 1 below 50).
    /// Null when the rate should stay.
    /// </summary>
    public static PriceAdvice? SuggestRate(decimal current, decimal forecastPercent, int daysOut, int maxChangePercent)
    {
        if (current <= 0 || daysOut < 0) return null;
        decimal change; string why;
        if (forecastPercent >= 95) { change = 20; why = "nearly full"; }
        else if (forecastPercent >= 90) { change = 15; why = "filling fast"; }
        else if (forecastPercent >= 80) { change = 10; why = "strong demand"; }
        else if (forecastPercent >= 70) { change = 5; why = "good demand"; }
        else if (daysOut <= 7 && forecastPercent <= 30) { change = -10; why = "close in and still quiet"; }
        else if (daysOut <= 14 && forecastPercent <= 40) { change = -5; why = "soft demand two weeks out"; }
        else return null;
        var cap = Math.Max(0, maxChangePercent);
        change = Math.Clamp(change, -cap, cap);
        if (change == 0) return null;
        var raw = current * (1 + change / 100m);
        var step = current >= 50 ? 5m : 1m;
        var rounded = Math.Round(raw / step, MidpointRounding.AwayFromZero) * step;
        if (rounded == current || rounded <= 0) return null;
        return new PriceAdvice(rounded, R2((rounded - current) / current * 100m), $"{forecastPercent:0}% expected ({why})");
    }

    /// <summary>
    /// The rate a night should have, worked out from its usual rate: null when the current rate is already right.
    /// When demand is back to normal after a suggestion was applied, the advice is to return to the usual rate.
    /// </summary>
    public static PriceAdvice? TargetRate(decimal usual, decimal current, decimal forecastPercent, int daysOut, int maxChangePercent)
    {
        if (usual <= 0 || current <= 0) return null;
        var advice = SuggestRate(usual, forecastPercent, daysOut, maxChangePercent);
        if (advice is null)
            return current == usual ? null
                : new PriceAdvice(usual, R2((usual - current) / current * 100m), $"{forecastPercent:0}% expected (back to normal; return to the usual rate)");
        return advice.SuggestedRate == current ? null : advice with { ChangePercent = R2((advice.SuggestedRate - current) / current * 100m) };
    }

    // ================= purchasing =================

    /// <summary>
    /// Order when what is on hand and on order will not last the delivery time (or is below the reorder level): enough to reach the maximum level,
    /// or to cover <paramref name="coverDays"/> days of use after delivery. Items with no use and no reorder level are left alone.
    /// </summary>
    public static ReorderAdvice? Reorder(StockOutlookItem i, int leadDays = 3, int coverDays = 14)
    {
        var daily = i.WindowDays > 0 ? i.UsedInWindow / i.WindowDays : 0;
        var available = i.OnHand + i.OnOrder;
        var trigger = Math.Max(i.ReorderLevel, daily * leadDays);
        if (trigger <= 0 || available > trigger) return null;
        var target = i.MaxLevel > 0 ? Math.Max(i.MaxLevel, daily * leadDays) : daily * (leadDays + coverDays);
        if (target <= 0) target = i.ReorderLevel * 2;
        var qty = Math.Ceiling(Math.Max(0, target - available));
        if (qty <= 0) return null;
        decimal? daysLeft = daily > 0 ? R2(Math.Max(0, i.OnHand) / daily) : null;
        var reason = daily > 0
            ? $"Uses about {daily:0.##} {i.BaseUnit} a day; {(daysLeft is { } d ? $"{d:0.#} days left" : "none left")}{(i.OnOrder > 0 ? $", {i.OnOrder:0.##} on order" : "")}."
            : $"Below its reorder level of {i.ReorderLevel:0.##} {i.BaseUnit}.";
        return new ReorderAdvice(i.ItemId, i.Sku, i.Name, i.Group, i.BaseUnit, i.OnHand, i.OnOrder, R2(daily), daysLeft, qty, R2(qty * i.LastCost), reason);
    }

    // ================= fraud flags =================

    private static decimal Median(IReadOnlyList<decimal> v)
    {
        if (v.Count == 0) return 0;
        var s = v.OrderBy(x => x).ToList();
        return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    /// <summary>
    /// Unusual till activity for one day, each person compared with colleagues who closed at least 5 bills that day:
    /// voids, discounts and comps well above the others, repeated refunds, a short till, and mobile money recorded by hand.
    /// With fewer than two colleagues to compare with, only the fixed limits apply.
    /// </summary>
    public static IReadOnlyList<FlagFinding> Flags(IReadOnlyList<StaffActivity> rows)
    {
        var found = new List<FlagFinding>();
        decimal VoidRate(StaffActivity a) => a.Sales + a.VoidValue <= 0 ? 0 : a.VoidValue / (a.Sales + a.VoidValue) * 100;
        decimal DiscountRate(StaffActivity a) => a.Sales + a.Discounts <= 0 ? 0 : a.Discounts / (a.Sales + a.Discounts) * 100;
        foreach (var a in rows)
        {
            var peers = rows.Where(p => p.UserId != a.UserId && p.Bills >= 5).ToList();
            var compare = peers.Count >= 2;

            var vr = VoidRate(a);
            var peerVr = Median(peers.Select(VoidRate).ToList());
            if (a.VoidValue >= 100 && vr >= 10 && (!compare || vr > 2 * peerVr) && (compare || vr >= 15))
                found.Add(new FlagFinding(a.UserId, "Voids", vr >= 25 ? "High" : "Warning", R2(vr), R2(peerVr),
                    $"{a.Voids} voided for {a.VoidValue:N2}: {vr:0.#}% of their sales{(compare ? $" (colleagues {peerVr:0.#}%)" : "")}."));

            var dr = DiscountRate(a);
            var peerDr = Median(peers.Select(DiscountRate).ToList());
            if (a.Discounts >= 100 && dr >= 15 && (!compare || dr > 2 * peerDr))
                found.Add(new FlagFinding(a.UserId, "Discounts", dr >= 30 ? "High" : "Warning", R2(dr), R2(peerDr),
                    $"Discounts of {a.Discounts:N2}: {dr:0.#}% of their sales{(compare ? $" (colleagues {peerDr:0.#}%)" : "")}."));

            var peerComp = Median(peers.Select(p => p.CompValue).ToList());
            if (a.CompValue >= 200 && (!compare || a.CompValue > 3 * Math.Max(peerComp, 1)))
                found.Add(new FlagFinding(a.UserId, "Comps", "Info", R2(a.CompValue), R2(peerComp), $"{a.Comps} item(s) given free worth {a.CompValue:N2}."));

            if (a.Refunds >= 2 && a.RefundValue >= 100 && (a.Sales <= 0 || a.RefundValue / a.Sales >= 0.10m))
                found.Add(new FlagFinding(a.UserId, "Refunds", a.RefundValue >= 1000 ? "High" : "Warning", R2(a.RefundValue), 0,
                    $"{a.Refunds} refunds for {a.RefundValue:N2}."));

            if (a.WorstShortage <= -50)
                found.Add(new FlagFinding(a.UserId, "CashShort", a.WorstShortage <= -200 ? "High" : "Warning", R2(-a.WorstShortage), 0,
                    $"Till counted {-a.WorstShortage:N2} short."));

            if (a.ManualMoMo >= 3 && a.ManualMoMoValue >= 200)
                found.Add(new FlagFinding(a.UserId, "ManualMoMo", "Info", R2(a.ManualMoMoValue), 0,
                    $"{a.ManualMoMo} mobile money payments ({a.ManualMoMoValue:N2}) recorded by hand, not confirmed through the prompt."));
        }
        return found;
    }

    public static string FlagLabel(string kind) => kind switch
    {
        "Voids" => "Voids above colleagues", "Discounts" => "Discounts above colleagues", "Comps" => "Many free items", "Refunds" => "Repeated refunds",
        "CashShort" => "Till short", "ManualMoMo" => "Mobile money recorded by hand", _ => kind
    };

    // ================= the assistant's questions (built-in) =================

    public sealed record Period(DateOnly From, DateOnly To, string Label);

    /// <summary>The period a question is about; yesterday when it names none. Weeks start on Monday.</summary>
    public static Period ParsePeriod(string question, DateOnly today)
    {
        var q = question.ToLowerInvariant();
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var month = new DateOnly(today.Year, today.Month, 1);
        if (q.Contains("last week")) return new(monday.AddDays(-7), monday.AddDays(-1), "last week");
        if (q.Contains("this week") || q.Contains("so far this week")) return new(monday, today, "this week so far");
        if (q.Contains("last month")) return new(month.AddMonths(-1), month.AddDays(-1), "last month");
        if (q.Contains("this month")) return new(month, today, "this month so far");
        if (Regex.Match(q, @"last (\d{1,2}) days") is { Success: true } m && int.TryParse(m.Groups[1].Value, out var n) && n is >= 1 and <= 92)
            return new(today.AddDays(-n), today.AddDays(-1), $"the last {n} days");
        if (q.Contains("today")) return new(today, today, "today so far");
        if (q.Contains("week")) return new(today.AddDays(-7), today.AddDays(-1), "the last 7 days");
        if (q.Contains("month")) return new(today.AddDays(-30), today.AddDays(-1), "the last 30 days");
        return new(today.AddDays(-1), today.AddDays(-1), "yesterday");
    }

    /// <summary>What a question is about: sales, rooms, events, memberships, refunds, voids, cash, staff, outlets (by name), or everything.</summary>
    public static IReadOnlySet<string> ParseTopics(string question, IEnumerable<string> outletNames)
    {
        var q = question.ToLowerInvariant();
        var t = new HashSet<string>();
        if (Regex.IsMatch(q, @"\b(sale|sales|sold|takings|revenue|income|bill|bills|bar|restaurant|kitchen|food|drink|drinks)\b")) t.Add("sales");
        if (Regex.IsMatch(q, @"\b(room|rooms|occupancy|occupied|adr|revpar|guests? in house|booking|bookings)\b")) t.Add("rooms");
        if (Regex.IsMatch(q, @"\b(event|events|wedding|conference|banquet)\b")) t.Add("events");
        if (Regex.IsMatch(q, @"\b(member|members|membership|memberships|gym|spa|pool)\b")) t.Add("memberships");
        if (Regex.IsMatch(q, @"\b(refund|refunds|refunded)\b")) t.Add("refunds");
        if (Regex.IsMatch(q, @"\b(void|voids|voided|cancelled bills?)\b")) t.Add("voids");
        if (Regex.IsMatch(q, @"\b(cash|till|tills|short|variance|drawer)\b")) t.Add("cash");
        if (Regex.IsMatch(q, @"\b(staff|attendance|late|on duty)\b")) t.Add("staff");
        foreach (var o in outletNames)
            if (o.Length >= 3 && q.Contains(o.ToLowerInvariant())) t.Add("outlet:" + o);
        if (q.Contains("bar") || q.Contains("restaurant")) t.Add("outlets");
        if (t.Count == 0) t.Add("all");
        return t;
    }

    // ================= reading invoices (text) =================

    public sealed record InvoiceLine(string Description, decimal Qty, decimal UnitPrice, decimal Amount, decimal TaxAmount);
    public sealed record InvoiceDraft(string? SupplierName, string? SupplierTin, string? InvoiceNumber, DateOnly? InvoiceDate, DateOnly? DueDate, string? Currency,
        IReadOnlyList<InvoiceLine> Lines, decimal? Subtotal, decimal? Tax, decimal? Total, string? Notes);

    private static decimal? Money(string s) => decimal.TryParse(s.Replace(",", "").Replace("GH₵", "").Replace("GHS", "").Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;

    public static DateOnly? ParseDate(string s)
    {
        s = s.Trim().TrimEnd('.', ',');
        string[] formats = { "d/M/yyyy", "dd/MM/yyyy", "d-M-yyyy", "dd-MM-yyyy", "d.M.yyyy", "yyyy-MM-dd", "d MMM yyyy", "d MMMM yyyy", "MMM d, yyyy", "MMMM d, yyyy", "d-MMM-yyyy", "dd-MMM-yy", "d/M/yy" };
        return DateOnly.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d) ? d : null;
    }

    private const string DatePattern = @"(\d{4}-\d{2}-\d{2}|\d{1,2}[/.\-]\d{1,2}[/.\-]\d{2,4}|\d{1,2}[ \-][A-Za-z]{3,9}[ \-,]+\d{2,4}|[A-Za-z]{3,9} \d{1,2}, \d{4})";

    /// <summary>
    /// Best-effort reading of an invoice's own text (a PDF made by a computer, not a photo): supplier (first line), invoice number, dates,
    /// lines that read "description qty price amount", VAT and total. Anything not found stays empty for the person to fill in.
    /// </summary>
    public static InvoiceDraft ParseInvoiceText(string text)
    {
        var rows = text.Split('\n').Select(l => Regex.Replace(l, @"[ \t]+", " ").Trim()).Where(l => l.Length > 0).ToList();
        var all = string.Join("\n", rows);
        string? supplier = rows.FirstOrDefault(r => Regex.IsMatch(r, "[A-Za-z]{3}") && !Regex.IsMatch(r, @"^(tax )?invoice\b", RegexOptions.IgnoreCase));
        // "Invoice No: X", "Inv # X", "Invoice number X" or "Invoice: X" — on one line, never the word after "Tax invoice".
        var number = Regex.Match(all, @"\b(?:invoice|inv)\.?[ \t]*(?:no\.?|number|#)[ \t]*[:#.]?[ \t]*([A-Z0-9][A-Z0-9\-/]{2,30})", RegexOptions.IgnoreCase) is { Success: true } n ? n.Groups[1].Value
            : Regex.Match(all, @"\b(?:invoice|inv)[ \t]*:[ \t]*([A-Z0-9][A-Z0-9\-/]{2,30})", RegexOptions.IgnoreCase) is { Success: true } n2 ? n2.Groups[1].Value : null;
        if (number is not null && Regex.IsMatch(number, "^(date|no|number|invoice)$", RegexOptions.IgnoreCase)) number = null;
        var tin = Regex.Match(all, @"\bTIN\s*[:#]?\s*([A-Z0-9]{8,15})", RegexOptions.IgnoreCase) is { Success: true } t ? t.Groups[1].Value : null;
        DateOnly? Labelled(string label) => Regex.Match(all, label + @"[^\n\d]{0,12}" + DatePattern, RegexOptions.IgnoreCase) is { Success: true } m ? ParseDate(m.Groups[1].Value) : null;
        var date = Labelled(@"(?:invoice\s+)?date") ?? (Regex.Match(all, DatePattern) is { Success: true } any ? ParseDate(any.Groups[1].Value) : null);
        var due = Labelled(@"due(?:\s+date)?");
        var lines = new List<InvoiceLine>();
        foreach (var r in rows)
        {
            var m = Regex.Match(r, @"^(.{3,}?)\s+(\d+(?:\.\d+)?)\s+([\d,]+\.\d{2})\s+([\d,]+\.\d{2})$");
            if (!m.Success || Regex.IsMatch(m.Groups[1].Value, @"\b(total|subtotal|vat|tax|levy|balance)\b", RegexOptions.IgnoreCase)) continue;
            var qty = decimal.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            var price = Money(m.Groups[3].Value) ?? 0; var amount = Money(m.Groups[4].Value) ?? 0;
            if (qty <= 0 || Math.Abs(qty * price - amount) > Math.Max(0.05m, amount * 0.01m)) continue;
            lines.Add(new InvoiceLine(m.Groups[1].Value.Trim(), qty, price, amount, 0));
        }
        decimal? Last(string label) => Regex.Matches(all, label + @"[^\n\d]{0,30}([\d,]+\.\d{2})", RegexOptions.IgnoreCase).LastOrDefault() is { } m ? Money(m.Groups[1].Value) : null;
        var total = Last(@"(?:grand\s+|invoice\s+)?total(?:\s+due|\s+amount|\s+payable)?");
        var subtotal = Last(@"sub[\s\-]?total");
        var tax = Regex.Matches(all, @"\b(?:vat|nhil|getfund|covid[\- ]?19 levy|tax)\b[^\n\d]{0,30}([\d,]+\.\d{2})", RegexOptions.IgnoreCase)
            .Select(x => Money(x.Groups[1].Value) ?? 0).Where(v => v > 0).ToList();
        decimal? taxTotal = tax.Count > 0 ? tax.Sum() : (total is { } tt && subtotal is { } st && tt > st ? tt - st : null);
        if (total is null && lines.Count > 0) total = lines.Sum(l => l.Amount) + (taxTotal ?? 0);
        return new InvoiceDraft(supplier, tin, number, date, due, Regex.IsMatch(all, @"GH₵|GHS|cedi", RegexOptions.IgnoreCase) ? "GHS" : null, lines, subtotal,
            taxTotal is { } x ? R2(x) : null, total, null);
    }
}
