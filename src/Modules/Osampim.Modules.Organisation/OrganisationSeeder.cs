using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Osampim.Modules.Organisation.Domain;
using Osampim.Modules.Organisation.Persistence;
using Osampim.Modules.Organisation.Services;
using Osampim.Shared.Modules;

namespace Osampim.Modules.Organisation;

/// <summary>First-run data: company, default branch, standard outlets, one terminal, Ghana tax components, default settings.</summary>
public sealed class OrganisationSeeder : IModuleSeeder
{
    public int Order => 20;

    public async Task SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<OrganisationDbContext>();
        var config = services.GetRequiredService<IConfiguration>();
        var log = services.GetRequiredService<ILogger<OrganisationSeeder>>();

        var company = await db.Companies.OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
        if (company is null)
        {
            company = new Company { Name = config["Seed:CompanyName"] ?? "Osampim Hotel" };
            db.Companies.Add(company);
        }

        Branch branch;
        if (!await db.Branches.AnyAsync(ct))
        {
            branch = new Branch { Company = company, CompanyId = company.Id, Code = config["Seed:BranchCode"] ?? "MAIN", Name = config["Seed:BranchName"] ?? "Main Property", IsDefault = true };
            db.Branches.Add(branch);
            var outlets = new[]
            {
                new Outlet { Branch = branch, Code = "FD", Name = "Front Desk", Type = OutletType.FrontDesk, SortOrder = 1 },
                new Outlet { Branch = branch, Code = "REST", Name = "Restaurant", Type = OutletType.Restaurant, TrackTables = true, SendToKitchen = true, SortOrder = 2 },
                new Outlet { Branch = branch, Code = "BAR", Name = "Main Bar", Type = OutletType.Bar, TrackTables = true, SendToKitchen = true, SortOrder = 3 },
                new Outlet { Branch = branch, Code = "KIT", Name = "Kitchen", Type = OutletType.Kitchen, SortOrder = 4 },
                new Outlet { Branch = branch, Code = "STORE", Name = "Main Store", Type = OutletType.Store, SortOrder = 5 },
            };
            db.Outlets.AddRange(outlets);

            var key = config["Seed:FirstTerminalKey"] ?? TerminalDirectory.NewDeviceKey();
            db.Terminals.Add(new Terminal
            {
                BranchId = branch.Id, OutletId = outlets[0].Id, Outlet = outlets[0], Code = "T01", Name = "Front Desk PC",
                DeviceKeyHash = TerminalDirectory.HashKey(key), Platform = "windows"
            });
            // The key is never written to the log (logs are copied, mailed and kept): devices join through Settings → Terminals,
            // and a manager can give T01 a fresh key there.
            log.LogInformation("Seeded first terminal T01 (Front Desk). Pair devices from Settings → Terminals → Join requests.");
        }

        if (!await db.TaxComponents.AnyAsync(ct))
        {
            // Ghana, 2026 VAT reform: single 20% VAT (NHIL + GETFund merged), COVID-19 levy abolished. Tourism Levy 1% on hospitality.
            // Legacy components kept inactive for reference / historic comparisons. Verify with GRA before go-live.
            db.TaxComponents.AddRange(
                new TaxComponent { CompanyId = company.Id, Code = "TL", Name = "Tourism Levy", Rate = 0.01m, Mode = TaxMode.Cascading, ApplyOrder = 1, IsActive = true },
                new TaxComponent { CompanyId = company.Id, Code = "VAT", Name = "VAT", Rate = 0.20m, Mode = TaxMode.Flat, ApplyOrder = 10, IsActive = true },
                new TaxComponent { CompanyId = company.Id, Code = "NHIL", Name = "NHIL (legacy)", Rate = 0.025m, Mode = TaxMode.Cascading, ApplyOrder = 2, IsActive = false },
                new TaxComponent { CompanyId = company.Id, Code = "GETF", Name = "GETFund Levy (legacy)", Rate = 0.025m, Mode = TaxMode.Cascading, ApplyOrder = 3, IsActive = false },
                new TaxComponent { CompanyId = company.Id, Code = "COVID", Name = "COVID-19 HRL (legacy)", Rate = 0.01m, Mode = TaxMode.Cascading, ApplyOrder = 4, IsActive = false });
        }

        if (!await db.Settings.AnyAsync(ct))
        {
            db.Settings.AddRange(
                new Setting { Key = "receipt.header", Value = "Thank you for your visit", Description = "Printed under the company name on receipts" },
                new Setting { Key = "receipt.footer", Value = "Powered by Osampim POS", Description = "Printed at the bottom of receipts" },
                new Setting { Key = "receipt.paper_width_mm", Value = "80", Description = "58 or 80" },
                new Setting { Key = "pos.require_supervisor_for_void", Value = "true" },
                new Setting { Key = "pos.max_discount_percent_without_approval", Value = "10" },
                new Setting { Key = "pos.service_charge_percent", Value = "0", Description = "Optional service charge added to restaurant bills" },
                new Setting { Key = "pos.prices_include_tax", Value = "true" },
                new Setting { Key = "pos.require_cash_session", Value = "true", Description = "Cash can only be taken inside an open drawer session" },
                new Setting { Key = "pos.cash_variance_alert", Value = "5", Description = "GH₵ variance at close above which a reason is required" },
                new Setting { Key = "frontdesk.checkin_time", Value = "14:00" },
                new Setting { Key = "frontdesk.checkout_time", Value = "11:00" },
                new Setting { Key = "inventory.allow_negative_stock", Value = "false" });
        }

