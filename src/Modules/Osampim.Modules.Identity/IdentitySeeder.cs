using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Osampim.Modules.Identity.Domain;
using Osampim.Modules.Identity.Persistence;
using Osampim.Shared.Modules;
using Osampim.Shared.Security;

namespace Osampim.Modules.Identity;

/// <summary>Creates the built-in roles and the first administrator. Idempotent.</summary>
public sealed class IdentitySeeder : IModuleSeeder
{
    public int Order => 10;

    private static string[] P(params string[] permissions) => permissions;

    /// <summary>Built-in roles from the blueprint (area 19). Permissions can be edited per installation; names cannot.</summary>
    public static readonly IReadOnlyDictionary<string, (string Description, string[] Permissions)> SystemRoles =
        new Dictionary<string, (string, string[])>
        {
            ["Super Administrator"] = ("Full access, including system configuration", P("*")),
            ["Hotel Owner"] = ("Full access to the business; system administration excluded", Permissions.All.Where(p => !p.StartsWith("system.sync") && p != Permissions.ModulesManage).ToArray()),
            ["General Manager"] = ("Runs the property: all operations, approvals and reports; not payroll payment or ledger posting",
                Permissions.All.Where(p => !p.StartsWith("system.") && !p.StartsWith("identity.roles") && p != Permissions.PayrollPay && p != Permissions.JournalPost && p != Permissions.PeriodsManage).Append(Permissions.AuditView).ToArray()),
            ["Accountant"] = ("Ledger, payables/receivables, reconciliation, payroll processing, financial reports", P(
                Permissions.AccountingView, Permissions.ChartManage, Permissions.JournalPost, Permissions.JournalApprove, Permissions.PeriodsManage, Permissions.BankReconcile,
                Permissions.PettyCash, Permissions.ExpenseCreate, Permissions.ExpenseApprove, Permissions.BudgetsManage, Permissions.StatementsView,
                Permissions.SupplierInvoiceVerify, Permissions.SupplierPaymentApprove, Permissions.ProcurementView,
                Permissions.FolioAdjust, Permissions.FolioTransfer, Permissions.NightAudit, Permissions.FrontDeskView,
                Permissions.VendorsView, Permissions.VendorSettle, Permissions.VendorUtilities, Permissions.EventsView, Permissions.EventsSettle,
                Permissions.PayrollRun, Permissions.PayrollPay, Permissions.PayrollView, Permissions.HrView,
                Permissions.SalesView, Permissions.CashSessionViewAll, Permissions.InventoryView, Permissions.InventoryValuation, Permissions.AssetsView, Permissions.AssetsManage,
                Permissions.ReportsView, Permissions.ReportsFinancial, Permissions.ReportsExport, Permissions.ReportsSchedule, Permissions.AuditView, Permissions.OrganisationView, Permissions.CatalogueView, Permissions.CrmView,
                Permissions.PaymentsView, Permissions.PaymentsManage, Permissions.EInvoiceManage, Permissions.MembershipsView, Permissions.IntelligenceView, Permissions.IntelligenceFlags)),
            ["Receptionist"] = ("Front desk: reservations, check-in/out, folios, guest records, payments", P(
                Permissions.FrontDeskView, Permissions.ReservationsManage, Permissions.CheckIn, Permissions.CheckOut, Permissions.RoomMove, Permissions.FolioPost, Permissions.KeysIssue,
                Permissions.PosSell, Permissions.PosRoomCharge, Permissions.CashSessionOpen, Permissions.CashSessionClose, Permissions.PosReprint,
                Permissions.CrmView, Permissions.CrmManage, Permissions.EventsView, Permissions.EventsQuote, Permissions.EventsManage,
                Permissions.PortalView, Permissions.PortalEnquiries, Permissions.MembershipsView, Permissions.MembershipsManage, Permissions.MembershipsCheckIn, Permissions.MembershipsDayPass,
                Permissions.HousekeepingView, Permissions.MaintenanceTicketCreate, Permissions.OrganisationView, Permissions.HrSelfService, Permissions.LeaveRequest, Permissions.AttendanceClock, Permissions.ReportsView)),
            // Sprint 5.5: works at a gym, pool or spa only; assign the facility under Memberships → Facilities.
            ["Facility Attendant"] = ("Checks members and day-pass holders in at a gym, pool or spa, and sells day passes", P(Permissions.MembershipsCheckIn, Permissions.MembershipsDayPass,
                Permissions.HrSelfService, Permissions.AttendanceClock, Permissions.LeaveRequest)),
            ["Restaurant Manager"] = ("Runs restaurant/bar outlets: menu, tables, staff, approvals, outlet reports", P(
                Permissions.CatalogueView, Permissions.CatalogueManage, Permissions.PricesManage, Permissions.OrganisationView,
                Permissions.PosSell, Permissions.PosVoid, Permissions.PosRefund, Permissions.PosDiscount, Permissions.PosPriceOverride, Permissions.PosPriceLevel, Permissions.PosComplimentary, Permissions.PosRoomCharge,
                Permissions.PosOpenDrawer, Permissions.PosReprint, Permissions.PosQuotations, Permissions.CashSessionOpen, Permissions.CashSessionClose, Permissions.CashSessionViewAll, Permissions.SalesView,
                Permissions.TablesManage, Permissions.TablesLayout, Permissions.KitchenView, Permissions.KitchenBump, Permissions.BarTabs, Permissions.BarWastage,
                Permissions.InventoryView, Permissions.InventoryTransferRequest, Permissions.InventoryCount, Permissions.RequisitionCreate,
                Permissions.HrView, Permissions.RostersManage, Permissions.LeaveApprove, Permissions.HrSelfService, Permissions.AttendanceClock, Permissions.MaintenanceTicketCreate,
                Permissions.CrmView, Permissions.CrmManage, Permissions.PortalView, Permissions.PortalQrManage, Permissions.PaymentsView, Permissions.PaymentsManualVerify, Permissions.ReportsView, Permissions.ReportsExport, Permissions.UsersView, Permissions.IntelligenceView, Permissions.IntelligenceFlags)),
            ["Waiter"] = ("Takes orders at tables and serves", P(Permissions.PosSell, Permissions.TablesManage, Permissions.KitchenView, Permissions.CatalogueView, Permissions.CrmView, Permissions.HrSelfService, Permissions.AttendanceClock, Permissions.LeaveRequest)),
            ["Cashier"] = ("Takes payments, closes bills, runs the drawer", P(Permissions.PosSell, Permissions.PosRoomCharge, Permissions.PosReprint, Permissions.PosDiscount, Permissions.CashSessionOpen, Permissions.CashSessionClose, Permissions.SalesView, Permissions.CatalogueView, Permissions.CrmView, Permissions.HrSelfService, Permissions.AttendanceClock, Permissions.LeaveRequest)),
            ["Chef"] = ("Kitchen display, kitchen stock requests", P(Permissions.KitchenView, Permissions.KitchenBump, Permissions.CatalogueView, Permissions.InventoryView, Permissions.InventoryTransferRequest, Permissions.RequisitionCreate, Permissions.MaintenanceTicketCreate, Permissions.HrSelfService, Permissions.AttendanceClock, Permissions.LeaveRequest)),
            ["Bartender"] = ("Bar sales, tabs, measures and wastage", P(Permissions.PosSell, Permissions.PosRoomCharge, Permissions.BarTabs, Permissions.BarWastage, Permissions.TablesManage, Permissions.KitchenView, Permissions.KitchenBump, Permissions.CashSessionOpen, Permissions.CashSessionClose, Permissions.CatalogueView, Permissions.InventoryView, Permissions.InventoryTransferRequest, Permissions.InventoryCount, Permissions.HrSelfService, Permissions.AttendanceClock, Permissions.LeaveRequest)),
            ["Storekeeper"] = ("Receives, issues, transfers and counts stock", P(
                Permissions.InventoryView, Permissions.InventoryManage, Permissions.InventoryReceive, Permissions.InventoryIssue, Permissions.InventoryAdjust, Permissions.InventoryTransferRequest, Permissions.InventoryTransferApprove,
                Permissions.InventoryTransfer, Permissions.InventoryCount, Permissions.InventoryValuation, Permissions.ProcurementView, Permissions.RequisitionCreate, Permissions.GoodsReceive, Permissions.CatalogueView, Permissions.ReportsView,
                Permissions.MaintenanceTicketCreate, Permissions.HrSelfService, Permissions.AttendanceClock, Permissions.LeaveRequest)),
            ["Procurement Officer"] = ("Suppliers, quotations, purchase orders, GRNs", P(
                Permissions.ProcurementView, Permissions.SuppliersManage, Permissions.RequisitionCreate, Permissions.PurchaseOrderCreate, Permissions.GoodsReceive, Permissions.InventoryView, Permissions.CatalogueView, Permissions.ReportsView,
                Permissions.HrSelfService, Permissions.AttendanceClock, Permissions.LeaveRequest)),
            ["HR Manager"] = ("Employees, attendance, rosters, leave, payroll preparation", P(
                Permissions.HrView, Permissions.EmployeesManage, Permissions.AttendanceManage, Permissions.AttendanceClock, Permissions.RostersManage, Permissions.LeaveRequest, Permissions.LeaveApprove, Permissions.HrSelfService,
                Permissions.PayrollRun, Permissions.PayrollView, Permissions.UsersView, Permissions.UsersManage, Permissions.AnnouncementsManage, Permissions.DevicesManage, Permissions.OrganisationView, Permissions.SecurityIncidents, Permissions.ReportsView, Permissions.ReportsExport, Permissions.OrganisationView)),
            ["Housekeeper"] = ("Room cleaning tasks, inspections, minibar, lost and found, laundry", P(
                Permissions.HousekeepingView, Permissions.HousekeepingTasks, Permissions.HousekeepingAssign, Permissions.HousekeepingInspect, Permissions.HousekeepingMinibar, Permissions.LostFound, Permissions.LaundryManage,
                Permissions.FrontDeskView, Permissions.InventoryView, Permissions.InventoryTransferRequest, Permissions.RequisitionCreate, Permissions.MaintenanceTicketCreate, Permissions.HrSelfService, Permissions.AttendanceClock, Permissions.LeaveRequest)),
            ["Maintenance Officer"] = ("Maintenance tickets, assets, preventive schedules, meter readings", P(
                Permissions.MaintenanceView, Permissions.MaintenanceTicketCreate, Permissions.MaintenanceManage, Permissions.AssetsView, Permissions.AssetsManage, Permissions.MeterReadings,
                Permissions.InventoryView, Permissions.InventoryTransferRequest, Permissions.RequisitionCreate, Permissions.FrontDeskView, Permissions.HrSelfService, Permissions.AttendanceClock, Permissions.LeaveRequest)),
            ["Security Officer"] = ("Visitor and incident logs, audit viewing", P(Permissions.SecurityIncidents, Permissions.SecurityVisitors, Permissions.AuditView, Permissions.MaintenanceTicketCreate, Permissions.FrontDeskView, Permissions.HrSelfService, Permissions.AttendanceClock, Permissions.LeaveRequest)),
            ["Vendor"] = ("Concessionaire: sells in own outlet, own stock and statements only", P(Permissions.PosSell, Permissions.PosReprint, Permissions.CashSessionOpen, Permissions.CashSessionClose, Permissions.SalesView, Permissions.CatalogueView, Permissions.CatalogueManage, Permissions.PricesManage, Permissions.InventoryView, Permissions.InventoryManage, Permissions.InventoryReceive, Permissions.InventoryAdjust, Permissions.InventoryCount, Permissions.VendorPortal, Permissions.ReportsView)),
            ["Auditor"] = ("Read-only access to everything", Permissions.ReadOnly.Append(Permissions.AuditView).Distinct().ToArray()),
            ["Guest"] = ("Guest portal only (Phase 4): own reservations, folio and requests", P()),
        };

