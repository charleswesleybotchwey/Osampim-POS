/** Payment gateways (Paystack, Hubtel, simulator) and GRA E-VAT — Sprint 4.3. */
export type ChargeStatus = 'Pending' | 'Succeeded' | 'Failed' | 'Expired' | 'Refunded' | 'PartRefunded'
export type ChargePurpose = 'Order' | 'Deposit' | 'Folio' | 'OnlineBooking' | 'Event' | 'Invoice' | 'GuestFolio' | 'Membership'
export type ChargeChannel = 'MobileMoney' | 'Link'

export interface GatewayStatus { enabled: boolean; provider: string; mobileMoney: boolean; paymentLinks: boolean; refunds: boolean; networks: string[]; manualMoMoAllowed: boolean; evatMode: string }

export interface Charge {
  id: string; provider: string; channel: ChargeChannel; network?: string | null; phoneMasked?: string | null; amount: number; currency: string
  purpose: ChargePurpose; purposeId: string; purposeRef: string; status: ChargeStatus; message?: string | null; checkoutUrl?: string | null
  providerReference?: string | null; fee: number; createdAt: string; paidAt?: string | null; claimedBy?: string | null; refunded: number; needsOtp: boolean
}

export interface PaymentsOverview {
  provider?: string | null; refunds: boolean; evatMode: string; paidToday: number; collectedToday: number; pending: number; unapplied: number; unappliedAmount: number
  refundsToFinish: number; unsettled: number; unsettledGross: number; unsettledFees: number; invoicesWaiting: number; invoicesSignedToday: number
}

export interface GatewayRefund {
  id: string; chargeId: string; provider: string; purposeRef: string; phoneMasked?: string | null; network?: string | null; amount: number; reason: string
  status: 'Pending' | 'Processed' | 'Failed' | 'Manual'; providerReference?: string | null; message?: string | null; requestedByName: string; createdAt: string; completedAt?: string | null
}

export interface SettlementPreview { provider: string; upTo: string; count: number; gross: number; fees: number; net: number; charges: Charge[] }
export interface Settlement { id: string; provider: string; date: string; gross: number; fees: number; net: number; charges: number; bankAccountId: string; reference?: string | null; journalId?: string | null; recordedAt: string; recordedByName: string }
export interface Callback { id: string; provider: string; eventType: string; reference?: string | null; signatureValid: boolean; outcome: string; receivedAt: string }

export interface EInvoice {
  id: string; sourceType: 'Invoice' | 'Refund'; sourceId: string; number: string; total: number; status: 'Pending' | 'Signed' | 'Failed' | 'Skipped'; attempts: number
  sdcId?: string | null; receiptNumber?: string | null; signature?: string | null; qrText?: string | null; signedAt?: string | null; error?: string | null; createdAt: string
}
export interface EInvoiceDetail { id: string; number: string; status: string; requestJson?: string | null; responseJson?: string | null; error?: string | null }

export interface FiscalStamp { status: string; sdcId?: string | null; receiptNumber?: string | null; signature?: string | null; qrText?: string | null; signedAt?: string | null; error?: string | null
  /** GRA's own values as returned, and how many lines were signed (Sprint 5.6: the GRA receipt layout). */
  internalData?: string | null; mrc?: string | null; fiscalTime?: string | null; lineItemCount?: number | null }

export const CHARGE_VARIANT: Record<string, 'success' | 'warning' | 'destructive' | 'outline' | 'secondary'> = {
  Succeeded: 'success', Pending: 'warning', Failed: 'destructive', Expired: 'outline', Refunded: 'secondary', PartRefunded: 'secondary',
  Processed: 'success', Manual: 'warning', Signed: 'success', Skipped: 'outline',
}
export const CHARGE_LABEL: Record<string, string> = { Succeeded: 'Paid', Pending: 'Waiting', Failed: 'Failed', Expired: 'Lapsed', Refunded: 'Refunded', PartRefunded: 'Part refunded' }
