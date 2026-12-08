export type RequisitionStatus = 'Draft' | 'Submitted' | 'Approved' | 'Rejected' | 'Ordered' | 'Cancelled'
export type RfqStatus = 'Open' | 'Awarded' | 'Cancelled'
export type OrderStatus = 'Draft' | 'PendingApproval' | 'Approved' | 'PartReceived' | 'Received' | 'Closed' | 'Cancelled' | 'Rejected'
export type InvoiceStatus = 'OnHold' | 'Posted' | 'Rejected'
export type PaymentStatus = 'Pending' | 'Paid' | 'Rejected'

export interface ProcSettings { departments: string[]; approvalLimit: number; quotesRequiredAbove: number; minQuotes: number; tolerancePercent: number; defaultTaxRate: number; budgetControl: 'warn' | 'block' | 'off'; overReceiptPercent: number }
export interface Dashboard { requisitionsToApprove: number; requisitionsToOrder: number; openRfqs: number; ordersToApprove: number; ordersToReceive: number; invoicesOnHold: number; paymentsToApprove: number; awaitingInvoiceValue: number; openOrdersValue: number }
export interface Item { id: string; sku: string; name: string; baseUnit: string; lastCost: number; group: string | null; trackBatches: boolean; trackExpiry: boolean; isActive: boolean }
export interface Account { id: string; code: string; name: string; type: string; subType: string }
export interface DocRef { id: string; number: string; status: string }
export interface BudgetCheck { department: string; year: number; month: number | null; budget: number; committed: number; spent: number; thisDocument: number; remaining: number; usedPercent: number; over: boolean }

export interface ReqLine { id: string; itemId: string | null; description: string; unit: string; qty: number; estimatedUnitCost: number; accountId: string | null; lineTotal: number }
export interface Requisition {
  id: string; number: string; department: string; purpose: string; neededBy: string | null; deliverToLocationId: string | null; status: RequisitionStatus; estimatedTotal: number
  requestedBy: string | null; requestedByName: string; createdAt: string; submittedAt: string | null; decidedByName: string | null; decidedAt: string | null; decisionNote: string | null
  lines: ReqLine[]; budget: BudgetCheck | null; rfqs: DocRef[]; orders: DocRef[]
}

export interface RfqLine { id: string; itemId: string | null; description: string; unit: string; qty: number; accountId: string | null }
export interface Quote { id: string; supplierId: string; supplierName: string; reference: string | null; validUntil: string | null; deliveryDays: number; taxRate: number; subtotal: number; total: number; notes: string | null; complete: boolean; receivedAt: string; lines: { rfqLineId: string; unitPrice: number | null }[] }
export interface Rfq {
  id: string; number: string; requisitionId: string | null; requisitionNumber: string | null; title: string; department: string; closesOn: string | null; deliverToLocationId: string | null
  status: RfqStatus; awardedQuoteId: string | null; orderId: string | null; orderNumber: string | null; awardNote: string | null; cheapestQuoteId: string | null; createdAt: string; lines: RfqLine[]; quotes: Quote[]
}

export interface OrderLine {
  id: string; itemId: string | null; requisitionLineId: string | null; description: string; unit: string; qty: number; unitPrice: number; taxRate: number; accountId: string | null; net: number; tax: number
  qtyReceived: number; qtyReturned: number; qtyInvoiced: number; qtyOutstanding: number; qtyInvoiceable: number; receivedValue: number; invoicedValue: number
}
export interface OrderSummary { id: string; number: string; supplierId: string; supplierName: string; department: string; orderDate: string; expectedDate: string | null; status: OrderStatus; total: number; late: boolean; createdAt: string }
export interface Order {
  id: string; number: string; supplierId: string; supplierName: string; department: string; requisitionId: string | null; requisitionNumber: string | null; rfqId: string | null; rfqNumber: string | null
  orderDate: string; expectedDate: string | null; deliverToLocationId: string | null; status: OrderStatus; subtotal: number; taxTotal: number; total: number; paymentTermsDays: number; terms: string | null
  notes: string | null; singleSourceReason: string | null; approvedByName: string | null; approvedAt: string | null; decisionNote: string | null; submittedBy: string | null; createdAt: string; late: boolean
  lines: OrderLine[]; receipts: DocRef[]; returns: DocRef[]; invoices: DocRef[]; budget: BudgetCheck | null
}
export interface Receipt {
  id: string; number: string; orderId: string; orderNumber: string; supplierId: string; supplierName: string; locationId: string | null; deliveryNote: string | null; notes: string | null; value: number
  receivedAt: string; receivedByName: string
  lines: { id: string; orderLineId: string; itemId: string | null; description: string; unit: string; qtyAccepted: number; qtyRejected: number; rejectReason: string | null; unitCost: number; lot: string | null; expiry: string | null; qtyReturned: number }[]
}
export interface SupplierReturn {
  id: string; number: string; receiptId: string; receiptNumber: string; orderId: string; orderNumber: string; supplierId: string; supplierName: string; reason: string; value: number
  debitNoteAmount: number; debitNoteBillId: string | null; returnedAt: string; returnedByName: string; lines: { orderLineId: string; description: string; unit: string; qty: number; unitCost: number }[]
}
export interface Invoice {
  id: string; number: string; orderId: string; orderNumber: string; supplierId: string; supplierName: string; supplierRef: string; invoiceDate: string; dueDate: string | null
  subtotal: number; taxTotal: number; total: number; matchedValue: number; variance: number; status: InvoiceStatus; holdReasons: string[]; billId: string | null; billNumber: string | null
  verifiedByName: string; verifiedBy: string | null; releasedByName: string | null; releasedAt: string | null; releaseNote: string | null; createdAt: string
  lines: { id: string; orderLineId: string; description: string; qty: number; unitPrice: number; orderPrice: number; taxAmount: number; matchedValue: number }[]
}
export interface Payable { id: string; number: string; supplierId: string; supplierName: string; supplierRef: string | null; billDate: string; dueDate: string; total: number; amountPaid: number; balance: number; status: string; isDebitNote: boolean }
export interface PaymentRequest {
  id: string; number: string; billId: string; billNumber: string; supplierId: string; supplierName: string; amount: number; paidFromAccountId: string; reference: string | null; note: string | null
  status: PaymentStatus; requestedAt: string; requestedBy: string | null; requestedByName: string; decidedAt: string | null; decidedByName: string | null; rejectReason: string | null
}
export interface Budget { id: string; department: string; year: number; month: number | null; amount: number; notes: string | null; committed: number; spent: number; remaining: number; usedPercent: number; over: boolean }
export interface SupplierProfile {
  supplierId: string; code: string; name: string; contactName: string | null; phone: string | null; email: string | null; paymentTermsDays: number; isActive: boolean; balance: number
  categories: string | null; leadTimeDays: number; rating: number; isPreferred: boolean; isBlocked: boolean; blockReason: string | null; notes: string | null
  orders: number; spendThisYear: number; onTimePercent: number | null; averageDeliveryDays: number | null; returnRatePercent: number | null; lastOrderDate: string | null
}
export interface PricePoint { date: string; source: 'Order' | 'Invoice' | 'Quote'; documentNumber: string; supplierId: string; supplierName: string; itemId: string | null; description: string; unit: string; unitPrice: number }
export interface Location { id: string; code: string; name: string; kind: string; isDefault: boolean; isActive: boolean }
