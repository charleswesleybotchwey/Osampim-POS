namespace Osampim.Shared.Security;

/// <summary>
/// Every permission in the system (see docs/PERMISSIONS.md). Roles are sets of these strings; endpoints require them by name.
/// Single source of truth: the Identity seeder and the front end read the same list. Permissions for later sprints exist
/// already so roles can be configured once; endpoints appear as the modules ship.
/// </summary>
public static class Permissions
{
    public const string ClaimType = "perm";

    // Identity
    public const string UsersView = "identity.users.view";
    public const string UsersManage = "identity.users.manage";
    public const string RolesManage = "identity.roles.manage";

    // Organisation
    public const string OrganisationView = "org.view";
    public const string OrganisationManage = "org.manage";
    public const string TerminalsManage = "org.terminals.manage";
    public const string TaxManage = "org.tax.manage";
    public const string SettingsManage = "org.settings.manage";
    public const string ApprovalLimitsManage = "org.approvals.manage";

    // Catalogue
    public const string CatalogueView = "catalogue.view";
    public const string CatalogueManage = "catalogue.manage";
    public const string PricesManage = "catalogue.prices.manage";

    // Sales / POS / restaurant / bar / kitchen
    public const string PosSell = "sales.sell";
    public const string PosVoid = "sales.void";
    public const string PosRefund = "sales.refund";
    public const string PosDiscount = "sales.discount";
    public const string PosPriceOverride = "sales.price_override";
    public const string PosPriceLevel = "sales.price_level";
    public const string PosComplimentary = "sales.complimentary";
    public const string PosOpenDrawer = "sales.open_drawer";
    public const string PosReprint = "sales.reprint";
    public const string PosCustomerCredit = "sales.customer_credit";
    public const string PosRoomCharge = "sales.room_charge";
    public const string PosQuotations = "sales.quotations";
    public const string CashSessionOpen = "sales.cash_session.open";
    public const string CashSessionClose = "sales.cash_session.close";
    public const string CashSessionViewAll = "sales.cash_session.view_all";
    public const string SalesView = "sales.view";
    public const string TablesManage = "sales.tables.manage";
    public const string TablesLayout = "sales.tables.layout";
    public const string KitchenView = "sales.kitchen.view";
    public const string KitchenBump = "sales.kitchen.bump";
    public const string BarTabs = "sales.bar.tabs";
    public const string BarWastage = "sales.bar.wastage";

    // Inventory
    public const string InventoryView = "inventory.view";
    public const string InventoryManage = "inventory.manage";
    public const string InventoryReceive = "inventory.receive";
    public const string InventoryIssue = "inventory.issue";
    public const string InventoryAdjust = "inventory.adjust";
    public const string InventoryTransferRequest = "inventory.transfer.request";
    public const string InventoryTransferApprove = "inventory.transfer.approve";
    public const string InventoryTransfer = "inventory.transfer";
    public const string InventoryCount = "inventory.count";
    public const string InventoryCountApprove = "inventory.count.approve";
    public const string InventoryValuation = "inventory.valuation";

    // Procurement
    public const string ProcurementView = "procurement.view";
    public const string SuppliersManage = "procurement.suppliers.manage";
    public const string RequisitionCreate = "procurement.requisition.create";
    public const string RequisitionApprove = "procurement.requisition.approve";
    public const string PurchaseOrderCreate = "procurement.po.create";
    public const string PurchaseOrderApprove = "procurement.po.approve";
    public const string GoodsReceive = "procurement.grn";
    public const string SupplierInvoiceVerify = "procurement.invoice.verify";
    public const string SupplierPaymentApprove = "procurement.payment.approve";

    // Front desk
    public const string FrontDeskView = "frontdesk.view";
    public const string RoomsManage = "frontdesk.rooms.manage";
    public const string RatesManage = "frontdesk.rates.manage";
    public const string ReservationsManage = "frontdesk.reservations.manage";
    public const string CheckIn = "frontdesk.checkin";
    public const string CheckOut = "frontdesk.checkout";
    public const string RoomMove = "frontdesk.room_move";
    public const string FolioPost = "frontdesk.folio.post";
    public const string FolioAdjust = "frontdesk.folio.adjust";
    public const string FolioTransfer = "frontdesk.folio.transfer";
    public const string NightAudit = "frontdesk.night_audit";

    // Housekeeping & laundry
    public const string HousekeepingView = "housekeeping.view";
    public const string HousekeepingTasks = "housekeeping.tasks";
    public const string HousekeepingAssign = "housekeeping.assign";
    public const string HousekeepingInspect = "housekeeping.inspect";
    public const string HousekeepingMinibar = "housekeeping.minibar";
    public const string LostFound = "housekeeping.lost_found";
    public const string LaundryManage = "laundry.manage";

    // Maintenance & assets
    public const string MaintenanceView = "maintenance.view";
    public const string MaintenanceTicketCreate = "maintenance.ticket.create";
    public const string MaintenanceManage = "maintenance.manage";
    public const string AssetsView = "assets.view";
    public const string AssetsManage = "assets.manage";
    public const string MeterReadings = "maintenance.meters";

