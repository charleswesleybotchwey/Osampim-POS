import type { PriceLevel } from '@/features/catalogue/types'

export type OrderType = 'Retail' | 'DineIn' | 'Takeaway' | 'Delivery' | 'RoomService'
export const ORDER_TYPES: { value: OrderType; label: string }[] = [
  { value: 'Retail', label: 'Counter' }, { value: 'DineIn', label: 'Dine-in' }, { value: 'Takeaway', label: 'Takeaway' }, { value: 'Delivery', label: 'Delivery' }, { value: 'RoomService', label: 'Room service' },
]
export type OrderStatus = 'Open' | 'Held' | 'Closed' | 'Void' | 'Quotation'
export type DiscountType = 'None' | 'Percent' | 'Amount'
export type PaymentMethod = 'Cash' | 'MobileMoney' | 'Card' | 'BankTransfer' | 'RoomCharge' | 'Voucher' | 'CustomerCredit' | 'Complimentary'
export const MOMO_PROVIDERS = ['MTN MoMo', 'Telecel Cash', 'AT Money']

export interface OrderLineDto { id: string; productId: string; sku: string; name: string; station?: string | null; qty: number; unitPrice: number; priceLevel: PriceLevel; modifiersTotal: number; discountType: DiscountType; discountValue: number; discountAmount: number; lineTotal: number; taxExempt: boolean; notes?: string | null; sortOrder: number; isVoided: boolean; voidReason?: string | null; modifiers: { modifierId: string; name: string; priceDelta: number }[] }
export interface PaymentDto { id: string; method: PaymentMethod; amount: number; tendered?: number | null; change?: number | null; status: string; reference?: string | null; provider?: string | null; note?: string | null; receivedAt: string; reversalOfId?: string | null; refundId?: string | null; cashSessionId?: string | null }
export interface RefundDto { id: string; orderId: string; number: string; amount: number; method: PaymentMethod; reason: string; reference?: string | null; refundedAt: string; restockItems: boolean; lines: { orderLineId: string; productId: string; name: string; qty: number; amount: number }[] }
export interface OrderDto {
  id: string; number: string; localNumber?: string | null; branchId: string; outletId: string; type: OrderType; status: OrderStatus; priceLevel: PriceLevel
  customerName?: string | null; tableName?: string | null; covers: number; notes?: string | null
  discountType: DiscountType; discountValue: number; discountReason?: string | null
  subtotal: number; discountAmount: number; serviceChargeRate: number; serviceChargeAmount: number; taxTotal: number; pricesIncludeTax: boolean; total: number
  taxLines: { code: string; name: string; rate: number; amount: number }[]; amountPaid: number; changeDue: number; balance: number
  openedAt: string; closedAt?: string | null; voidReason?: string | null; version: number; lines: OrderLineDto[]; payments: PaymentDto[]
  amountRefunded: number; quoteValidUntil?: string | null; refunds: RefundDto[]
  /** Set when the server received this order by an offline replay. */
  capturedOfflineAt?: string | null
}
export interface OrderSummary { id: string; number: string; localNumber?: string | null; type: OrderType; status: OrderStatus; customerName?: string | null; tableName?: string | null; lineCount: number; total: number; amountPaid: number; openedAt: string; closedAt?: string | null }
export interface ReceiptDto { order: OrderDto; header: string; footer: string; paperWidthMm: number; currency: string }

export interface UpsertLine { id: string; productId: string; qty: number; modifierIds: string[]; notes?: string | null; discountType: DiscountType; discountValue: number; sortOrder: number }
export interface UpsertOrder { outletId?: string | null; localNumber?: string | null; type: OrderType; priceLevel: PriceLevel; customerName?: string | null; tableName?: string | null; covers: number; notes?: string | null; discountType: DiscountType; discountValue: number; discountReason?: string | null; lines: UpsertLine[]; openedAt?: string; version?: number | null; isQuotation?: boolean; quoteValidUntil?: string | null }
export interface RefundRequest { id: string; lines?: { orderLineId: string; qty: number }[] | null; amount?: number | null; method: PaymentMethod; reason: string; reference?: string | null; restockItems: boolean }

export type CashSessionStatus = 'Open' | 'Closed'
export type CashMovementKind = 'PayIn' | 'PayOut'
export interface CashMovementDto { id: string; kind: CashMovementKind; amount: number; reason: string; by?: string | null; at: string }
export interface CashSessionDto { id: string; number: string; branchId: string; outletId: string; terminalId?: string | null; cashierId: string; cashierName: string; status: CashSessionStatus; openingFloat: number; openedAt: string; closedAt?: string | null; cashSales: number; cashRefunds: number; payIns: number; payOuts: number; expectedCash: number; countedCash?: number | null; variance: number; varianceReason?: string | null; notes?: string | null; movements: CashMovementDto[] }
export interface CashSessionReport { session: CashSessionDto; byMethod: { method: PaymentMethod; count: number; amount: number }[]; ordersClosed: number; grossSales: number; discounts: number; serviceCharges: number; taxTotal: number; refunds: number; refundTotal: number; reversals: number; reversalTotal: number; voids: number; voidTotal: number; expectedCash: number; countedCash?: number | null; variance: number }
export interface PaymentRequest { id: string; method: PaymentMethod; amount: number; tendered?: number | null; reference?: string | null; provider?: string | null; note?: string | null; folioId?: string | null }
export interface ChargeableRoom { folioId: string; folioNumber: string; roomNumber: string; guestName: string; departure: string }
