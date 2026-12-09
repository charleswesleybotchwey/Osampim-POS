export type CostingMethod = 'Average' | 'Fifo'
export type LocationKind = 'MainStore' | 'OutletStore' | 'Kitchen' | 'Bar' | 'Housekeeping' | 'Vendor' | 'Other'
export const LOCATION_KINDS: LocationKind[] = ['MainStore', 'OutletStore', 'Kitchen', 'Bar', 'Housekeeping', 'Vendor', 'Other']
export type MovementKind = 'Opening' | 'Receipt' | 'Issue' | 'TransferOut' | 'TransferIn' | 'Sale' | 'SaleReturn' | 'Adjustment' | 'Wastage' | 'Damage' | 'Expiry' | 'Breakage' | 'CountVariance' | 'PurchaseReturn' | 'BranchOut' | 'BranchIn'
export type TransferStatus = 'Requested' | 'Approved' | 'Issued' | 'Received' | 'Rejected' | 'Cancelled'
export type CountStatus = 'Open' | 'Submitted' | 'Posted' | 'Cancelled'

export interface Location { id: string; branchId: string; code: string; name: string; kind: LocationKind; outletId?: string | null; isDefault: boolean; isActive: boolean }
export interface ItemUnit { name: string; factor: number }
export interface ReorderLevel { locationId: string; min: number; reorder: number; max: number }
export interface Item { id: string; sku: string; name: string; group?: string | null; baseUnit: string; costing: CostingMethod; trackBatches: boolean; trackExpiry: boolean; productId?: string | null; barcode?: string | null; lastCost: number; isActive: boolean; units: ItemUnit[]; reorderLevels: ReorderLevel[]; totalQty: number }
export interface StockRow { itemId: string; sku: string; name: string; group?: string | null; baseUnit: string; locationId: string; locationName: string; qty: number; avgCost: number; value: number; min?: number | null; reorder?: number | null; max?: number | null; status: 'ok' | 'low' | 'out' | 'negative' | 'over'; nearestExpiry?: string | null; units: ItemUnit[] }
export interface Movement { id: string; itemId: string; sku: string; itemName: string; baseUnit: string; locationId: string; locationName: string; kind: MovementKind; qty: number; unitCost: number; value: number; balanceAfter: number; lot?: string | null; expiry?: string | null; refType: string; refId: string; refNumber?: string | null; reason?: string | null; at: string }
export interface StockDocument { id: string; number: string; type: 'Receipt' | 'Adjustment'; kind: MovementKind; locationId: string; locationName: string; supplier?: string | null; reference?: string | null; reason?: string | null; notes?: string | null; totalValue: number; postedAt: string; lines: Movement[] }
export interface Alerts { lowStock: StockRow[]; expiring: { itemId: string; sku: string; name: string; locationName: string; lot?: string | null; expiry: string; qty: number; baseUnit: string }[]; negativeCount: number }
export interface TransferLine { id: string; itemId: string; sku: string; itemName: string; baseUnit: string; qtyRequested: number; qtyIssued: number; qtyReceived: number; unitCost: number; note?: string | null }
export interface Transfer { id: string; number: string; fromLocationId: string; fromLocationName: string; toLocationId: string; toLocationName: string; status: TransferStatus; notes?: string | null; requestedAt: string; approvedAt?: string | null; issuedAt?: string | null; receivedAt?: string | null; rejectReason?: string | null; lines: TransferLine[]; fromBranchId?: string; toBranchId?: string; interBranch?: boolean }
export interface CountLine { id: string; itemId: string; sku: string; itemName: string; group?: string | null; baseUnit: string; systemQty: number; countedQty?: number | null; variance?: number | null; unitCost: number; varianceValue?: number | null }
export interface Count { id: string; number: string; locationId: string; locationName: string; group?: string | null; status: CountStatus; notes?: string | null; startedAt: string; submittedAt?: string | null; postedAt?: string | null; varianceValue: number; linesCounted: number; lines: CountLine[] }
export interface Recipe { productId?: string | null; modifierId?: string | null; lines: { itemId: string; sku?: string | null; itemName?: string | null; baseUnit?: string | null; qty: number; yieldPct: number }[] }

/** "26 bottle" → "1 crate 2 bottle" style display using the largest units. */
export function formatQty(qty: number, baseUnit: string, units: ItemUnit[] = []) {
  const n = (v: number) => (Number.isInteger(v) ? String(v) : v.toFixed(2).replace(/\.?0+$/, ''))
  if (qty === 0 || units.length === 0 || qty < 0) return `${n(qty)} ${baseUnit}`
  const big = [...units].sort((a, b) => b.factor - a.factor).find((u) => u.factor > 1 && qty >= u.factor)
  if (!big) return `${n(qty)} ${baseUnit}`
  const whole = Math.floor(qty / big.factor)
  const rest = Math.round((qty - whole * big.factor) * 10000) / 10000
  return `${whole} ${big.name}${rest ? ` ${n(rest)} ${baseUnit}` : ''}`
}