        // Settings added by later sprints: created when missing so upgraded databases get them too.
        var later = new[]
        {
            new Setting { Key = "frontdesk.weekend_days", Value = "Fri,Sat", Description = "Nights priced at the weekend rate" },
            new Setting { Key = "frontdesk.allow_overbooking", Value = "false", Description = "Allow bookings beyond the rooms available" },
            new Setting { Key = "frontdesk.require_id", Value = "true", Description = "Record the guest's ID document before check-in" },
            new Setting { Key = "frontdesk.checkin_requires_clean", Value = "true", Description = "Refuse check-in to rooms marked dirty" },
            new Setting { Key = "frontdesk.auto_no_show", Value = "true", Description = "Night audit marks arrivals that never came as no-shows" },
            new Setting { Key = "pos.tables_need_clearing", Value = "true", Description = "A table shows as dirty after its last bill closes until staff clear it" },
            new Setting { Key = "pos.block_unavailable", Value = "false", Description = "Refuse to sell recipe items beyond the stock left at the outlet" },
            new Setting { Key = "kitchen.send_on_pay", Value = "true", Description = "Anything not yet sent to the kitchen or bar goes when the bill is paid" },
            new Setting { Key = "kitchen.warn_minutes", Value = "10", Description = "Kitchen screen turns a ticket amber after this many minutes" },
            new Setting { Key = "kitchen.late_minutes", Value = "20", Description = "Kitchen screen turns a ticket red, and reports count it late, after this many minutes" },
            new Setting { Key = "housekeeping.auto_tasks", Value = "true", Description = "Check-out and room moves put the room on the cleaning list" },
            new Setting { Key = "housekeeping.inspection_required", Value = "true", Description = "A cleaned room is inspected by a supervisor before it counts as ready" },
            new Setting { Key = "laundry.turnaround_hours", Value = "24", Description = "Guest laundry is due back after this many hours" },
            new Setting { Key = "laundry.express_hours", Value = "6", Description = "Express laundry is due back after this many hours" },
            new Setting { Key = "laundry.express_percent", Value = "50", Description = "Surcharge on express laundry, % of the items" },
            new Setting { Key = "procurement.departments", Value = "Kitchen,Bar,Housekeeping,Front Office,Maintenance,Administration", Description = "Departments that raise requisitions and hold budgets (comma-separated)" },
            new Setting { Key = "procurement.po_approval_limit", Value = "5000", Description = "Purchase orders up to this total are approved on submission; above it a second person approves" },
            new Setting { Key = "procurement.quotes_required_above", Value = "10000", Description = "Orders above this total need competing quotations or a single-source reason" },
            new Setting { Key = "procurement.min_quotes", Value = "3", Description = "How many quotations count as competing" },
            new Setting { Key = "procurement.invoice_tolerance_percent", Value = "2", Description = "Supplier invoice prices may differ from the order by this % before the invoice is held" },
            new Setting { Key = "procurement.default_tax_percent", Value = "20", Description = "Input VAT and levies assumed on new order lines, %" },
            new Setting { Key = "procurement.budget_control", Value = "warn", Description = "Department budgets: warn, block (refuse to go over) or off" },
            new Setting { Key = "procurement.over_receipt_percent", Value = "0", Description = "Deliveries may exceed the ordered quantity by this %" },
            new Setting { Key = "hr.ssnit_employee_percent", Value = "5.5", Description = "Employee SSNIT contribution, % of basic salary" },
            new Setting { Key = "hr.ssnit_employer_percent", Value = "13", Description = "Employer SSNIT contribution, % of basic salary" },
            new Setting { Key = "hr.paye_bands", Value = "490:0,110:5,130:10,3166.67:17.5,16000:25,30520:30,*:35", Description = "Monthly PAYE bands, width:rate% from the lowest (GRA table from Jan 2024); * = everything above" },
            new Setting { Key = "hr.nonresident_paye_percent", Value = "25", Description = "Flat PAYE rate for non-resident employees, %" },
            new Setting { Key = "hr.monthly_hours", Value = "176", Description = "Hours in a working month (basic ÷ this = hourly rate for overtime)" },
            new Setting { Key = "hr.overtime_multiplier", Value = "1.5", Description = "Overtime is paid at the hourly rate times this" },
            new Setting { Key = "hr.late_grace_minutes", Value = "10", Description = "Clock-ins this many minutes after the shift start are not late; also the overtime threshold" },
            new Setting { Key = "hr.work_days", Value = "Mon,Tue,Wed,Thu,Fri", Description = "Working days for leave and unpaid-leave deductions" },
            new Setting { Key = "hr.annual_leave_days", Value = "15", Description = "Default annual leave (working days) for new employees" },
            new Setting { Key = "hr.staff_meals_per_day", Value = "1", Description = "Free staff meals per day; more are charged and recovered at payroll" },
            new Setting { Key = "hr.staff_meal_value", Value = "25", Description = "Value of a staff meal, for charging and cost reports" },
            new Setting { Key = "maintenance.categories", Value = "Electrical,Plumbing,Air conditioning,Carpentry,Painting,Generator,Kitchen equipment,Pool,IT and AV,Vehicles,Grounds,Other", Description = "Ticket and asset categories (comma-separated)" },
            new Setting { Key = "maintenance.response_hours", Value = "Urgent:4,High:24,Normal:72,Low:168", Description = "Hours to resolve a ticket by priority (Priority:hours); overdue tickets are flagged" },
            new Setting { Key = "maintenance.schedule_lead_days", Value = "3", Description = "Preventive tickets are raised this many days before they fall due" },
            new Setting { Key = "events.deposit_percent", Value = "50", Description = "Share of the quoted total paid before an event is confirmed (%)" },
            new Setting { Key = "events.quote_valid_days", Value = "14", Description = "Days a quotation stays valid" },
            new Setting { Key = "events.prices_include_tax", Value = "false", Description = "Event prices include VAT and levies (true) or taxes are added on top (false)" },
            new Setting { Key = "events.balance_due_days", Value = "7", Description = "Days before the event by which the balance should be paid (instalment plan default)" },
            // CRM and loyalty (Sprint 4.1)
            new Setting { Key = "crm.loyalty.points_per_cedi", Value = "1", Description = "Loyalty points earned per GH₵1 spent (members only; multiplied by the tier's multiplier)" },
            new Setting { Key = "crm.loyalty.point_value", Value = "0.02", Description = "What one point is worth in GH₵ when paying with points (also the liability value of points)" },
            new Setting { Key = "crm.loyalty.expiry_months", Value = "12", Description = "Months after which unused points expire (0 = never)" },
            new Setting { Key = "crm.loyalty.min_redeem", Value = "100", Description = "Points a member needs before paying with points" },
            new Setting { Key = "crm.loyalty.enrol_bonus", Value = "0", Description = "Welcome points given when a guest joins the programme" },
            new Setting { Key = "crm.loyalty.channels", Value = "Stay,Pos,Event", Description = "Where members earn points: Stay (check-out), Pos (outlet bills), Event (event invoices)" },
            new Setting { Key = "crm.feedback.response_hours", Value = "24", Description = "Hours within which a complaint should be resolved" },
            new Setting { Key = "crm.messaging.mode", Value = "live", Description = "live sends messages; simulate marks them sent without sending (training); off holds them in the queue" },
            new Setting { Key = "crm.messaging.sender_name", Value = "", Description = "Hotel name used in messages ({hotel})" },
            new Setting { Key = "crm.messaging.public_url", Value = "", Description = "Public address of the server, for the unsubscribe link in e-mails (e.g. https://pos.example.com)" },
            new Setting { Key = "payments.require_gateway_momo", Value = "false", Description = "true: mobile money must be collected through the payment gateway; recording it by hand needs payments.manual_verify" },
            new Setting { Key = "payments.charge_minutes", Value = "10", Description = "How long a mobile money prompt waits for the payer before it lapses" },
            new Setting { Key = "payments.default_email", Value = "", Description = "E-mail sent to the gateway when the payer gives none (Paystack needs one)" },
            new Setting { Key = "gra.evat.mode", Value = "off", Description = "GRA E-VAT signing of receipts: off, simulate (training stamp), staging or live (GRA's server in Payments:Gra config)" },
            new Setting { Key = "gra.evat.show_pending", Value = "false", Description = "Print a \"waiting for GRA\" note on receipts GRA has not signed yet (off: such receipts say nothing about GRA)" },
            new Setting { Key = "gra.evat.tin", Value = "", Description = "The business's TIN as registered with GRA E-VAT" },
            new Setting { Key = "gra.evat.levy_map", Value = "NHIL=A,GETF=B,COVID=C,CST=D,TL=E,TOURISM=E", Description = "Which GRA levy slot (A–E) each tax code goes into; confirm against GRA's current integration guide" },
            new Setting { Key = "gra.evat.vat_codes", Value = "VAT", Description = "Tax codes reported as VAT (comma-separated)" },
            // Guest and staff portals (Sprint 4.4)
            new Setting { Key = "frontdesk.stay_link_on_checkin", Value = "false", Description = "true: at check-in the guest is sent their stay page link by SMS/e-mail (needs crm.messaging.public_url)" },
        };
        foreach (var setting in later)
            if (!await db.Settings.AnyAsync(x => x.Key == setting.Key && x.BranchId == null, ct)) db.Settings.Add(setting);

        await db.SaveChangesAsync(ct);
    }

}
