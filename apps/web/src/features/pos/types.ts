import type { PriceLevel } from '@/features/catalogue/types'

export type OrderType = 'Retail' | 'DineIn' | 'Takeaway' | 'Delivery' | 'RoomService'
export const ORDER_TYPES: { value: OrderType; label: string }[] = [
  { value: 'Retail', label: 'Counter' }, { value: 'DineIn', label: 'Dine-in' }, { value: 'Takeaway', label: 'Takeaway' }, { value: 'Delivery', label: 'Delivery' }, { value: 'RoomService', label: 'Room service' },
]
export type OrderStatus = 'Open' | 'Held' | 'Closed' | 'Void'
export type DiscountType = 'None' | 'Percent' | 'Amount'
export type PaymentMethod = 'Cash' | 'MobileMoney' | 'Card' | 'BankTransfer' | 'RoomCharge' | 'Voucher' | 'CustomerCredit' | 'Complimentary'
export const MOMO_PROVIDERS = ['MTN MoMo', 'Telecel Cash', 'AT Money']

export interface OrderLineDto { id: string; productId: string; sku: string; name: string; station?: string | null; qty: number; unitPrice: number; priceLevel: PriceLevel; modifiersTotal: number; discountType: DiscountType; discountValue: number; discountAmount: number; lineTotal: number; taxExempt: boolean; notes?: string | null; sortOrder: number; isVoided: boolean; voidReason?: string | null; modifiers: { modifierId: string; name: string; priceDelta: number }[] }
export interface PaymentDto { id: string; method: PaymentMethod; amount: number; tendered?: number | null; change?: number | null; status: string; reference?: string | null; provider?: string | null; note?: string | null; receivedAt: string }
export interface OrderDto {
  id: string; number: string; localNumber?: string | null; branchId: string; outletId: string; type: OrderType; status: OrderStatus; priceLevel: PriceLevel
  customerName?: string | null; tableName?: string | null; covers: number; notes?: string | null
  discountType: DiscountType; discountValue: number; discountReason?: string | null
  subtotal: number; discountAmount: number; serviceChargeRate: number; serviceChargeAmount: number; taxTotal: number; pricesIncludeTax: boolean; total: number
  taxLines: { code: string; name: string; rate: number; amount: number }[]; amountPaid: number; changeDue: number; balance: number
  openedAt: string; closedAt?: string | null; voidReason?: string | null; version: number; lines: OrderLineDto[]; payments: PaymentDto[]
}
export interface OrderSummary { id: string; number: string; localNumber?: string | null; type: OrderType; status: OrderStatus; customerName?: string | null; tableName?: string | null; lineCount: number; total: number; amountPaid: number; openedAt: string; closedAt?: string | null }
export interface ReceiptDto { order: OrderDto; header: string; footer: string; paperWidthMm: number; currency: string }

export interface UpsertLine { id: string; productId: string; qty: number; modifierIds: string[]; notes?: string | null; discountType: DiscountType; discountValue: number; sortOrder: number }
export interface UpsertOrder { outletId?: string | null; localNumber?: string | null; type: OrderType; priceLevel: PriceLevel; customerName?: string | null; tableName?: string | null; covers: number; notes?: string | null; discountType: DiscountType; discountValue: number; discountReason?: string | null; lines: UpsertLine[]; openedAt?: string; version?: number | null }
export interface PaymentRequest { id: string; method: PaymentMethod; amount: number; tendered?: number | null; reference?: string | null; provider?: string | null; note?: string | null }
