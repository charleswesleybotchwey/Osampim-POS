import { createBrowserRouter, Navigate } from 'react-router-dom'
import { AppShell } from '@/components/layout/AppShell'
import { RequireAuth, RequirePermission } from './guards'
import { SetupPage } from '@/features/auth/SetupPage'
import { LoginPage } from '@/features/auth/LoginPage'
import { PinLoginPage } from '@/features/auth/PinLoginPage'
import { DeviceSetupPage } from '@/features/auth/DeviceSetupPage'
import { ChangePasswordPage } from '@/features/auth/ChangePasswordPage'
import { HomePage } from '@/features/dashboard/DashboardPage'
import { SettingsLayout } from '@/features/settings/SettingsLayout'
import { CompanyPage } from '@/features/settings/CompanyPage'
import { OutletsPage } from '@/features/settings/OutletsPage'
import { TerminalsPage } from '@/features/settings/TerminalsPage'
import { TaxesPage } from '@/features/settings/TaxesPage'
import { UsersPage } from '@/features/settings/UsersPage'
import { RolesPage } from '@/features/settings/RolesPage'
import { SystemPage } from '@/features/settings/SystemPage'
import { CatalogueLayout } from '@/features/catalogue/CatalogueLayout'
import { ProductsPage } from '@/features/catalogue/ProductsPage'
import { CategoriesPage } from '@/features/catalogue/CategoriesPage'
import { ModifierGroupsPage } from '@/features/catalogue/ModifierGroupsPage'
import { PosPage } from '@/features/pos/PosPage'
import { KitchenPage } from '@/features/kitchen/KitchenPage'
import { HousekeepingLayout } from '@/features/housekeeping/shared'
import { AccountingLayout } from '@/features/accounting/shared'
import { JournalsPage } from '@/features/accounting/JournalsPage'
import { ChartPage, LedgerPage, PeriodsPage, PostingMapPage, TrialBalancePage } from '@/features/accounting/LedgerPages'
import { PayablesPage, ReceivablesPage } from '@/features/accounting/PartiesPages'
import { BankPage, PettyCashPage } from '@/features/accounting/TreasuryPages'
import { BudgetsPage as AccountingBudgetsPage, CostCentresPage, StatementsPage, YearEndPage } from '@/features/accounting/StatementPages'
import { ProcurementLayout } from '@/features/procurement/shared'
import { RequisitionsPage } from '@/features/procurement/RequisitionsPage'
import { OrdersPage } from '@/features/procurement/OrdersPage'
import { OverviewPage as ProcurementOverviewPage, QuotationsPage } from '@/features/procurement/SourcingPages'
import { InvoicesPage as SupplierInvoicesPage, PaymentsPage as SupplierPaymentsPage, ReceivingPage } from '@/features/procurement/SettlementPages'
import { BudgetsPage, SuppliersPage } from '@/features/procurement/SupplierPages'
import { HrLayout } from '@/features/hr/shared'
import { EmployeesPage } from '@/features/hr/EmployeesPage'
import { AttendancePage, RosterPage } from '@/features/hr/TimePages'
import { LoansPage, PayrollPage } from '@/features/hr/PayPages'
import { AppraisalsPage, LeavePage, MealsPage, SetupPage as HrSetupPage } from '@/features/hr/PeoplePages'
import { ClockPage, MePage } from '@/features/hr/SelfPages'
import { NoticesPage, StaffRequestsRoute } from '@/features/hr/PortalPages'
import { VendorsLayout } from '@/features/vendors/shared'
import { MaintenanceLayout } from '@/features/maintenance/shared'
import { TicketsPage } from '@/features/maintenance/TicketsPage'
import { AssetsPage } from '@/features/maintenance/AssetPages'
import { MetersPage, OverviewPage as MaintenanceOverviewPage, PreventivePage } from '@/features/maintenance/PlanningPages'
import { EventsLayout } from '@/features/events/shared'
import { AssistantPage, FlagsPage, ForecastsPage, InsightsLayout, PricingPage, ScansPage } from '@/features/insights/InsightsPages'
import { AiSettingsPage } from '@/features/insights/AiSettingsPage'
import { DevicesPage } from '@/features/devices/DevicesPage'
import { KeysPage } from '@/features/devices/KeysPage'
import { RulesPage } from '@/features/automation/RulesPage'
import { FieldsPage } from '@/features/automation/FieldsPage'
import { InboxPage } from '@/features/automation/InboxPage'
import { CustomerDisplayPage } from '@/features/pos/CustomerDisplayPage'
import { CheckInPage, MemberPage, MembersPage, MembershipsHome, MembershipsLayout, PlansPage } from '@/features/memberships/MembershipPages'
import { FacilitiesPage } from '@/features/memberships/FacilityPages'
import { CrmLayout } from '@/features/crm/shared'
import { GuestsPage as CrmGuestsPage } from '@/features/crm/GuestsPage'
import { LoyaltyPage } from '@/features/crm/LoyaltyPage'
import { VouchersPage } from '@/features/crm/VouchersPage'
import { FeedbackPage } from '@/features/crm/FeedbackPage'
import { CampaignsPage } from '@/features/crm/CampaignsPage'
import { OnlineLayout } from '@/features/online/shared'
import { BookingsPage as OnlineBookingsPage, EnquiriesPage, OverviewPage as OnlineOverviewPage, GuidePage, QrPage, SitePage } from '@/features/online/OnlinePages'
import { ChannelsPage } from '@/features/online/ChannelsPage'
import { CallbacksPage, ChargesPage, EvatPage, PaymentsLayout, PaymentsOverviewPage, RefundsPage, SettlementsPage } from '@/features/payments/PaymentsPages'
import { BookingsPage, EventsOverviewPage } from '@/features/events/BookingPages'
import { EventCalendarPage, EventSetupPage } from '@/features/events/CalendarSetupPages'
import { MaintenanceHome } from '@/features/maintenance/Home'
import { VendorsPage } from '@/features/vendors/VendorsPage'
import { PerformancePage as VendorPerformancePage, StatementsPage as VendorStatementsPage, UtilitiesPage as VendorUtilitiesPage, VendorPortalPage } from '@/features/vendors/StatementPages'
import { BoardPage } from '@/features/housekeeping/BoardPage'
import { MyRoomsPage } from '@/features/housekeeping/MyRoomsPage'
import { MinibarPage } from '@/features/housekeeping/MinibarPage'
import { LaundryPage } from '@/features/housekeeping/LaundryPage'
import { LinenPage } from '@/features/housekeeping/LinenPage'
import { LostFoundPage } from '@/features/housekeeping/LostFoundPage'
import { SetupPage as HousekeepingSetupPage } from '@/features/housekeeping/SetupPage'
import { HappyHoursPage } from '@/features/catalogue/HappyHoursPage'
import { KitchenReportPage, StaffReportPage } from '@/features/reports/StaffPage'
import { InventoryLayout } from '@/features/inventory/InventoryLayout'
import { StockPage } from '@/features/inventory/StockPage'
import { ReceivePage, AdjustPage, DocumentsPage } from '@/features/inventory/PostingPages'
import { TransfersPage } from '@/features/inventory/TransfersPage'
import { CountsPage } from '@/features/inventory/CountsPage'
import { ItemsPage, RecipesPage, LocationsPage } from '@/features/inventory/SetupPages'
import { SyncPage } from '@/features/sync/SyncPage'
import { FrontDeskLayout } from '@/features/frontdesk/FrontDeskLayout'
import { CalendarPage } from '@/features/frontdesk/CalendarPage'
import { ReservationsPage } from '@/features/frontdesk/ReservationsPage'
import { CorporatesPage, GuestsPage, RatePlansPage, RoomTypesPage, RoomsPage } from '@/features/frontdesk/SetupPages'
import { FrontOfficePage } from '@/features/frontdesk/FrontOfficePage'
import { DayUsePage } from '@/features/frontdesk/DayUsePage'
import { ReturnablesPage } from '@/features/inventory/ReturnablesPage'
import { TaxReturnPage } from '@/features/accounting/TaxReturnPage'
import { CashierPage, NightAuditPage } from '@/features/frontdesk/NightAuditPage'
import { InvoicesPage } from '@/features/frontdesk/InvoicesPage'
import { AlertsPage as CloudAlertsPage, CloudLayout, OverviewPage as CloudOverviewPage, PropertiesPage, SitePage as CloudSitePage } from '@/features/cloud/CloudPages'
import { CloudLinkPage } from '@/features/cloud/LinkPage'
import { GroupReportPage } from '@/features/reports/GroupPage'
import { GuestRequestsPage } from '@/features/frontdesk/GuestStay'
import { FloorPlanPage } from '@/features/settings/FloorPlanPage'
import { LicencePage } from '@/features/platform/LicencePage'
import { BrandingPage } from '@/features/platform/BrandingPage'
import { ApiPage } from '@/features/platform/ApiPage'
import { TipsReportPage } from '@/features/reports/TipsPage'
import { ReportsLayout } from '@/features/reports/shared'
import { SalesReportPage } from '@/features/reports/SalesPage'
import { ProductsReportPage } from '@/features/reports/ProductsPage'
import { CashiersReportPage } from '@/features/reports/CashiersPage'
import { StockMovementReportPage, StockValueReportPage } from '@/features/reports/StockPages'

