import type { PriceLevel } from '@/features/catalogue/types'

export type OrderType = 'Retail' | 'DineIn' | 'Takeaway' | 'Delivery' | 'RoomService' | 'Tab'
export const ORDER_TYPES: { value: OrderType; label: string }[] = [
  { value: 'Retail', label: 'Counter' }, { value: 'DineIn', label: 'Dine-in' }, { value: 'Takeaway', label: 'Takeaway' }, { value: 'Delivery', label: 'Delivery' }, { value: 'RoomService', label: 'Room service' }, { value: 'Tab', label: 'Bar tab' },
]
export type OrderStatus = 'Open' | 'Held' | 'Closed' | 'Void' | 'Quotation' | 'Merged'
export type DeliveryStatus = 'None' | 'Pending' | 'Dispatched' | 'Delivered'
export type DiscountType = 'None' | 'Percent' | 'Amount'
export type PaymentMethod = 'Cash' | 'MobileMoney' | 'Card' | 'BankTransfer' | 'RoomCharge' | 'Voucher' | 'CustomerCredit' | 'Complimentary' | 'Points'
export const MOMO_PROVIDERS = ['MTN MoMo', 'Telecel Cash', 'AT Money']

export interface OrderLineDto { id: string; productId: string; sku: string; name: string; station?: string | null; qty: number; unitPrice: number; priceLevel: PriceLevel; modifiersTotal: number; discountType: DiscountType; discountValue: number; discountAmount: number; lineTotal: number; taxExempt: boolean; notes?: string | null; sortOrder: number; isVoided: boolean; voidReason?: string | null; modifiers: { modifierId: string; name: string; priceDelta: number }[]; sentQty?: number; promoName?: string | null; compReason?: string | null }
export interface PaymentDto { id: string; method: PaymentMethod; amount: number; tendered?: number | null; change?: number | null; status: string; reference?: string | null; provider?: string | null; note?: string | null; receivedAt: string; reversalOfId?: string | null; refundId?: string | null; cashSessionId?: string | null; tip?: number; gatewayChargeId?: string | null }
export interface RefundDto { id: string; orderId: string; number: string; amount: number; method: PaymentMethod; reason: string; reference?: string | null; refundedAt: string; restockItems: boolean; lines: { orderLineId: string; productId: string; name: string; qty: number; amount: number }[] }
export interface OrderDto {
  id: string; number: string; localNumber?: string | null; branchId: string; outletId: string; type: OrderType; status: OrderStatus; priceLevel: PriceLevel
  customerName?: string | null; customerId?: string | null; couponCode?: string | null; tableName?: string | null; covers: number; notes?: string | null
  discountType: DiscountType; discountValue: number; discountReason?: string | null
  subtotal: number; discountAmount: number; serviceChargeRate: number; serviceChargeAmount: number; taxTotal: number; pricesIncludeTax: boolean; total: number
  taxLines: { code: string; name: string; rate: number; amount: number }[]; amountPaid: number; changeDue: number; balance: number
  openedAt: string; closedAt?: string | null; voidReason?: string | null; version: number; lines: OrderLineDto[]; payments: PaymentDto[]
  amountRefunded: number; quoteValidUntil?: string | null; refunds: RefundDto[]
  /** Set when the server received this order by an offline replay. */
  capturedOfflineAt?: string | null
  tableId?: string | null; waiterId?: string | null; customerPhone?: string | null; deliveryAddress?: string | null; deliveryStatus?: DeliveryStatus
  riderName?: string | null; roomNumber?: string | null; billPrintedAt?: string | null; tipTotal?: number; mergedIntoId?: string | null
  tabLimit?: number | null
}
export interface OrderSummary { id: string; number: string; localNumber?: string | null; type: OrderType; status: OrderStatus; customerName?: string | null; tableName?: string | null; lineCount: number; total: number; amountPaid: number; openedAt: string; closedAt?: string | null; tableId?: string | null; waiterId?: string | null; deliveryStatus?: DeliveryStatus; customerPhone?: string | null; outletId?: string | null }
export interface ReceiptDto { order: OrderDto; header: string; footer: string; paperWidthMm: number; currency: string; fiscal?: import('@/features/payments/types').FiscalStamp | null; cashierName?: string | null }