    public async Task SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<IdentityDbContext>();
        var config = services.GetRequiredService<IConfiguration>();
        var log = services.GetRequiredService<ILogger<IdentitySeeder>>();

        var existing = await db.Roles.IgnoreQueryFilters().ToDictionaryAsync(r => r.Name, ct);
        foreach (var (name, (description, permissions)) in SystemRoles)
        {
            if (existing.ContainsKey(name)) continue;
            db.Roles.Add(new Role { Name = name, Description = description, IsSystem = true, Permissions = permissions.ToList() });
            log.LogInformation("Seeded role {Role}", name);
        }
        await db.SaveChangesAsync(ct);

        if (!await db.Users.IgnoreQueryFilters().AnyAsync(ct))
        {
            // Sprint 5.4: no built-in password. Without Seed:AdminPassword (set for development, CI and scripted cloud installs) the first
            // visit to the server opens the set-up wizard, where the owner makes their own account.
            var password = config["Seed:AdminPassword"];
            if (string.IsNullOrWhiteSpace(password)) { log.LogInformation("No accounts yet: the set-up wizard creates the owner account."); return; }
            var username = (config["Seed:AdminUsername"] ?? "admin").ToLowerInvariant();
            var owner = await db.Roles.FirstAsync(r => r.Name == "Super Administrator", ct);
            var admin = new User { Username = username, FullName = config["Seed:AdminFullName"] ?? "System Administrator", MustChangePassword = true };
            var hasher = new PasswordHasher<User>();
            admin.PasswordHash = hasher.HashPassword(admin, password);
            if (config["Seed:AdminPin"] is { Length: > 0 } pin) admin.PinHash = hasher.HashPassword(admin, pin);
            admin.Roles.Add(new UserRole { User = admin, Role = owner });
            db.Users.Add(admin);
            await db.SaveChangesAsync(ct);
            log.LogWarning("Seeded administrator '{User}' with the configured password — change it on first login.", username);
        }
    }
}
