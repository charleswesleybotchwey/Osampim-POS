using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Persistence;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Sales;

/// <summary>Sample floor plans for the restaurant and bar (Seed:SampleTables=true). Never runs when a plan exists.</summary>
public sealed class SalesSeeder : IModuleSeeder
{
    public int Order => 55;

    public async Task SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        var config = services.GetRequiredService<IConfiguration>();
        if (!config.GetValue("Seed:SampleTables", false)) return;
        var db = services.GetRequiredService<SalesDbContext>();
        if (await db.DiningAreas.IgnoreQueryFilters().AnyAsync(ct)) return;
        var directory = services.GetRequiredService<IBranchDirectory>();
        var branch = await directory.GetDefaultAsync(ct);
        if (branch is null) return;
        foreach (var outlet in (await directory.ListOutletsAsync(branch.BranchId, ct)).Where(o => o.IsActive && o.Type is "Restaurant" or "Bar"))
        {
            var bar = outlet.Type == "Bar";
            var hall = new DiningArea { CompanyId = branch.CompanyId, BranchId = branch.BranchId, OutletId = outlet.OutletId, Name = bar ? "Bar floor" : "Main hall", SortOrder = 1 };
            var terrace = new DiningArea { CompanyId = branch.CompanyId, BranchId = branch.BranchId, OutletId = outlet.OutletId, Name = bar ? "Poolside" : "Terrace", SortOrder = 2 };
            db.DiningAreas.AddRange(hall, terrace);
            var prefix = bar ? "B" : "T";
            for (var i = 0; i < 8; i++)
                db.DiningTables.Add(new DiningTable
                {
                    CompanyId = branch.CompanyId, BranchId = branch.BranchId, OutletId = outlet.OutletId, AreaId = hall.Id, Name = $"{prefix}{i + 1}",
                    Seats = i < 4 ? 4 : 2, Shape = i % 3 == 0 ? TableShape.Round : TableShape.Square, X = 60 + (i % 4) * 220, Y = 80 + (i / 4) * 240, Width = 100, Height = 100
                });
            for (var i = 0; i < 4; i++)
                db.DiningTables.Add(new DiningTable
                {
                    CompanyId = branch.CompanyId, BranchId = branch.BranchId, OutletId = outlet.OutletId, AreaId = terrace.Id, Name = $"{prefix}{i + 9}",
                    Seats = 6, Shape = TableShape.Rectangle, X = 60 + i * 230, Y = 200, Width = 180, Height = 90
                });
        }
        await db.SaveChangesAsync(ct);
    }
}