    // Events
    public const string EventsView = "events.view";
    public const string EventsManage = "events.manage";
    public const string EventsQuote = "events.quote";
    public const string EventsSettle = "events.settle";

    // Vendors / tenants
    public const string VendorsView = "vendors.view";
    public const string VendorsManage = "vendors.manage";
    public const string VendorSettle = "vendors.settle";
    public const string VendorUtilities = "vendors.utilities";
    public const string VendorPortal = "vendors.portal";

    // HR & payroll
    public const string HrView = "hr.view";
    public const string EmployeesManage = "hr.employees.manage";
    public const string AttendanceClock = "hr.attendance.clock";
    public const string AttendanceManage = "hr.attendance.manage";
    public const string RostersManage = "hr.rosters.manage";
    public const string LeaveRequest = "hr.leave.request";
    public const string LeaveApprove = "hr.leave.approve";
    public const string HrSelfService = "hr.self";
    public const string AnnouncementsManage = "hr.announcements.manage";
    public const string PayrollRun = "payroll.run";
    public const string PayrollApprove = "payroll.approve";
    public const string PayrollPay = "payroll.pay";
    public const string PayrollView = "payroll.view";

    // Accounting
    public const string AccountingView = "accounting.view";
    public const string ChartManage = "accounting.chart.manage";
    public const string JournalPost = "accounting.journal.post";
    public const string JournalApprove = "accounting.journal.approve";
    public const string PeriodsManage = "accounting.periods.manage";
    public const string BankReconcile = "accounting.bank.reconcile";
    public const string PettyCash = "accounting.petty_cash";
    public const string ExpenseCreate = "accounting.expense.create";
    public const string ExpenseApprove = "accounting.expense.approve";
    public const string BudgetsManage = "accounting.budgets.manage";
    public const string StatementsView = "accounting.statements.view";

    // CRM
    public const string CrmView = "crm.view";
    public const string CrmManage = "crm.manage";
    public const string LoyaltyManage = "crm.loyalty.manage";
    public const string CampaignsSend = "crm.campaigns.send";

    // Online: booking site, QR ordering, channel manager
    public const string PortalView = "portal.view";
    public const string PortalManage = "portal.manage";
    public const string PortalQrManage = "portal.qr.manage";
    public const string PortalEnquiries = "portal.enquiries";

    // Payment gateways and fiscal receipts
    public const string PaymentsView = "payments.view";
    public const string PaymentsManage = "payments.manage";
    public const string PaymentsManualVerify = "payments.manual_verify";
    public const string EInvoiceManage = "payments.einvoice.manage";

    // Security
    public const string SecurityIncidents = "security.incidents";
    public const string SecurityVisitors = "security.visitors";

    // Cloud (Sprint 4.5): owners' dashboards on the cloud hub, adding properties to it, linking this server to it
    public const string CloudView = "cloud.view";
    public const string CloudManage = "cloud.manage";

    // Reporting
    public const string ReportsView = "reports.view";
    public const string ReportsFinancial = "reports.financial";
    public const string ReportsExport = "reports.export";
    public const string ReportsSchedule = "reports.schedule";

    // System
    public const string AuditView = "system.audit.view";
    public const string BackupsManage = "system.backups.manage";
    public const string SyncManage = "system.sync.manage";
    public const string ModulesManage = "system.modules.manage";
    // Sprint 5.1
    public const string MembershipsView = "memberships.view";
    // Sprint 5.2
    public const string IntelligenceView = "intelligence.view";
    public const string IntelligenceManage = "intelligence.manage";
    public const string IntelligenceFlags = "intelligence.flags";
    public const string MembershipsManage = "memberships.manage";
    public const string MembershipsCheckIn = "memberships.checkin";
    // Sprint 5.5: selling one-off facility passes to non-members.
    public const string MembershipsDayPass = "memberships.daypass";
    // Sprint 5.3
    public const string DevicesManage = "devices.manage";
    public const string KeysIssue = "devices.keys";
    public const string AutomationManage = "automation.manage";
    public const string LicenceManage = "system.licence.manage";
    public const string BrandingManage = "system.branding.manage";
    public const string ApiManage = "system.api.manage";
    // Sprint 5.4
    public const string SystemUpdate = "system.update";

    public static IReadOnlyList<string> All { get; } = typeof(Permissions)
        .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
        .Where(f => f.IsLiteral && f.FieldType == typeof(string) && f.Name != nameof(ClaimType))
        .Select(f => (string)f.GetRawConstantValue()!)
        .OrderBy(p => p)
        .ToList();

    /// <summary>All permissions whose last segment is "view" plus report viewing — the read-only set used by the Auditor role.</summary>
    public static IReadOnlyList<string> ReadOnly { get; } = All
        .Where(p => p.EndsWith(".view") || p == ReportsFinancial || p == ReportsExport || p == StatementsView || p == InventoryValuation || p == PayrollView)
        .ToList();
}
