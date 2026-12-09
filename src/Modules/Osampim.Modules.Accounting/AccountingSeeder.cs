using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Modules.Accounting.Domain;
using Osampim.Modules.Accounting.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Accounting;

/// <summary>
/// A ready chart of accounts for a Ghanaian hotel/restaurant and the default mapping of automatic postings to it.
/// Runs per company when it has no accounts; missing mapping keys are added on upgrades.
/// </summary>
public sealed class AccountingSeeder : IModuleSeeder
{
    public int Order => 60;

    // code, name, type, subtype, parent code, group?, mapping keys
    internal static readonly (string Code, string Name, AccountType Type, AccountSubType Sub, string? Parent, bool Group, string[] Keys)[] Chart =
    {
        ("1000", "Assets", AccountType.Asset, AccountSubType.None, null, true, Array.Empty<string>()),
        ("1010", "Cash on hand", AccountType.Asset, AccountSubType.Cash, "1000", false, new[] { "pay.Cash" }),
        ("1015", "Petty cash", AccountType.Asset, AccountSubType.PettyCash, "1000", false, Array.Empty<string>()),
        ("1020", "Bank – current account", AccountType.Asset, AccountSubType.Bank, "1000", false, new[] { "pay.BankTransfer" }),
        ("1030", "Mobile money wallet", AccountType.Asset, AccountSubType.MobileMoney, "1000", false, new[] { "pay.MobileMoney" }),
        ("1040", "Card settlements clearing", AccountType.Asset, AccountSubType.Bank, "1000", false, new[] { "pay.Card" }),
        ("1050", "Payment gateway clearing", AccountType.Asset, AccountSubType.Bank, "1000", false, new[] { "pay.Gateway" }),
        ("1100", "Accounts receivable – companies", AccountType.Asset, AccountSubType.Receivable, "1000", false, new[] { "ar_city" }),
        ("1110", "Guest ledger (in-house folios)", AccountType.Asset, AccountSubType.Receivable, "1000", false, new[] { "guest_ledger", "pay.RoomCharge" }),
        ("1120", "Customer accounts", AccountType.Asset, AccountSubType.Receivable, "1000", false, new[] { "pay.CustomerCredit" }),
        ("1130", "Event and banquet receivables", AccountType.Asset, AccountSubType.Receivable, "1000", false, new[] { "event_receivable" }),
        ("1150", "Staff loans and advances", AccountType.Asset, AccountSubType.Receivable, "1000", false, new[] { "staff_loans" }),
        ("1160", "Due from vendors and tenants", AccountType.Asset, AccountSubType.Receivable, "1000", false, new[] { "vendor_receivable" }),
        ("1200", "Inventory – food, beverage and stores", AccountType.Asset, AccountSubType.Inventory, "1000", false, new[] { "inventory" }),
        ("1240", "Goods in transit between branches", AccountType.Asset, AccountSubType.Inventory, "1000", false, new[] { "stock_in_transit" }),
        ("1300", "Input VAT and levies recoverable", AccountType.Asset, AccountSubType.Tax, "1000", false, new[] { "tax.input" }),
        ("1400", "Prepayments", AccountType.Asset, AccountSubType.None, "1000", false, Array.Empty<string>()),
        ("1500", "Property, plant and equipment", AccountType.Asset, AccountSubType.None, "1000", false, new[] { "fixed_assets" }),
        ("1510", "Accumulated depreciation", AccountType.Asset, AccountSubType.None, "1000", false, new[] { "accumulated_depreciation" }),
        ("1900", "Suspense (unmapped postings)", AccountType.Asset, AccountSubType.None, "1000", false, new[] { "suspense" }),

        ("2000", "Liabilities", AccountType.Liability, AccountSubType.None, null, true, Array.Empty<string>()),
        ("2010", "Accounts payable – suppliers", AccountType.Liability, AccountSubType.Payable, "2000", false, new[] { "ap" }),
        ("2020", "Goods received not invoiced", AccountType.Liability, AccountSubType.Payable, "2000", false, new[] { "grni" }),
        ("2100", "VAT payable", AccountType.Liability, AccountSubType.Tax, "2000", false, new[] { "tax.VAT" }),
        ("2110", "Tourism levy payable", AccountType.Liability, AccountSubType.Tax, "2000", false, new[] { "tax.TL" }),
        ("2120", "NHIL payable", AccountType.Liability, AccountSubType.Tax, "2000", false, new[] { "tax.NHIL" }),
        ("2130", "GETFund levy payable", AccountType.Liability, AccountSubType.Tax, "2000", false, new[] { "tax.GETF" }),
        ("2190", "Other taxes payable", AccountType.Liability, AccountSubType.Tax, "2000", false, new[] { "tax.default" }),
        ("2200", "Service charge payable", AccountType.Liability, AccountSubType.None, "2000", false, new[] { "service_charge" }),
        ("2210", "Tips payable to staff", AccountType.Liability, AccountSubType.None, "2000", false, new[] { "tips" }),
        ("2300", "Advance deposits from guests", AccountType.Liability, AccountSubType.None, "2000", false, new[] { "deposits" }),
        ("2310", "Gift vouchers outstanding", AccountType.Liability, AccountSubType.None, "2000", false, new[] { "pay.Voucher" }),
        ("2320", "Event deposits received", AccountType.Liability, AccountSubType.None, "2000", false, new[] { "event_deposits" }),
        ("2330", "Loyalty points outstanding", AccountType.Liability, AccountSubType.None, "2000", false, new[] { "loyalty_liability", "pay.Points" }),
        ("2400", "Accrued expenses", AccountType.Liability, AccountSubType.None, "2000", false, Array.Empty<string>()),
        ("2500", "Salaries payable", AccountType.Liability, AccountSubType.Payable, "2000", false, new[] { "salaries_payable" }),
        ("2510", "SSNIT payable", AccountType.Liability, AccountSubType.Payable, "2000", false, new[] { "ssnit_payable" }),
        ("2520", "PAYE payable", AccountType.Liability, AccountSubType.Tax, "2000", false, new[] { "paye_payable" }),
        ("2610", "Vendor sales held for vendors", AccountType.Liability, AccountSubType.Payable, "2000", false, new[] { "vendor_sales" }),
        ("2620", "Due to vendors", AccountType.Liability, AccountSubType.Payable, "2000", false, new[] { "vendor_payable" }),
        ("2530", "Other payroll deductions payable", AccountType.Liability, AccountSubType.Payable, "2000", false, new[] { "payroll_deductions" }),

        ("3000", "Equity", AccountType.Equity, AccountSubType.None, null, true, Array.Empty<string>()),
        ("3010", "Owner's capital", AccountType.Equity, AccountSubType.None, "3000", false, Array.Empty<string>()),
        ("3020", "Retained earnings", AccountType.Equity, AccountSubType.None, "3000", false, new[] { "retained_earnings" }),
        ("3030", "Opening balance equity", AccountType.Equity, AccountSubType.None, "3000", false, new[] { "opening_equity" }),

        ("4000", "Revenue", AccountType.Revenue, AccountSubType.None, null, true, Array.Empty<string>()),
        ("4010", "Room revenue", AccountType.Revenue, AccountSubType.None, "4000", false, new[] { "revenue.rooms" }),
        ("4020", "Food and beverage revenue", AccountType.Revenue, AccountSubType.None, "4000", false, new[] { "revenue.sales" }),
        ("4030", "Minibar revenue", AccountType.Revenue, AccountSubType.None, "4000", false, new[] { "revenue.minibar" }),
        ("4040", "Laundry revenue", AccountType.Revenue, AccountSubType.None, "4000", false, new[] { "revenue.laundry" }),
        ("4050", "Other guest services", AccountType.Revenue, AccountSubType.None, "4000", false, new[] { "revenue.folio_other" }),
        ("4060", "Cancellation and no-show fees", AccountType.Revenue, AccountSubType.None, "4000", false, new[] { "revenue.fees" }),
        ("4070", "Events and banquets revenue", AccountType.Revenue, AccountSubType.None, "4000", false, new[] { "revenue.events" }),
        ("4080", "Membership fees", AccountType.Revenue, AccountSubType.None, "4000", false, new[] { "revenue.memberships" }),
        ("4090", "Allowances and rebates", AccountType.Revenue, AccountSubType.None, "4000", false, new[] { "revenue.allowances" }),
        ("4200", "Other income", AccountType.Revenue, AccountSubType.None, "4000", false, Array.Empty<string>()),
        ("4220", "Commission from vendors", AccountType.Revenue, AccountSubType.None, "4000", false, new[] { "vendor_commission" }),
        ("4230", "Rent from tenants", AccountType.Revenue, AccountSubType.None, "4000", false, new[] { "vendor_rent" }),
        ("4240", "Utility recoveries from tenants", AccountType.Revenue, AccountSubType.None, "4000", false, new[] { "vendor_utilities" }),
        ("4250", "Other charges to vendors", AccountType.Revenue, AccountSubType.None, "4000", false, new[] { "vendor_charges" }),
        ("4210", "Staff meal recoveries", AccountType.Revenue, AccountSubType.None, "4000", false, new[] { "staff_meals" }),
        ("4260", "Gain or loss on disposal of assets", AccountType.Revenue, AccountSubType.None, "4000", false, new[] { "asset_disposal" }),
        ("4270", "Expired vouchers", AccountType.Revenue, AccountSubType.None, "4000", false, new[] { "revenue.breakage" }),

        ("5000", "Cost of sales", AccountType.Expense, AccountSubType.None, null, true, Array.Empty<string>()),
        ("5010", "Cost of food and beverage sold", AccountType.Expense, AccountSubType.CostOfSales, "5000", false, new[] { "cogs" }),
        ("5020", "Stock losses and wastage", AccountType.Expense, AccountSubType.CostOfSales, "5000", false, new[] { "stock_loss" }),
        ("5030", "Stock count variance", AccountType.Expense, AccountSubType.CostOfSales, "5000", false, new[] { "stock_variance" }),
        ("5040", "Stores issued to departments", AccountType.Expense, AccountSubType.CostOfSales, "5000", false, new[] { "stock_issues" }),
        ("5050", "Purchase price variance", AccountType.Expense, AccountSubType.CostOfSales, "5000", false, new[] { "purchase_variance" }),
        ("5060", "Event direct costs", AccountType.Expense, AccountSubType.CostOfSales, "5000", false, new[] { "event_costs" }),

        ("6000", "Operating expenses", AccountType.Expense, AccountSubType.None, null, true, Array.Empty<string>()),
        ("6010", "Salaries and wages", AccountType.Expense, AccountSubType.None, "6000", false, new[] { "salaries" }),
        ("6015", "Employer SSNIT contribution", AccountType.Expense, AccountSubType.None, "6000", false, new[] { "ssnit_employer" }),
        ("6020", "Electricity and water", AccountType.Expense, AccountSubType.None, "6000", false, new[] { "utilities" }),
        ("6030", "Fuel and generator", AccountType.Expense, AccountSubType.None, "6000", false, new[] { "fuel" }),
        ("6040", "Repairs and maintenance", AccountType.Expense, AccountSubType.None, "6000", false, new[] { "repairs" }),
        ("6050", "Cleaning and guest supplies", AccountType.Expense, AccountSubType.None, "6000", false, Array.Empty<string>()),
        ("6060", "Marketing and commissions", AccountType.Expense, AccountSubType.None, "6000", false, Array.Empty<string>()),
        ("6070", "Bank charges and MoMo fees", AccountType.Expense, AccountSubType.None, "6000", false, new[] { "bank_charges" }),
        ("6080", "Complimentary food and drinks", AccountType.Expense, AccountSubType.None, "6000", false, new[] { "pay.Complimentary" }),
        ("6090", "Cash over and short", AccountType.Expense, AccountSubType.None, "6000", false, new[] { "cash_over_short" }),
        ("6100", "Office and administration", AccountType.Expense, AccountSubType.None, "6000", false, Array.Empty<string>()),
        ("6110", "Rent and rates", AccountType.Expense, AccountSubType.None, "6000", false, Array.Empty<string>()),
        ("6120", "Insurance", AccountType.Expense, AccountSubType.None, "6000", false, Array.Empty<string>()),
        ("6130", "Transport and travel", AccountType.Expense, AccountSubType.None, "6000", false, Array.Empty<string>()),
        ("6140", "Professional fees", AccountType.Expense, AccountSubType.None, "6000", false, Array.Empty<string>()),
        ("6150", "Depreciation", AccountType.Expense, AccountSubType.None, "6000", false, new[] { "depreciation" }),
        ("6160", "Loyalty and promotions", AccountType.Expense, AccountSubType.None, "6000", false, new[] { "loyalty_cost" }),
        ("6170", "Payment processing fees", AccountType.Expense, AccountSubType.None, "6000", false, new[] { "gateway_fees" }),
        ("6190", "Rounding differences", AccountType.Expense, AccountSubType.None, "6000", false, new[] { "rounding" }),
    };

