using Osampim.Modules.Inventory.Domain;

namespace Osampim.Modules.Inventory.Services;

public sealed record LayerState(Guid Id, decimal Remaining, decimal UnitCost);
public sealed record LayerTake(Guid? LayerId, decimal Qty, decimal UnitCost);

/// <summary>Pure costing rules (unit-tested).</summary>
public static class CostingEngine
{
    /// <summary>Weighted average after a receipt. When stock was zero or negative the new cost replaces the average.</summary>
    public static decimal NewAverage(decimal qtyBefore, decimal avgBefore, decimal qtyIn, decimal unitCostIn)
    {
        if (qtyIn <= 0) return avgBefore;
        if (qtyBefore <= 0) return R4(unitCostIn);
        return R4((qtyBefore * avgBefore + qtyIn * unitCostIn) / (qtyBefore + qtyIn));
    }

    /// <summary>
    /// Consumes layers in the given order (caller sorts FEFO/FIFO). FIFO costs each slice at its layer cost; Average costs
    /// every slice at the current average (layers are still consumed so batches/expiry stay right). Any quantity beyond the
    /// available layers (negative stock) is a slice without a layer at the fallback cost.
    /// </summary>
    public static IReadOnlyList<LayerTake> Consume(IReadOnlyList<LayerState> layers, decimal qty, CostingMethod method, decimal averageCost)
    {
        var takes = new List<LayerTake>();
        var left = qty;
        foreach (var l in layers)
        {
            if (left <= 0) break;
            var take = Math.Min(l.Remaining, left);
            if (take <= 0) continue;
            takes.Add(new LayerTake(l.Id, take, method == CostingMethod.Fifo ? l.UnitCost : averageCost));
            left -= take;
        }
        if (left > 0)
        {
            var fallback = method == CostingMethod.Fifo && layers.Count > 0 ? layers[^1].UnitCost : averageCost;
            takes.Add(new LayerTake(null, left, fallback));
        }
        return takes;
    }

    public static decimal R4(decimal v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);
}
