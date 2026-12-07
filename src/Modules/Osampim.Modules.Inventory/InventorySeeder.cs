using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Modules.Inventory.Domain;
using Osampim.Modules.Inventory.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Inventory;

/// <summary>Creates a stock location for every stock-holding outlet of each branch (main store = default). Idempotent.</summary>
public sealed class InventorySeeder : IModuleSeeder
{
    public int Order => 40;

    public async Task SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<InventoryDbContext>();
        var branches = services.GetRequiredService<IBranchDirectory>();
        foreach (var branch in await branches.ListAsync(ct))
        {
            if (await db.Locations.AnyAsync(l => l.BranchId == branch.BranchId, ct)) continue;
            var outlets = await branches.ListOutletsAsync(branch.BranchId, ct);
            var hasStore = false;
            foreach (var o in outlets)
            {
                var kind = o.Type switch
                {
                    "Store" => LocationKind.MainStore,
                    "Kitchen" => LocationKind.Kitchen,
                    "Bar" or "PoolBar" => LocationKind.Bar,
                    "Restaurant" or "RoomService" or "Shop" or "Spa" or "Laundry" or "Events" => LocationKind.OutletStore,
                    _ => (LocationKind?)null
                };
                if (kind is null) continue;
                var isDefault = kind == LocationKind.MainStore && !hasStore;
                hasStore |= isDefault;
                db.Locations.Add(new Location { CompanyId = branch.CompanyId, BranchId = branch.BranchId, Code = o.Code, Name = o.Name, Kind = kind.Value, OutletId = o.OutletId, IsDefault = isDefault });
            }
            if (!hasStore)
                db.Locations.Add(new Location { CompanyId = branch.CompanyId, BranchId = branch.BranchId, Code = "STORE", Name = "Main Store", Kind = LocationKind.MainStore, IsDefault = true });
            db.Locations.Add(new Location { CompanyId = branch.CompanyId, BranchId = branch.BranchId, Code = "HK", Name = "Housekeeping Store", Kind = LocationKind.Housekeeping });
        }
        await db.SaveChangesAsync(ct);
    }
}
