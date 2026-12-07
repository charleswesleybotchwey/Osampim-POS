namespace Osampim.Modules.Organisation.Contracts;

/// <summary>A tax/levy component as other modules see it. Mode: "Flat" or "Cascading".</summary>
public sealed record TaxComponentInfo(string Code, string Name, decimal Rate, string Mode, int ApplyOrder, bool IncludedInPrice);

public sealed record TaxLine(string Code, string Name, decimal Rate, decimal Amount);

public sealed record TaxBreakdown(decimal Net, decimal Gross, IReadOnlyList<TaxLine> Lines)
{
    public decimal TotalTax => Lines.Sum(l => l.Amount);
}

public interface ITaxDirectory
{
    Task<IReadOnlyList<TaxComponentInfo>> GetActiveAsync(Guid companyId, CancellationToken ct);
}

public interface ISettingsReader
{
    /// <summary>Branch value if set, else global value, else null.</summary>
    Task<string?> GetAsync(Guid? branchId, string key, CancellationToken ct);
    Task<IReadOnlyDictionary<string, string>> GetAllAsync(Guid? branchId, CancellationToken ct);
}

public interface INumberSequences
{
    /// <summary>Next formatted document number for a branch and kind (e.g. "ORD" → ORD-000123). Transaction-safe.</summary>
    Task<string> NextAsync(Guid branchId, string kind, string prefix, CancellationToken ct);
}

/// <summary>
/// Computes tax lines for an amount. Supports flat (every component on the same base) and cascading
/// (each component on base + previously applied components) modes, and prices that are tax-inclusive.
/// Pure and deterministic; the web app mirrors it (apps/web/src/lib/money.ts) for offline receipts.
/// </summary>
public static class TaxCalculator
{
    public static TaxBreakdown Compute(decimal amount, IReadOnlyList<TaxComponentInfo> components, bool amountIncludesTax)
    {
        var active = components.OrderBy(c => c.ApplyOrder).ThenBy(c => c.Code).ToList();
        if (active.Count == 0 || amount == 0m) return new TaxBreakdown(amount, amount, Array.Empty<TaxLine>());

        decimal m = 1m;
        var flatSum = active.Where(c => c.Mode == "Flat").Sum(c => c.Rate);
        foreach (var c in active)
            if (c.Mode == "Cascading") m *= (1m + c.Rate);
        m *= (1m + flatSum);

        var net = amountIncludesTax ? amount / m : amount;
        var lines = new List<TaxLine>();
        decimal running = net;
        foreach (var c in active.Where(c => c.Mode == "Cascading"))
        {
            var tax = running * c.Rate;
            lines.Add(new TaxLine(c.Code, c.Name, c.Rate, Round(tax)));
            running += tax;
        }
        foreach (var c in active.Where(c => c.Mode == "Flat"))
            lines.Add(new TaxLine(c.Code, c.Name, c.Rate, Round(running * c.Rate)));

        var gross = amountIncludesTax ? amount : Round(net + lines.Sum(l => l.Amount));
        return new TaxBreakdown(Round(net), gross, lines);
    }

    private static decimal Round(decimal v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);
}
