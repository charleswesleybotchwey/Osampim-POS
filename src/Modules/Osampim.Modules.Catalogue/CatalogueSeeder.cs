using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.Catalogue.Domain;
using Osampim.Modules.Catalogue.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Catalogue;

/// <summary>Optional sample menu for demos/tests (Seed:SampleCatalogue=true). Never runs when products already exist.</summary>
public sealed class CatalogueSeeder : IModuleSeeder
{
    public int Order => 30;

    public async Task SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        var config = services.GetRequiredService<IConfiguration>();
        if (!config.GetValue("Seed:SampleCatalogue", false)) return;
        var db = services.GetRequiredService<CatalogueDbContext>();
        if (await db.Products.IgnoreQueryFilters().AnyAsync(ct)) return;
        var branch = await services.GetRequiredService<IBranchDirectory>().GetDefaultAsync(ct);
        if (branch is null) return;
        var companyId = branch.CompanyId;

        var sizes = new ModifierGroup { CompanyId = companyId, Name = "Size", MinSelect = 1, MaxSelect = 1, Modifiers =
        {
            new Modifier { Name = "Regular", PriceDelta = 0, SortOrder = 1 }, new Modifier { Name = "Large", PriceDelta = 5, SortOrder = 2 }
        }};
        var extras = new ModifierGroup { CompanyId = companyId, Name = "Extras", MinSelect = 0, MaxSelect = 3, Modifiers =
        {
            new Modifier { Name = "Extra chicken", PriceDelta = 15, SortOrder = 1 }, new Modifier { Name = "Extra shito", PriceDelta = 2, SortOrder = 2 }, new Modifier { Name = "Fried egg", PriceDelta = 5, SortOrder = 3 }
        }};
        db.ModifierGroups.AddRange(sizes, extras);

        var food = new Category { CompanyId = companyId, Name = "Food", Station = "kitchen", Color = "#f59e0b", SortOrder = 1 };
        var drinks = new Category { CompanyId = companyId, Name = "Soft drinks", Station = "bar", Color = "#3b82f6", SortOrder = 2 };
        var beers = new Category { CompanyId = companyId, Name = "Beers & spirits", Station = "bar", Color = "#10b981", SortOrder = 3 };
        var rooms = new Category { CompanyId = companyId, Name = "Room extras", Station = null, Color = "#8b5cf6", SortOrder = 4 };
        db.Categories.AddRange(food, drinks, beers, rooms);

        Product P(string sku, string name, Category cat, decimal price, ProductKind kind = ProductKind.Menu, bool stock = false, params ModifierGroup[] groups)
        {
            var p = new Product { CompanyId = companyId, Sku = sku, Name = name, Category = cat, Kind = kind, TrackStock = stock };
            p.Prices.Add(new Price { Product = p, Level = PriceLevel.Regular, Amount = price });
            p.Prices.Add(new Price { Product = p, Level = PriceLevel.Vip, Amount = Math.Round(price * 0.9m, 2) });
            var i = 0; foreach (var g in groups) p.ModifierGroups.Add(new ProductModifierGroup { Product = p, Group = g, SortOrder = i++ });
            return p;
        }
        db.Products.AddRange(
            P("JOLLOF", "Jollof rice with chicken", food, 65m, groups: new[] { sizes, extras }),
            P("BANKU", "Banku with tilapia", food, 85m),
            P("FRIEDRICE", "Fried rice with beef", food, 70m, groups: new[] { sizes, extras }),
            P("CLUBSAND", "Club sandwich", food, 55m),
            P("WATER500", "Mineral water 500ml", drinks, 6m, ProductKind.Retail, true),
            P("COKE330", "Coca-Cola 330ml", drinks, 10m, ProductKind.Retail, true),
            P("MALT330", "Malta Guinness 330ml", drinks, 12m, ProductKind.Retail, true),
            P("CLUB625", "Club beer 625ml", beers, 20m, ProductKind.Retail, true),
            P("STAR625", "Star beer 625ml", beers, 20m, ProductKind.Retail, true),
            P("GUIN330", "Guinness 330ml", beers, 18m, ProductKind.Retail, true),
            P("LAUNDRY", "Laundry service", rooms, 30m, ProductKind.Service),
            P("LATECHK", "Late check-out", rooms, 100m, ProductKind.Service));
        await db.SaveChangesAsync(ct);
    }
}
