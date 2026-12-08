using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Modules.Hr.Domain;
using Osampim.Modules.Hr.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Hr;

/// <summary>Standard pay components, leave types (Ghana Labour Act minimums), shifts and fixed-date public holidays.</summary>
public sealed class HrSeeder : IModuleSeeder
{
    public int Order => 70;

    public async Task SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<HrDbContext>();
        var branches = await services.GetRequiredService<IBranchDirectory>().ListAsync(ct);
        foreach (var companyId in branches.Select(b => b.CompanyId).Distinct())
        {
            if (!await db.Components.IgnoreQueryFilters().AnyAsync(c => c.CompanyId == companyId, ct))
            {
                db.Components.AddRange(
                    new PayComponent { CompanyId = companyId, Code = "TRANS", Name = "Transport allowance", Kind = ComponentKind.Earning, Taxable = true },
                    new PayComponent { CompanyId = companyId, Code = "RENT", Name = "Rent allowance", Kind = ComponentKind.Earning, Taxable = true },
                    new PayComponent { CompanyId = companyId, Code = "RESP", Name = "Responsibility allowance", Kind = ComponentKind.Earning, Taxable = true },
                    new PayComponent { CompanyId = companyId, Code = "WELF", Name = "Staff welfare dues", Kind = ComponentKind.Deduction, Taxable = false },
                    new PayComponent { CompanyId = companyId, Code = "UNION", Name = "Union dues", Kind = ComponentKind.Deduction, Taxable = false });
            }
            if (!await db.LeaveTypes.IgnoreQueryFilters().AnyAsync(c => c.CompanyId == companyId, ct))
            {
                db.LeaveTypes.AddRange(
                    new LeaveType { CompanyId = companyId, Code = "ANNUAL", Name = "Annual leave", UsesEmployeeEntitlement = true, Paid = true },
                    new LeaveType { CompanyId = companyId, Code = "SICK", Name = "Sick leave", DaysPerYear = 10, Paid = true },
                    new LeaveType { CompanyId = companyId, Code = "MAT", Name = "Maternity leave", DaysPerYear = 84, Paid = true, CalendarDays = true },
                    new LeaveType { CompanyId = companyId, Code = "PAT", Name = "Paternity leave", DaysPerYear = 5, Paid = true },
                    new LeaveType { CompanyId = companyId, Code = "COMP", Name = "Compassionate leave", DaysPerYear = 5, Paid = true },
                    new LeaveType { CompanyId = companyId, Code = "UNPAID", Name = "Unpaid leave", DaysPerYear = 0, Paid = false });
            }
            if (!await db.Shifts.IgnoreQueryFilters().AnyAsync(c => c.CompanyId == companyId, ct))
            {
                db.Shifts.AddRange(
                    new ShiftType { CompanyId = companyId, Code = "AM", Name = "Morning", Start = new TimeOnly(6, 0), End = new TimeOnly(14, 0), BreakMinutes = 30, Color = "#f59e0b" },
                    new ShiftType { CompanyId = companyId, Code = "PM", Name = "Afternoon", Start = new TimeOnly(14, 0), End = new TimeOnly(22, 0), BreakMinutes = 30, Color = "#3b82f6" },
                    new ShiftType { CompanyId = companyId, Code = "NT", Name = "Night", Start = new TimeOnly(22, 0), End = new TimeOnly(6, 0), BreakMinutes = 30, Color = "#6366f1" },
                    new ShiftType { CompanyId = companyId, Code = "OFF", Name = "Office hours", Start = new TimeOnly(8, 0), End = new TimeOnly(17, 0), BreakMinutes = 60, Color = "#10b981" });
            }
            var year = DateTime.UtcNow.Year;
            foreach (var y in new[] { year, year + 1 })
                foreach (var (date, name) in Fixed(y))
                    if (!await db.Holidays.AnyAsync(h => h.CompanyId == companyId && h.Date == date, ct))
                        db.Holidays.Add(new PublicHoliday { CompanyId = companyId, Date = date, Name = name });
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>Fixed-date Ghana public holidays (Easter and the Eids move; add them in HR → Setup). Weekend holidays are observed on the Monday.</summary>
    public static IEnumerable<(DateOnly, string)> Fixed(int y)
    {
        var list = new List<(DateOnly, string)>
        {
            (new(y, 1, 1), "New Year's Day"), (new(y, 1, 7), "Constitution Day"), (new(y, 3, 6), "Independence Day"), (new(y, 5, 1), "May Day"),
            (new(y, 7, 1), "Republic Day"), (new(y, 8, 4), "Founders' Day"), (new(y, 9, 21), "Kwame Nkrumah Memorial Day"),
            (new(y, 12, 25), "Christmas Day"), (new(y, 12, 26), "Boxing Day"),
        };
        var dec1 = new DateOnly(y, 12, 1);
        list.Add((dec1.AddDays(((int)DayOfWeek.Friday - (int)dec1.DayOfWeek + 7) % 7), "Farmers' Day"));
        foreach (var (d, n) in list.ToList())
            if (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday && n != "Farmers' Day")
            {
                var observed = d.AddDays(d.DayOfWeek == DayOfWeek.Saturday ? 2 : 1);
                while (list.Any(x => x.Item1 == observed)) observed = observed.AddDays(1);
                list.Add((observed, $"{n} (observed)"));
            }
        return list;
    }
}
