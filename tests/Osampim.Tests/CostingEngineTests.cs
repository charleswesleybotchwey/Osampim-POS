using FluentAssertions;
using Osampim.Modules.Inventory.Domain;
using Osampim.Modules.Inventory.Services;

namespace Osampim.Tests;

public class CostingEngineTests
{
    [Fact]
    public void Weighted_average_blends_receipts()
    {
        // 10 @ 5.00 then 30 @ 6.00 → (50 + 180) / 40 = 5.75
        CostingEngine.NewAverage(10m, 5m, 30m, 6m).Should().Be(5.75m);
    }

    [Fact]
    public void Receipt_into_empty_or_negative_stock_takes_the_new_cost()
    {
        CostingEngine.NewAverage(0m, 5m, 10m, 7m).Should().Be(7m);
        CostingEngine.NewAverage(-3m, 5m, 10m, 7m).Should().Be(7m);
    }

    [Fact]
    public void Fifo_consumes_oldest_layers_at_their_own_cost()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        var takes = CostingEngine.Consume(new[] { new LayerState(a, 10m, 5m), new LayerState(b, 30m, 6m) }, 15m, CostingMethod.Fifo, 5.75m);
        takes.Should().HaveCount(2);
        takes[0].Should().Be(new LayerTake(a, 10m, 5m));
        takes[1].Should().Be(new LayerTake(b, 5m, 6m));
        takes.Sum(t => t.Qty * t.UnitCost).Should().Be(80m);
    }

    [Fact]
    public void Average_consumes_layers_for_batches_but_costs_at_average()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        var takes = CostingEngine.Consume(new[] { new LayerState(a, 10m, 5m), new LayerState(b, 30m, 6m) }, 15m, CostingMethod.Average, 5.75m);
        takes.Sum(t => t.Qty * t.UnitCost).Should().Be(86.25m);
        takes[0].LayerId.Should().Be(a);
    }

    [Fact]
    public void Shortfall_becomes_a_layerless_slice()
    {
        var a = Guid.NewGuid();
        var takes = CostingEngine.Consume(new[] { new LayerState(a, 2m, 4m) }, 5m, CostingMethod.Fifo, 4.5m);
        takes.Should().HaveCount(2);
        takes[1].LayerId.Should().BeNull();
        takes[1].Qty.Should().Be(3m);
        takes[1].UnitCost.Should().Be(4m);
    }
}
