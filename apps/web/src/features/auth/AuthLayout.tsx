import type { ReactNode } from 'react'
import { OnlineBadge } from '@/components/layout/AppShell'
import { logoSrc, useBranding } from '@/lib/branding'

export function AuthLayout({ title, subtitle, children, footer }: { title: string; subtitle?: string; children: ReactNode; footer?: ReactNode }) {
  const b = useBranding()
  return (
    <div className="flex min-h-dvh items-center justify-center bg-sidebar p-4 safe-top safe-bottom">
      <div className="w-full max-w-md">
        <div className="mb-6 flex items-center justify-center gap-3 text-sidebar-foreground">
          <img src={logoSrc(b)} alt="" className="h-12 w-12 rounded-xl object-contain" />
          <div>
            <div className="text-xl font-semibold leading-tight">{b.productName}</div>
            <div className="text-xs text-sidebar-muted">Hotel · Restaurant · Bar</div>
          </div>
        </div>
        <div className="rounded-2xl border bg-card p-6 shadow-xl sm:p-8">
          <div className="mb-5 flex items-start justify-between gap-3">
            <div>
              <h1 className="text-xl font-semibold">{title}</h1>
              {subtitle && <p className="mt-1 text-sm text-muted-foreground">{subtitle}</p>}
            </div>
            <OnlineBadge />
          </div>
          {children}
        </div>
        {footer && <div className="mt-4 text-center text-xs text-sidebar-muted">{footer}</div>}
        {(b.supportPhone || b.supportEmail) && <div className="mt-3 text-center text-xs text-sidebar-muted">Help: {[b.supportPhone, b.supportEmail].filter(Boolean).join(' · ')}</div>}
        {b.whiteLabel && b.showPoweredBy && <div className="mt-2 text-center text-[11px] text-sidebar-muted/80">Powered by Osampim</div>}
      </div>
    </div>
  )
}