export interface UpsertLine { id: string; productId: string; qty: number; modifierIds: string[]; notes?: string | null; discountType: DiscountType; discountValue: number; sortOrder: number; isVoided?: boolean; voidReason?: string | null }
export interface UpsertOrder { outletId?: string | null; localNumber?: string | null; type: OrderType; priceLevel: PriceLevel; customerName?: string | null; tableName?: string | null; covers: number; notes?: string | null; discountType: DiscountType; discountValue: number; discountReason?: string | null; lines: UpsertLine[]; openedAt?: string; version?: number | null; isQuotation?: boolean; quoteValidUntil?: string | null; tableId?: string | null; waiterId?: string | null; customerPhone?: string | null; deliveryAddress?: string | null; roomNumber?: string | null; tabLimit?: number | null; customerId?: string | null; couponCode?: string | null }
export interface RefundRequest { id: string; lines?: { orderLineId: string; qty: number }[] | null; amount?: number | null; method: PaymentMethod; reason: string; reference?: string | null; restockItems: boolean; gatewayChargeId?: string | null }

export type CashSessionStatus = 'Open' | 'Closed'
export type CashMovementKind = 'PayIn' | 'PayOut'
export interface CashMovementDto { id: string; kind: CashMovementKind; amount: number; reason: string; by?: string | null; at: string }
export interface CashSessionDto { id: string; number: string; branchId: string; outletId: string; terminalId?: string | null; cashierId: string; cashierName: string; status: CashSessionStatus; openingFloat: number; openedAt: string; closedAt?: string | null; cashSales: number; cashRefunds: number; payIns: number; payOuts: number; expectedCash: number; countedCash?: number | null; variance: number; varianceReason?: string | null; notes?: string | null; movements: CashMovementDto[] }
export interface CashSessionReport { session: CashSessionDto; byMethod: { method: PaymentMethod; count: number; amount: number }[]; ordersClosed: number; grossSales: number; discounts: number; serviceCharges: number; taxTotal: number; refunds: number; refundTotal: number; reversals: number; reversalTotal: number; voids: number; voidTotal: number; expectedCash: number; countedCash?: number | null; variance: number }
export interface PaymentRequest { id: string; method: PaymentMethod; amount: number; tendered?: number | null; reference?: string | null; provider?: string | null; note?: string | null; folioId?: string | null; tip?: number; gatewayChargeId?: string | null }
export interface ChargeableRoom { folioId: string; folioNumber: string; roomNumber: string; guestName: string; departure: string }

export type TableShape = 'Square' | 'Round' | 'Rectangle'
export type TableState = 'Free' | 'Occupied' | 'Bill' | 'Dirty'
export interface Area { id: string; outletId: string; name: string; sortOrder: number; isActive: boolean }
export interface DiningTable { id: string; outletId: string; areaId: string; name: string; seats: number; shape: TableShape; x: number; y: number; width: number; height: number; waiterId?: string | null; waiterName?: string | null; needsClearing: boolean; isActive: boolean }
export interface FloorPlan { outletId: string; areas: Area[]; tables: DiningTable[] }
export interface TableBill { orderId: string; number: string; total: number; balance: number; covers: number; openedAt: string; waiterId?: string | null; waiterName?: string | null; billPrinted: boolean; version: number }
export interface TableStatus { tableId: string; name: string; areaId: string; seats: number; state: TableState; waiterId?: string | null; waiterName?: string | null; covers: number; total: number; seatedAt?: string | null; bills: TableBill[] }
export interface Waiter { id: string; name: string }