    public async Task SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<AccountingDbContext>();
        var branches = await services.GetRequiredService<IBranchDirectory>().ListAsync(ct);
        foreach (var companyId in branches.Select(b => b.CompanyId).Distinct())
        {
            var existing = await db.Accounts.IgnoreQueryFilters().Where(a => a.CompanyId == companyId).ToListAsync(ct);
            if (existing.Count == 0)
            {
                var byCode = new Dictionary<string, Account>();
                foreach (var c in Chart)
                {
                    var a = new Account { CompanyId = companyId, Code = c.Code, Name = c.Name, Type = c.Type, SubType = c.Sub, IsGroup = c.Group, IsSystem = true,
                        ParentId = c.Parent is { } p ? byCode[p].Id : null };
                    byCode[c.Code] = a; db.Accounts.Add(a);
                }
                existing = byCode.Values.ToList();
            }
            else
            {
                // Accounts added to the standard chart after the company was set up (e.g. purchase price variance in 3.2).
                foreach (var c in Chart.Where(c => existing.All(a => a.Code != c.Code)))
                {
                    var parent = c.Parent is { } p ? existing.FirstOrDefault(a => a.Code == p) : null;
                    if (c.Parent is not null && parent is null) continue;
                    var a = new Account { CompanyId = companyId, Code = c.Code, Name = c.Name, Type = c.Type, SubType = c.Sub, IsGroup = c.Group, IsSystem = true, ParentId = parent?.Id };
                    db.Accounts.Add(a); existing.Add(a);
                }
            }
            var mapped = await db.Mappings.Where(m => m.CompanyId == companyId).Select(m => m.Key).ToListAsync(ct);
            foreach (var c in Chart)
            {
                var account = existing.FirstOrDefault(a => a.Code == c.Code);
                if (account is null) continue;
                foreach (var key in c.Keys.Where(k => !mapped.Contains(k)))
                    db.Mappings.Add(new AccountMapping { CompanyId = companyId, Key = key, AccountId = account.Id });
            }
            // Standard departments for management accounts (Sprint 3.6); edit them or tie outlets to them in Accounts → Cost centres.
            if (!await db.CostCentres.IgnoreQueryFilters().AnyAsync(c => c.CompanyId == companyId, ct))
                foreach (var (code, name, sources) in new[]
                {
                    ("ROOMS", "Rooms division", "FrontOffice"), ("FNB", "Food and beverage", "Sales,Refund,CashSession,Stock"), ("EVENTS", "Events and banquets", "EventInvoice,EventExpense,EventCancellation"),
                    ("MAINT", "Maintenance and engineering", "MaintenanceCost,Fuel,Depreciation"), ("VENDORS", "Concessions and tenants", "VendorStatement"), ("ADMIN", "Administration and general", "Payroll,PettyCash,Bank,Loyalty,Voucher,Settlement"),
                })
                    db.CostCentres.Add(new CostCentre { CompanyId = companyId, Code = code, Name = name, Sources = sources });
            await db.SaveChangesAsync(ct);
        }
    }
}
