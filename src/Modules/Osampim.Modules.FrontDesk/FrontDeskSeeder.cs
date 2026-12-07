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
        if (await db.RoomTypes.IgnoreQueryFilters().AnyAsync(ct)) return;
        var branch = await services.GetRequiredService<IBranchDirectory>().GetDefaultAsync(ct);
        if (branch is null) return;
        var c = branch.CompanyId;

        var standard = new RoomType { CompanyId = c, Code = "STD", Name = "Standard", BedType = "Double", BaseOccupancy = 2, MaxAdults = 2, MaxChildren = 1, MaxOccupancy = 3, SortOrder = 1, Amenities = { "Air conditioning", "Wi-Fi", "TV" } };
        var deluxe = new RoomType { CompanyId = c, Code = "DLX", Name = "Deluxe", BedType = "King", BaseOccupancy = 2, MaxAdults = 3, MaxChildren = 2, MaxOccupancy = 4, SortOrder = 2, Amenities = { "Air conditioning", "Wi-Fi", "TV", "Mini-bar", "Balcony" } };
        var suite = new RoomType { CompanyId = c, Code = "STE", Name = "Executive Suite", BedType = "King", BaseOccupancy = 2, MaxAdults = 4, MaxChildren = 2, MaxOccupancy = 5, SortOrder = 3, Amenities = { "Air conditioning", "Wi-Fi", "TV", "Mini-bar", "Lounge", "Bathtub" } };
        db.RoomTypes.AddRange(standard, deluxe, suite);
        for (var n = 101; n <= 110; n++) db.Rooms.Add(new Room { CompanyId = c, BranchId = branch.BranchId, RoomType = standard, RoomTypeId = standard.Id, Number = n.ToString(), Floor = 1, SortOrder = n });
        for (var n = 201; n <= 206; n++) db.Rooms.Add(new Room { CompanyId = c, BranchId = branch.BranchId, RoomType = deluxe, RoomTypeId = deluxe.Id, Number = n.ToString(), Floor = 2, SortOrder = n });
        for (var n = 301; n <= 302; n++) db.Rooms.Add(new Room { CompanyId = c, BranchId = branch.BranchId, RoomType = suite, RoomTypeId = suite.Id, Number = n.ToString(), Floor = 3, SortOrder = n });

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