export const router = createBrowserRouter([
  { path: '/login', element: <LoginPage /> },
  { path: '/setup', element: <SetupPage /> },
  { path: '/pin', element: <PinLoginPage /> },
  { path: '/device-setup', element: <DeviceSetupPage /> },
  { path: '/display', element: <CustomerDisplayPage /> },
  {
    element: <RequireAuth />,
    children: [
      { path: '/change-password', element: <ChangePasswordPage /> },
      { element: <RequirePermission permission="sales.sell" />, children: [{ path: '/pos', element: <PosPage /> }] },
      { element: <RequirePermission permission="sales.kitchen.view" />, children: [{ path: '/kitchen', element: <KitchenPage /> }] },
      {
        element: <AppShell />,
        children: [
          { path: '/', element: <HomePage /> },
          { path: '/sync', element: <SyncPage /> },
          { path: '/inbox', element: <InboxPage /> },
          {
            element: <RequirePermission permission="cloud.view" />,
            children: [
              {
                path: '/cloud',
                element: <CloudLayout />,
                children: [
                  { index: true, element: <Navigate to="overview" replace /> },
                  { path: 'overview', element: <CloudOverviewPage /> },
                  { path: 'alerts', element: <CloudAlertsPage /> },
                  { path: 'sites/:id', element: <CloudSitePage /> },
                  { element: <RequirePermission permission="cloud.manage" />, children: [{ path: 'properties', element: <PropertiesPage /> }] },
                ],
              },
            ],
          },
          {
            element: <RequirePermission permission="inventory.view" />,
            children: [
              {
                path: '/inventory',
                element: <InventoryLayout />,
                children: [
                  { index: true, element: <Navigate to="stock" replace /> },
                  { path: 'stock', element: <StockPage /> },
                  { path: 'receive', element: <ReceivePage /> },
                  { path: 'adjust', element: <AdjustPage /> },
                  { path: 'transfers', element: <TransfersPage /> },
                  { path: 'counts', element: <CountsPage /> },
                  { path: 'documents', element: <DocumentsPage /> },
                  { path: 'items', element: <ItemsPage /> },
                  { path: 'recipes', element: <RecipesPage /> },
                  { path: 'locations', element: <LocationsPage /> },
                  { path: 'returnables', element: <ReturnablesPage /> },
                ],
              },
            ],
          },
          {
            element: <RequirePermission permission="frontdesk.view" />,
            children: [
              {
                path: '/frontdesk',
                element: <FrontDeskLayout />,
                children: [
                  { index: true, element: <Navigate to="office" replace /> },
                  { path: 'office', element: <FrontOfficePage /> },
                  { path: 'requests', element: <GuestRequestsPage /> },
                  { path: 'calendar', element: <CalendarPage /> },
                  { path: 'invoices', element: <InvoicesPage /> },
                  { path: 'night-audit', element: <NightAuditPage /> },
                  { path: 'cashier', element: <CashierPage /> },
                  { path: 'day-use', element: <DayUsePage /> },
                  { path: 'reservations', element: <ReservationsPage /> },
                  { path: 'rooms', element: <RoomsPage /> },
                  { path: 'room-types', element: <RoomTypesPage /> },
                  { path: 'rates', element: <RatePlansPage /> },
                  { path: 'corporates', element: <CorporatesPage /> },
                  { path: 'guests', element: <GuestsPage /> },
                  { element: <RequirePermission permission="devices.keys" />, children: [{ path: 'keys', element: <KeysPage /> }] },
                ],
              },
            ],
          },
          {
            element: <RequirePermission permission="accounting.view" />,
            children: [
              {
                path: '/accounting',
                element: <AccountingLayout />,
                children: [
                  { index: true, element: <Navigate to="journals" replace /> },
                  { path: 'journals', element: <JournalsPage /> },
                  { path: 'chart', element: <ChartPage /> },
                  { path: 'ledger', element: <LedgerPage /> },
                  { path: 'trial-balance', element: <TrialBalancePage /> },
                  { path: 'tax-return', element: <TaxReturnPage /> },
                  { path: 'payables', element: <PayablesPage /> },
                  { path: 'receivables', element: <ReceivablesPage /> },
                  { element: <RequirePermission permission="accounting.petty_cash" />, children: [{ path: 'petty-cash', element: <PettyCashPage /> }] },
                  { element: <RequirePermission permission="accounting.bank.reconcile" />, children: [{ path: 'bank', element: <BankPage /> }] },
                  { path: 'periods', element: <PeriodsPage /> },
                  { path: 'posting-map', element: <PostingMapPage /> },
                  { path: 'cost-centres', element: <CostCentresPage /> },
                  { element: <RequirePermission permission="accounting.statements.view" />, children: [{ path: 'statements', element: <StatementsPage /> }, { path: 'budgets', element: <AccountingBudgetsPage /> }] },
                  { element: <RequirePermission permission="accounting.periods.manage" />, children: [{ path: 'year-end', element: <YearEndPage /> }] },
                ],
              },
            ],
          },
          {
            element: <RequirePermission permission="procurement.view" />,
            children: [
              {
                path: '/procurement',
                element: <ProcurementLayout />,
                children: [
                  { index: true, element: <Navigate to="overview" replace /> },
                  { path: 'overview', element: <ProcurementOverviewPage /> },
                  { path: 'requisitions', element: <RequisitionsPage /> },
                  { path: 'quotations', element: <QuotationsPage /> },
                  { path: 'orders', element: <OrdersPage /> },
                  { path: 'receiving', element: <ReceivingPage /> },
                  { path: 'invoices', element: <SupplierInvoicesPage /> },
                  { path: 'payments', element: <SupplierPaymentsPage /> },
                  { path: 'suppliers', element: <SuppliersPage /> },
                  { path: 'budgets', element: <BudgetsPage /> },
                ],
              },
            ],
          },
          {
            element: <RequirePermission permission="hr.view" />,
            children: [
              {
                path: '/hr',
                element: <HrLayout />,
                children: [
                  { index: true, element: <Navigate to="employees" replace /> },
                  { path: 'employees', element: <EmployeesPage /> },
                  { path: 'attendance', element: <AttendancePage /> },
                  { path: 'roster', element: <RosterPage /> },
                  { path: 'leave', element: <LeavePage /> },
                  { element: <RequirePermission permission="payroll.view" />, children: [{ path: 'payroll', element: <PayrollPage /> }, { path: 'loans', element: <LoansPage /> }] },
                  { path: 'meals', element: <MealsPage /> },
                  { element: <RequirePermission permission="hr.employees.manage" />, children: [{ path: 'appraisals', element: <AppraisalsPage /> }] },
                  { element: <RequirePermission permission="hr.announcements.manage" />, children: [{ path: 'notices', element: <NoticesPage /> }] },
                  { path: 'requests', element: <StaffRequestsRoute /> },
                  { path: 'setup', element: <HrSetupPage /> },
                ],
              },
            ],
          },
          { element: <RequirePermission permission="hr.attendance.clock" />, children: [{ path: '/clock', element: <ClockPage /> }] },
          { element: <RequirePermission permission="hr.self" />, children: [{ path: '/me', element: <MePage /> }] },
          {
            element: <RequirePermission permission="vendors.view" />,
            children: [
              {
                path: '/vendors',
                element: <VendorsLayout />,
                children: [
                  { index: true, element: <Navigate to="list" replace /> },
                  { path: 'list', element: <VendorsPage /> },
                  { path: 'statements', element: <VendorStatementsPage /> },
                  { path: 'utilities', element: <VendorUtilitiesPage /> },
                  { path: 'performance', element: <VendorPerformancePage /> },
                ],
              },
            ],
          },
          { element: <RequirePermission permission="vendors.portal" />, children: [{ path: '/my-business', element: <VendorPortalPage /> }] },
          {
            element: <RequirePermission permission="maintenance.ticket.create" />,
            children: [
              {
                path: '/maintenance',
                element: <MaintenanceLayout />,
                children: [
                  { index: true, element: <MaintenanceHome /> },
                  { path: 'tickets', element: <TicketsPage /> },
                  { element: <RequirePermission permission="maintenance.view" />, children: [
                    { path: 'overview', element: <MaintenanceOverviewPage /> },
                    { path: 'preventive', element: <PreventivePage /> },
                    { path: 'meters', element: <MetersPage /> },
                  ] },
                  { element: <RequirePermission permission="assets.view" />, children: [{ path: 'assets', element: <AssetsPage /> }] },
                ],
              },
            ],
          },
          {
            element: <RequirePermission permission="crm.view" />,
            children: [
              {
                path: '/crm',
                element: <CrmLayout />,
                children: [
                  { index: true, element: <Navigate to="guests" replace /> },
                  { path: 'guests', element: <CrmGuestsPage /> },
                  { path: 'loyalty', element: <LoyaltyPage /> },
                  { path: 'vouchers', element: <VouchersPage /> },
                  { path: 'feedback', element: <FeedbackPage /> },
                  { element: <RequirePermission permission="crm.campaigns.send" />, children: [{ path: 'campaigns', element: <CampaignsPage /> }] },
                ],
              },
            ],
          },
          {
            element: <RequirePermission permission="portal.view" />,
            children: [
              {
                path: '/online',
                element: <OnlineLayout />,
                children: [
                  { index: true, element: <Navigate to="overview" replace /> },
                  { path: 'overview', element: <OnlineOverviewPage /> },
                  { path: 'bookings', element: <OnlineBookingsPage /> },
                  { path: 'site', element: <SitePage /> },
                  { path: 'guide', element: <GuidePage /> },
                  { element: <RequirePermission permission="portal.enquiries" />, children: [{ path: 'enquiries', element: <EnquiriesPage /> }] },
                  { element: <RequirePermission permission="portal.qr.manage" />, children: [{ path: 'qr', element: <QrPage /> }] },
                  { element: <RequirePermission permission="portal.manage" />, children: [{ path: 'channels', element: <ChannelsPage /> }] },
                ],
              },
            ],
          },
          {
            element: <RequirePermission permission="payments.view" />,
            children: [
              {
                path: '/payments',
                element: <PaymentsLayout />,
                children: [
                  { index: true, element: <Navigate to="overview" replace /> },
                  { path: 'overview', element: <PaymentsOverviewPage /> },
                  { path: 'charges', element: <ChargesPage /> },
                  { path: 'refunds', element: <RefundsPage /> },
                  { path: 'settlements', element: <SettlementsPage /> },
                  { path: 'evat', element: <EvatPage /> },
                  { element: <RequirePermission permission="payments.manage" />, children: [{ path: 'callbacks', element: <CallbacksPage /> }] },
                ],
              },
            ],
          },
          {
            element: <RequirePermission permission="events.view" />,
            children: [
              {
                path: '/events',
                element: <EventsLayout />,
                children: [
                  { index: true, element: <Navigate to="overview" replace /> },
                  { path: 'overview', element: <EventsOverviewPage /> },
                  { path: 'bookings', element: <BookingsPage /> },
                  { path: 'calendar', element: <EventCalendarPage /> },
                  { path: 'setup', element: <EventSetupPage /> },
                ],
              },
            ],
          },
          {
            element: <RequirePermission permission="intelligence.view" />,
            children: [
              {
                path: '/insights',
                element: <InsightsLayout />,
                children: [
                  { index: true, element: <Navigate to="assistant" replace /> },
                  { path: 'assistant', element: <AssistantPage /> },
                  { path: 'forecasts', element: <ForecastsPage /> },
                  { path: 'pricing', element: <PricingPage /> },
                  { element: <RequirePermission permission="intelligence.flags" />, children: [{ path: 'flags', element: <FlagsPage /> }] },
                  { element: <RequirePermission permission="accounting.expense.create" />, children: [{ path: 'scans', element: <ScansPage /> }] },
                ],
              },
            ],
          },
          {
            element: <RequirePermission permission="memberships.view|memberships.checkin|memberships.daypass" />,
            children: [
              {
                path: '/memberships',
                element: <MembershipsLayout />,
                children: [
                  { index: true, element: <MembershipsHome /> },
                  { path: 'check-in', element: <CheckInPage /> },
                  {
                    element: <RequirePermission permission="memberships.view" />,
                    children: [
                      { path: 'members', element: <MembersPage /> },
                      { path: 'members/:id', element: <MemberPage /> },
                      { path: 'plans', element: <PlansPage /> },
                      { path: 'facilities', element: <FacilitiesPage /> },
                    ],
                  },
                ],
              },
            ],
          },
          {
            element: <RequirePermission permission="housekeeping.view" />,
            children: [
              {
                path: '/housekeeping',
                element: <HousekeepingLayout />,
                children: [
                  { index: true, element: <Navigate to="rooms" replace /> },
                  { path: 'rooms', element: <BoardPage /> },
                  { path: 'my', element: <MyRoomsPage /> },
                  { path: 'minibar', element: <MinibarPage /> },
                  { path: 'laundry', element: <LaundryPage /> },
                  { path: 'linen', element: <LinenPage /> },
                  { path: 'lost-found', element: <LostFoundPage /> },
                  { path: 'setup', element: <HousekeepingSetupPage /> },
                ],
              },
            ],
          },
          {
            element: <RequirePermission permission="reports.view" />,
            children: [
              {
                path: '/reports',
                element: <ReportsLayout />,
                children: [
                  { index: true, element: <Navigate to="sales" replace /> },
                  { path: 'group', element: <GroupReportPage /> },
                  { path: 'sales', element: <SalesReportPage /> },
                  { path: 'products', element: <ProductsReportPage /> },
                  { path: 'cashiers', element: <CashiersReportPage /> },
                  { path: 'tips', element: <TipsReportPage /> },
                  { path: 'staff', element: <StaffReportPage /> },
                  { path: 'kitchen', element: <KitchenReportPage /> },
                  { element: <RequirePermission permission="inventory.valuation" />, children: [
                    { path: 'stock-value', element: <StockValueReportPage /> },
                    { path: 'stock-movement', element: <StockMovementReportPage /> },
                  ] },
                ],
              },
            ],
          },
          {
            element: <RequirePermission permission="catalogue.view" />,
            children: [
              {
                path: '/catalogue',
                element: <CatalogueLayout />,
                children: [
                  { index: true, element: <Navigate to="products" replace /> },
                  { path: 'products', element: <ProductsPage /> },
                  { path: 'categories', element: <CategoriesPage /> },
                  { path: 'modifiers', element: <ModifierGroupsPage /> },
                  { path: 'happy-hours', element: <HappyHoursPage /> },
                ],
              },
            ],
          },
          {
            element: <RequirePermission permission="org.view" />,
            children: [
              {
                path: '/settings',
                element: <SettingsLayout />,
                children: [
                  { index: true, element: <Navigate to="company" replace /> },
                  { path: 'company', element: <CompanyPage /> },
                  { path: 'outlets', element: <OutletsPage /> },
                  { path: 'terminals', element: <TerminalsPage /> },
                  { path: 'floor-plans', element: <FloorPlanPage /> },
                  { path: 'taxes', element: <TaxesPage /> },
                  { path: 'users', element: <UsersPage /> },
                  { path: 'roles', element: <RolesPage /> },
                  { path: 'system', element: <SystemPage /> },
                  { element: <RequirePermission permission="cloud.manage" />, children: [{ path: 'cloud', element: <CloudLinkPage /> }] },
                  { path: 'licence', element: <LicencePage /> },
                  { element: <RequirePermission permission="system.branding.manage" />, children: [{ path: 'branding', element: <BrandingPage /> }] },
                  { element: <RequirePermission permission="system.api.manage" />, children: [{ path: 'api', element: <ApiPage /> }] },
                  { element: <RequirePermission permission="intelligence.manage" />, children: [{ path: 'ai', element: <AiSettingsPage /> }] },
                  { element: <RequirePermission permission="devices.manage" />, children: [{ path: 'devices', element: <DevicesPage /> }] },
                  { element: <RequirePermission permission="automation.manage" />, children: [{ path: 'rules', element: <RulesPage /> }, { path: 'fields', element: <FieldsPage /> }] },
                ],
              },
            ],
          },
        ],
      },
    ],
  },
  { path: '*', element: <Navigate to="/" replace /> },
])
