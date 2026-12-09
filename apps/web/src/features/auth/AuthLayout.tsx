import type { ReactNode } from 'react'
import { OnlineBadge } from '@/components/layout/AppShell'
import { logoSrc, useBranding } from '@/lib/branding'

/** Sign-in pages: the brand colour with soft shapes behind one white card (the kit's login). */
export function AuthLayout({ title, subtitle, children, footer }: { title: string; subtitle?: string; children: ReactNode; footer?: ReactNode }) {
  const b = useBranding()
  const [first, ...rest] = b.productName.split(' ')
  return (
    <div className="relative flex min-h-dvh items-center justify-center overflow-hidden bg-primary p-4 safe-top safe-bottom">
      <svg className="pointer-events-none absolute inset-0 h-full w-full" viewBox="0 0 1440 1024" preserveAspectRatio="xMidYMid slice" aria-hidden>
        <path d="M-80 220C140 120 300 320 520 250S900 40 1120 140 1500 300 1540 240V-40H-80Z" fill="white" fillOpacity="0.07" />
        <path d="M-80 760C160 660 360 880 620 800S1000 600 1260 700 1500 820 1540 780V1100H-80Z" fill="white" fillOpacity="0.07" />
        <path d="M1100 1024C1150 860 1320 820 1440 700V1024Z" fill="white" fillOpacity="0.06" />
        <circle cx="1240" cy="180" r="160" fill="white" fillOpacity="0.05" />
        <circle cx="180" cy="860" r="120" fill="white" fillOpacity="0.05" />
      </svg>
      <div className="relative w-full max-w-[460px]">
        <div className="rounded-3xl bg-card p-7 shadow-2xl sm:p-10">
          <div className="mb-6 flex items-center justify-between gap-3">
            <div className="flex items-center gap-2.5">
              <img src={logoSrc(b)} alt="" className="h-9 w-9 rounded-lg object-contain" />
              <span className="text-lg font-extrabold tracking-tight"><span className="text-primary">{first}</span>{rest.length ? ` ${rest.join(' ')}` : ''}</span>
            </div>
            <OnlineBadge />
          </div>
          <div className="mb-6 text-center">
            <h1 className="text-2xl font-bold">{title}</h1>
            {subtitle && <p className="mt-2 text-sm text-muted-foreground">{subtitle}</p>}
          </div>
          {children}
        </div>
        {footer && <div className="mt-4 text-center text-xs text-white/85">{footer}</div>}
        {(b.supportPhone || b.supportEmail) && <div className="mt-3 text-center text-xs text-white/80">Help: {[b.supportPhone, b.supportEmail].filter(Boolean).join(' · ')}</div>}
        {b.whiteLabel && b.showPoweredBy && <div className="mt-2 text-center text-[11px] text-white/70">Powered by Osampim</div>}
      </div>
    </div>
  )
}
