export type PriceLevel = 'Regular' | 'Vip' | 'Wholesale' | 'Promo'
export const PRICE_LEVELS: PriceLevel[] = ['Regular', 'Vip', 'Wholesale', 'Promo']
export type ProductKind = 'Retail' | 'Menu' | 'Service'
export const PRODUCT_KINDS: ProductKind[] = ['Menu', 'Retail', 'Service']

export interface Category { id: string; name: string; parentId?: string | null; station?: string | null; color?: string | null; imageUrl?: string | null; sortOrder: number; isActive: boolean; productCount: number }
export interface Price { id?: string; level: PriceLevel; outletId?: string | null; amount: number; fromTime?: string | null; toTime?: string | null; validFrom?: string | null; validTo?: string | null }
export interface Product {
  id: string; sku: string; name: string; shortName?: string | null; kind: ProductKind; categoryId: string; categoryName: string; description?: string | null
  imageUrl?: string | null; station?: string | null; trackStock: boolean; taxExempt: boolean; isActive: boolean; isSoldOut: boolean; sortOrder: number
  barcodes: string[]; outletIds: string[]; prices: Price[]; modifierGroupIds: string[]; soldByWeight?: boolean
}
export interface Modifier { id?: string; name: string; priceDelta: number; isActive: boolean; sortOrder: number }
export interface ModifierGroup { id: string; name: string; minSelect: number; maxSelect: number; isActive: boolean; modifiers: Modifier[] }
export interface CatalogueSnapshot { version: string; categories: Category[]; products: Product[]; modifierGroups: ModifierGroup[] }

/** Mirrors Osampim.Modules.Catalogue.Services.PriceResolver so the cart shows the price the server will charge. */
export function resolvePrice(prices: Price[], outletId: string | null | undefined, level: PriceLevel, at = new Date()): { amount: number; level: PriceLevel } | null {
  const date = at.toISOString().slice(0, 10)
  const time = at.toTimeString().slice(0, 8)
  const ok = prices.filter((p) => (!p.outletId || p.outletId === outletId) && (!p.validFrom || p.validFrom <= date) && (!p.validTo || p.validTo >= date) && inWindow(p, time))
  const levels: PriceLevel[] = level === 'Regular' ? ['Regular'] : [level, 'Regular']
  for (const lvl of levels) {
    const best = ok.filter((p) => p.level === lvl).sort((a, b) => Number(!!b.outletId) - Number(!!a.outletId) || Number(!!b.fromTime) - Number(!!a.fromTime))[0]
    if (best) return { amount: best.amount, level: lvl }
  }
  return null
}
function inWindow(p: Price, now: string) {
  if (!p.fromTime || !p.toTime) return true
  return p.fromTime <= p.toTime ? now >= p.fromTime && now <= p.toTime : now >= p.fromTime || now <= p.toTime
}
