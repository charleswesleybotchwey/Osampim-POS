using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.Catalogue.Domain;

namespace Osampim.Modules.Catalogue.Services;

/// <summary>
/// Picks the applicable price: outlet-specific beats general; the requested level beats Regular (falls back to Regular);
/// date and time windows must match. Deterministic so the client can mirror it for display.
/// </summary>
public static class PriceResolver
{
    public static (decimal amount, PriceLevel levelUsed)? Resolve(IEnumerable<Price> prices, Guid outletId, PriceLevel level, DateTimeOffset at)
    {
        var date = DateOnly.FromDateTime(at.DateTime);
        var time = TimeOnly.FromDateTime(at.DateTime);
        var candidates = prices.Where(p =>
                (p.OutletId == null || p.OutletId == outletId) &&
                (p.ValidFrom == null || p.ValidFrom <= date) &&
                (p.ValidTo == null || p.ValidTo >= date) &&
                InWindow(p, time))
            .ToList();
        if (candidates.Count == 0) return null;

        foreach (var lvl in level == PriceLevel.Regular ? new[] { PriceLevel.Regular } : new[] { level, PriceLevel.Regular })
        {
            var best = candidates.Where(p => p.Level == lvl)
                .OrderByDescending(p => p.OutletId != null)          // outlet-specific first
                .ThenByDescending(p => p.FromTime != null)            // time-boxed (happy hour) first
                .ThenByDescending(p => p.ValidFrom ?? DateOnly.MinValue)
                .FirstOrDefault();
            if (best is not null) return (best.Amount, lvl);
        }
        return null;
    }

    private static bool InWindow(Price p, TimeOnly now)
    {
        if (p.FromTime is null || p.ToTime is null) return true;
        return p.FromTime <= p.ToTime ? now >= p.FromTime && now <= p.ToTime : now >= p.FromTime || now <= p.ToTime; // crosses midnight
    }
}
