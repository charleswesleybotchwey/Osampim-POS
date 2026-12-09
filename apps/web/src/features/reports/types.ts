import type { PaymentMethod } from '@/features/pos/types'

export interface SalesGroupRow { key: string; label: string; bills: number; netSales: number; total: number }
export interface SalesSummary {
  from: string; to: string; outletId?: string | null
  bills: number; covers: number; grossSales: number; discounts: number; netSales: number; serviceCharge: number; tax: number; total: number; averageBill: number; offlineBills: number
  refunds: number; refundTotal: number; voids: number; voidTotal: number; complimentary: number
  taxLines: { code: string; name: string; amount: number }[]
  payments: { method: PaymentMethod; count: number; received: number; returned: number; net: number }[]
  days: { day: string; bills: number; netSales: number; total: number }[]
  hours: { hour: number; bills: number; total: number }[]
  outlets: SalesGroupRow[]; orderTypes: SalesGroupRow[]; categories: SalesGroupRow[]
}
export interface ProductSalesRow { productId: string; sku: string; name: string; categoryId: string; categoryName: string; isActive: boolean; qty: number; bills: number; grossSales: number; discounts: number; netSales: number; tax: number; refundedQty: number; refundedAmount: number }
export interface ProductSales { from: string; to: string; rows: ProductSalesRow[] }
export interface CashierRow { userId: string; name: string; bills: number; netSales: number; total: number; averageBill: number; discounts: number; voids: number; voidTotal: number; refunds: number; refundTotal: number; complimentary: number; sessions: number; cashVariance: number }
export interface CashierReport { from: string; to: string; rows: CashierRow[] }
export interface CostOfSales { from: string; to: string; totalCost: number; stockIssued: number; products: { productId: string; qty: number; cost: number }[] }
export interface QtyValue { qty: number; value: number }
export interface StockMovementRow { itemId: string; sku: string; name: string; group?: string | null; baseUnit: string; opening: QtyValue; received: QtyValue; transferIn: QtyValue; transferOut: QtyValue; sold: QtyValue; returned: QtyValue; adjusted: QtyValue; wasted: QtyValue; closing: QtyValue }
export interface StockMovementSummary { from: string; to: string; rows: StockMovementRow[] }
export interface ValuationItem { itemId: string; sku: string; name: string; group?: string | null; baseUnit: string; locationId: string; locationName: string; qty: number; avgCost: number; value: number }
export interface Valuation { total: number; byLocation: { locationId: string; locationName: string; items: number; value: number }[]; items: ValuationItem[] }

export const METHOD_LABEL: Record<PaymentMethod, string> = { Cash: 'Cash', MobileMoney: 'Mobile money', Card: 'Card', BankTransfer: 'Bank transfer', RoomCharge: 'Room charge', Voucher: 'Voucher', CustomerCredit: 'Customer credit', Complimentary: 'Complimentary', Points: 'Loyalty points' }
