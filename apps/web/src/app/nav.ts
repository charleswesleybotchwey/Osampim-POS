import { LayoutDashboard, Settings, ShoppingCart, BookOpen, Boxes, BarChart3, BedDouble, ChefHat, SprayCan, Landmark, Truck, Users, Clock, UserCircle, Store, Wrench, PartyPopper, HeartHandshake, Globe, WalletCards, Building2, Dumbbell, Sparkles, type LucideIcon } from 'lucide-react'

export interface NavItem {
  to: string
  label: string
  icon: LucideIcon
  permission?: string
  /** show in the phone bottom bar */
  mobile?: boolean
  /** only on the owners' cloud hub (Deployment:Mode = Cloud) */
  hubOnly?: boolean
}

/**
 * Only modules that are implemented and tested appear here (blueprint rule: no placeholder features).
 * Each sprint adds its entry: POS (1.1), Kitchen/Tables (2.3–2.4), Front desk (2.1), Inventory (1.3), Procurement (3.2),
 * HR (3.3), Accounting (3.1), Vendors (3.4), Housekeeping (2.5), Maintenance/Events (3.5), Guests (4.1), Online (4.2), Reports (1.5), Memberships (5.1), Insights (5.2). Sprint 5.3 adds no menu entry: the inbox is the bell at the top, devices and rules are under Settings, room keys under Front desk.
 */
export const NAV: NavItem[] = [
  { to: '/', label: 'Dashboard', icon: LayoutDashboard, mobile: true },
  { to: '/cloud', label: 'All properties', icon: Building2, permission: 'cloud.view', hubOnly: true },
  { to: '/pos', label: 'Sell', icon: ShoppingCart, permission: 'sales.sell', mobile: true },
  { to: '/kitchen', label: 'Kitchen', icon: ChefHat, permission: 'sales.kitchen.view' },
  { to: '/frontdesk', label: 'Front desk', icon: BedDouble, permission: 'frontdesk.view' },
  { to: '/housekeeping', label: 'Housekeeping', icon: SprayCan, permission: 'housekeeping.view', mobile: true },
  { to: '/catalogue', label: 'Catalogue', icon: BookOpen, permission: 'catalogue.view' },
  { to: '/inventory', label: 'Inventory', icon: Boxes, permission: 'inventory.view', mobile: true },
  { to: '/hr', label: 'People', icon: Users, permission: 'hr.view' },
  { to: '/procurement', label: 'Purchasing', icon: Truck, permission: 'procurement.view' },
  { to: '/accounting', label: 'Accounts', icon: Landmark, permission: 'accounting.view' },
  { to: '/crm', label: 'Guests', icon: HeartHandshake, permission: 'crm.view' },
  { to: '/online', label: 'Online', icon: Globe, permission: 'portal.view' },
  { to: '/payments', label: 'Payments', icon: WalletCards, permission: 'payments.view' },
  { to: '/events', label: 'Events', icon: PartyPopper, permission: 'events.view' },
  { to: '/memberships', label: 'Memberships', icon: Dumbbell, permission: 'memberships.view' },
  { to: '/maintenance', label: 'Maintenance', icon: Wrench, permission: 'maintenance.ticket.create' },
  { to: '/vendors', label: 'Vendors', icon: Store, permission: 'vendors.view' },
  { to: '/my-business', label: 'My business', icon: Store, permission: 'vendors.portal' },
  { to: '/clock', label: 'Clock in', icon: Clock, permission: 'hr.attendance.clock' },
  { to: '/me', label: 'My work', icon: UserCircle, permission: 'hr.self' },
  { to: '/insights', label: 'Insights', icon: Sparkles, permission: 'intelligence.view' },
  { to: '/reports', label: 'Reports', icon: BarChart3, permission: 'reports.view', mobile: true },
  { to: '/settings', label: 'Settings', icon: Settings, permission: 'org.view', mobile: true },
]
