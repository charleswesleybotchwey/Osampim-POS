import { useQuery } from '@tanstack/react-query'
import { api, get } from '@/lib/api'
import { kvGet, kvSet } from '@/lib/db'
import type { CatalogueSnapshot } from '@/features/catalogue/types'
import type { TaxComponent } from '@/lib/money'
import type { TerminalBootstrap } from '@/features/auth/useAuth'
import { useSession } from '@/stores/session'
import type { TerminalHardware } from '@/lib/hardware'

/** Catalogue snapshot: server first (ETag), IndexedDB when offline. */
export function useCatalogueSnapshot() {
  const outletId = useSession((s) => s.user?.outletId)
  return useQuery({
    queryKey: ['catalogue-snapshot', outletId],
    staleTime: 60_000,
    queryFn: async () => {
      const key = `catalogue.snapshot.${outletId ?? 'all'}`
      try {
        const snap = await api<CatalogueSnapshot>('/api/catalogue/snapshot', { query: { outletId } })
        await kvSet(key, snap)
        return snap
      } catch (e) {
        const cached = await kvGet<CatalogueSnapshot>(key)
        if (cached) return cached
        throw e
      }
    },
  })
}

export interface PosConfig { taxes: TaxComponent[]; pricesIncludeTax: boolean; serviceChargePct: number; companyName: string; outletName: string; branchName: string; terminalCode: string | null; receiptHeader: string; receiptFooter: string; paperWidthMm: number; receiptPrinter: string | null; requireCashSession: boolean; hardware?: TerminalHardware | null }

/** Taxes and settings the cart needs: from the terminal bootstrap when registered, otherwise from the API (cached). */
export function usePosConfig() {
  const user = useSession((s) => s.user)
  return useQuery({
    queryKey: ['pos-config', user?.terminalId, user?.branchId],
    staleTime: 5 * 60_000,
    queryFn: async (): Promise<PosConfig> => {
      let boot = await kvGet<TerminalBootstrap>('terminal.bootstrap')
      // Sprint 5.3: pick up changes to this till's printers and hardware without setting the device up again.
      const deviceKey = useSession.getState().deviceKey
      if (boot && deviceKey && navigator.onLine) {
        try { boot = await api<TerminalBootstrap>('/api/terminals/bootstrap', { auth: false, query: { deviceKey } }); await kvSet('terminal.bootstrap', boot) } catch { /* keep the cached one */ }
      }
      if (boot && user?.terminalId && boot.terminal.id === user.terminalId) return fromBootstrap(boot)
      try {
        const [taxes, settings, company] = await Promise.all([
          get<TaxComponent[]>('/api/taxes'),
          get<{ key: string; value: string }[]>('/api/settings'),
          get<{ name: string }>('/api/company'),
        ])
        const s = Object.fromEntries(settings.map((x) => [x.key, x.value]))
        const cfg: PosConfig = { taxes, pricesIncludeTax: s['pos.prices_include_tax'] !== 'false', serviceChargePct: Number(s['pos.service_charge_percent'] ?? 0), companyName: company.name, outletName: user?.outletName ?? '', branchName: user?.branchName ?? '', terminalCode: user?.terminalCode ?? null, receiptHeader: s['receipt.header'] ?? '', receiptFooter: s['receipt.footer'] ?? '', paperWidthMm: Number(s['receipt.paper_width_mm'] ?? 80), receiptPrinter: null, requireCashSession: s['pos.require_cash_session'] !== 'false' }
        await kvSet('pos.config', cfg)
        return cfg
      } catch (e) {
        const cached = await kvGet<PosConfig>('pos.config')
        if (cached) return cached
        throw e
      }
    },
  })
}

function fromBootstrap(b: TerminalBootstrap): PosConfig {
  const s = b.settings
  return { taxes: b.taxes as TaxComponent[], pricesIncludeTax: s['pos.prices_include_tax'] !== 'false', serviceChargePct: Number(s['pos.service_charge_percent'] ?? 0), companyName: b.company.name, outletName: b.outlet.name, branchName: b.branch.name, terminalCode: b.terminal.code, receiptHeader: s['receipt.header'] ?? '', receiptFooter: s['receipt.footer'] ?? '', paperWidthMm: Number(s['receipt.paper_width_mm'] ?? 80), receiptPrinter: b.terminal.receiptPrinter ?? null, requireCashSession: s['pos.require_cash_session'] !== 'false', hardware: b.terminal.hardware ?? null }
}
