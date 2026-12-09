import { useEffect } from 'react'
import { useQuery } from '@tanstack/react-query'
import { apiBase, get } from '@/lib/api'

/** Sprint 5.1 — white label: the product name, logo and colour this installation shows (mirrors Platform BrandingDto). */
export interface Branding {
  productName: string
  shortName: string
  logoUrl: string | null
  primaryColor: string | null
  supportEmail: string | null
  supportPhone: string | null
  supportUrl: string | null
  showPoweredBy: boolean
  whiteLabel: boolean
}

const KEY = 'osampim.branding'
const DEFAULT: Branding = { productName: 'Osampim POS', shortName: 'Osampim', logoUrl: null, primaryColor: null, supportEmail: null, supportPhone: null, supportUrl: null, showPoweredBy: true, whiteLabel: false }

function cached(): Branding {
  try { return { ...DEFAULT, ...(JSON.parse(localStorage.getItem(KEY) ?? 'null') ?? {}) } } catch { return DEFAULT }
}

let current = cached()

/** The last known branding, for code outside React (printouts, receipts). */
export const brand = () => current

/** Picture address for the logo, or the built-in mark. */
export const logoSrc = (b: Branding) => (b.logoUrl ? `${apiBase()}${b.logoUrl}` : '/favicon.svg')

/** Contrast colour for text on the brand colour. */
function onColour(hex: string): string {
  const n = parseInt(hex.slice(1), 16)
  const [r, g, b] = [(n >> 16) & 255, (n >> 8) & 255, n & 255].map((v) => { const c = v / 255; return c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4 })
  return 0.2126 * r + 0.7152 * g + 0.0722 * b > 0.4 ? '#1c1917' : '#ffffff'
}

function apply(b: Branding) {
  current = b
  try { localStorage.setItem(KEY, JSON.stringify(b)) } catch { /* private mode */ }
  document.title = b.productName
  const root = document.documentElement.style
  // The brand colour drives actions and highlights alike (buttons, the active menu item, accents).
  const vars = ['--accent', '--primary', '--sidebar-active', '--ring']
  if (b.primaryColor) { for (const v of vars) root.setProperty(v, b.primaryColor); root.setProperty('--accent-foreground', onColour(b.primaryColor)); root.setProperty('--primary-foreground', onColour(b.primaryColor)) }
  else { for (const v of [...vars, '--accent-foreground', '--primary-foreground']) root.removeProperty(v) }
  const icon = document.querySelector<HTMLLinkElement>('link[rel="icon"]')
  if (icon) { icon.href = logoSrc(b); icon.type = b.logoUrl ? '' : 'image/svg+xml' }
}

export function useBranding(): Branding {
  const q = useQuery({ queryKey: ['branding'], queryFn: async () => ({ ...DEFAULT, ...(await get<Partial<Branding>>('/api/branding')) }) as Branding, staleTime: 10 * 60_000, retry: 0 })
  const b = q.data ?? current
  useEffect(() => { if (q.data) apply(q.data) }, [q.data])
  return b
}

/** Applies the cached branding before the first request answers (no flash of the default name). */
export function applyCachedBranding() { apply(current) }
