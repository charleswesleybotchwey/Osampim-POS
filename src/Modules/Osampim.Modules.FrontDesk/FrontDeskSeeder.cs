using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Modules;

namespace Osampim.Modules.FrontDesk;

/// <summary>Optional sample rooms and a rack rate for demos/tests (Seed:SampleRooms=true). Never runs when room types exist.</summary>
public sealed class FrontDeskSeeder : IModuleSeeder
{
    public int Order => 50;

    public async Task SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        var config = services.GetRequiredService<IConfiguration>();
        if (!config.GetValue("Seed:SampleRooms", false)) return;
        var db = services.GetRequiredService<FrontDeskDbContext>();
        var branch = await services.GetRequiredService<IBranchDirectory>().GetDefaultAsync(ct);
        if (branch is null) return;
        if (!await db.RoomTypes.IgnoreQueryFilters().AnyAsync(ct)) await SeedRoomsAsync(db, branch.CompanyId, branch.BranchId, ct);
        if (!await db.MinibarItems.IgnoreQueryFilters().AnyAsync(ct)) await SeedHousekeepingAsync(db, branch.CompanyId, branch.BranchId, ct);
    }

    private static async Task SeedHousekeepingAsync(FrontDeskDbContext db, Guid c, Guid branchId, CancellationToken ct)
    {
        var i = 0;
        foreach (var (name, price, par) in new[] { ("Coca-Cola 330ml", 15m, 2), ("Mineral water 500ml", 8m, 2), ("Club beer 330ml", 20m, 2), ("Pringles", 25m, 1), ("Chocolate bar", 18m, 1), ("Cashew nuts", 22m, 1) })
            db.MinibarItems.Add(new MinibarItem { CompanyId = c, Name = name, Price = price, Par = par, SortOrder = ++i });
        i = 0;
        foreach (var (name, wash, dry, press) in new (string, decimal?, decimal?, decimal?)[] { ("Shirt", 20m, 35m, 12m), ("Trousers", 25m, 40m, 15m), ("Dress", 35m, 60m, 20m), ("Suit (2 pieces)", null, 120m, 45m),
                     ("Kaba and slit", 40m, 70m, 25m), ("T-shirt", 15m, null, 8m), ("Underwear / socks", 8m, null, null) })
            db.LaundryPrices.Add(new LaundryPrice { CompanyId = c, Name = name, WashPrice = wash, DryCleanPrice = dry, PressPrice = press, SortOrder = ++i });
        i = 0;
        foreach (var (name, par, stock) in new[] { ("King sheet", 2m, 110), ("Pillowcase", 4m, 220), ("Duvet cover", 1m, 55), ("Bath towel", 2m, 110), ("Hand towel", 2m, 110), ("Bath mat", 1m, 55) })
        {
            var t = new LinenType { CompanyId = c, Name = name, ParPerRoom = par, SortOrder = ++i };
            db.LinenTypes.Add(t);
            db.LinenMovements.Add(new LinenMovement { Id = Guid.NewGuid(), CompanyId = c, BranchId = branchId, LinenTypeId = t.Id, Kind = LinenMoveKind.Purchase, Qty = stock, Note = "Opening stock", At = DateTimeOffset.UtcNow, ByName = "System" });
        }
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedRoomsAsync(FrontDeskDbContext db, Guid c, Guid branchId, CancellationToken ct)
    {

        var standard = new RoomType { CompanyId = c, Code = "STD", Name = "Standard", BedType = "Double", BaseOccupancy = 2, MaxAdults = 2, MaxChildren = 1, MaxOccupancy = 3, SortOrder = 1, Amenities = { "Air conditioning", "Wi-Fi", "TV" } };
        var deluxe = new RoomType { CompanyId = c, Code = "DLX", Name = "Deluxe", BedType = "King", BaseOccupancy = 2, MaxAdults = 3, MaxChildren = 2, MaxOccupancy = 4, SortOrder = 2, Amenities = { "Air conditioning", "Wi-Fi", "TV", "Mini-bar", "Balcony" } };
        var suite = new RoomType { CompanyId = c, Code = "STE", Name = "Executive Suite", BedType = "King", BaseOccupancy = 2, MaxAdults = 4, MaxChildren = 2, MaxOccupancy = 5, SortOrder = 3, Amenities = { "Air conditioning", "Wi-Fi", "TV", "Mini-bar", "Lounge", "Bathtub" } };
        db.RoomTypes.AddRange(standard, deluxe, suite);
        for (var n = 101; n <= 110; n++) db.Rooms.Add(new Room { CompanyId = c, BranchId = branchId, RoomType = standard, RoomTypeId = standard.Id, Number = n.ToString(), Floor = 1, SortOrder = n });
        for (var n = 201; n <= 206; n++) db.Rooms.Add(new Room { CompanyId = c, BranchId = branchId, RoomType = deluxe, RoomTypeId = deluxe.Id, Number = n.ToString(), Floor = 2, SortOrder = n });
        for (var n = 301; n <= 302; n++) db.Rooms.Add(new Room { CompanyId = c, BranchId = branchId, RoomType = suite, RoomTypeId = suite.Id, Number = n.ToString(), Floor = 3, SortOrder = n });

        var rack = new RatePlan { CompanyId = c, Code = "RACK", Name = "Rack rate", Kind = RatePlanKind.Rack, DepositPercent = 50, FreeCancellationHours = 48, CancellationFeePercent = 100, NoShowNights = 1, SortOrder = 1 };
        rack.Prices.Add(new RatePlanPrice { RatePlan = rack, RoomTypeId = standard.Id, Rate = 950, WeekendRate = 1100, ExtraAdult = 250, ExtraChild = 150 });
        rack.Prices.Add(new RatePlanPrice { RatePlan = rack, RoomTypeId = deluxe.Id, Rate = 1400, WeekendRate = 1600, ExtraAdult = 300, ExtraChild = 200 });
        rack.Prices.Add(new RatePlanPrice { RatePlan = rack, RoomTypeId = suite.Id, Rate = 2600, WeekendRate = 2900, ExtraAdult = 350, ExtraChild = 250 });
        rack.Seasons.Add(new RateSeason { RatePlan = rack, Name = "Christmas & New Year", From = new DateOnly(2026, 12, 20), To = new DateOnly(2027, 1, 3), AdjustPercent = 20 });
        var bb = new RatePlan { CompanyId = c, Code = "BB", Name = "Bed & breakfast", Kind = RatePlanKind.Package, IncludesBreakfast = true, DepositPercent = 50, FreeCancellationHours = 48, CancellationFeePercent = 100, NoShowNights = 1, SortOrder = 2 };
        bb.Prices.Add(new RatePlanPrice { RatePlan = bb, RoomTypeId = standard.Id, Rate = 1100, ExtraAdult = 300, ExtraChild = 180 });
        bb.Prices.Add(new RatePlanPrice { RatePlan = bb, RoomTypeId = deluxe.Id, Rate = 1600, ExtraAdult = 350, ExtraChild = 220 });
        db.RatePlans.AddRange(rack, bb);
        await db.SaveChangesAsync(ct);
    }
}
