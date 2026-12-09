import { useRef, useState } from 'react'
import { NavLink, Outlet } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ImagePlus, X } from 'lucide-react'
import { get, post } from '@/lib/api'
import { cn } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { Button } from '@/components/ui/button'
import { qrSvg } from '@/features/hr/shared'
import type { ImageRef, Site } from './types'

const TABS = [
  { to: 'overview', label: 'Overview', permission: 'portal.view' },
  { to: 'bookings', label: 'Online bookings', permission: 'portal.view' },
  { to: 'enquiries', label: 'Enquiries', permission: 'portal.enquiries' },
  { to: 'qr', label: 'QR codes', permission: 'portal.qr.manage' },
  { to: 'channels', label: 'Channel manager', permission: 'portal.manage' },
  { to: 'site', label: 'Booking site', permission: 'portal.view' },
  { to: 'guide', label: 'Hotel guide', permission: 'portal.view' },
]

export function OnlineLayout() {
  const has = useSession((s) => s.has)
  return (
    <div className="space-y-5">
      <nav className="-mx-3 flex gap-1 overflow-x-auto px-3 pb-1 md:mx-0 md:px-0">
        {TABS.filter((t) => has(t.permission)).map((t) => (
          <NavLink key={t.to} to={t.to} className={({ isActive }) => cn('whitespace-nowrap rounded-full px-4 py-2 text-sm font-medium transition-colors', isActive ? 'bg-primary text-primary-foreground' : 'bg-secondary text-secondary-foreground hover:bg-secondary/70')}>{t.label}</NavLink>
        ))}
      </nav>
      <Outlet />
    </div>
  )
}

export const useSite = () => useQuery({ queryKey: ['portal-site'], queryFn: () => get<Site>('/api/portal/site'), staleTime: 60_000 })

/** Where guests reach this server: the public address in Settings, else this browser's own address (fine on the hotel network only). */
export function publicBase(site: Site | undefined) {
  return site?.publicUrl ?? window.location.origin
}

export const fmtWhen = (iso: string | null | undefined) => (iso ? new Date(iso).toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }) : '—')
export const fmtDay = (iso: string) => new Date(iso + 'T12:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' })

export async function copy(text: string, what = 'Copied') {
  try { await navigator.clipboard.writeText(text); toast.success(what) } catch { window.prompt('Copy this:', text) }
}

const readAsDataUrl = (file: File) => new Promise<string>((resolve, reject) => {
  const r = new FileReader(); r.onload = () => resolve(String(r.result)); r.onerror = () => reject(r.error); r.readAsDataURL(file)
})

/** Uploads a picture to the server (JPEG, PNG or WebP, up to 2 MB) and returns its address. */
export async function uploadImage(file: File): Promise<ImageRef> {
  if (file.size > 2 * 1024 * 1024) throw new Error('Pictures can be at most 2 MB. Make it smaller and try again.')
  return post<ImageRef>('/api/portal/images', { fileName: file.name, dataBase64: await readAsDataUrl(file) })
}

/** One picture (cover, menu item): shows it, replaces it, removes it. */
export function ImageField({ value, onChange, className }: { value: string | null | undefined; onChange: (url: string | null) => void; className?: string }) {
  const input = useRef<HTMLInputElement>(null)
  const [busy, setBusy] = useState(false)
  const pick = async (f: File | undefined) => {
    if (!f) return
    setBusy(true)
    try { onChange((await uploadImage(f)).url) } catch (e) { toast.error((e as Error).message) } finally { setBusy(false); if (input.current) input.current.value = '' }
  }
  return (
    <div className={cn('flex items-center gap-3', className)}>
      {value ? <img src={value} alt="" className="h-16 w-24 rounded-md border object-cover" /> : <div className="flex h-16 w-24 items-center justify-center rounded-md border border-dashed text-muted-foreground"><ImagePlus className="h-5 w-5" /></div>}
      <input ref={input} type="file" accept="image/jpeg,image/png,image/webp" className="hidden" onChange={(e) => pick(e.target.files?.[0])} />
      <Button type="button" variant="outline" size="sm" loading={busy} onClick={() => input.current?.click()}>{value ? 'Replace' : 'Upload picture'}</Button>
      {value && <Button type="button" variant="ghost" size="sm" onClick={() => onChange(null)}>Remove</Button>}
    </div>
  )
}

/** Several pictures in order (room types): the first is the cover. */
export function PhotosField({ value, onChange, max = 8 }: { value: string[]; onChange: (v: string[]) => void; max?: number }) {
  const input = useRef<HTMLInputElement>(null)
  const [busy, setBusy] = useState(false)
  const add = async (files: FileList | null) => {
    if (!files?.length) return
    setBusy(true)
    const urls = [...value]
    try { for (const f of Array.from(files).slice(0, max - value.length)) urls.push((await uploadImage(f)).url) } catch (e) { toast.error((e as Error).message) }
    finally { onChange(urls); setBusy(false); if (input.current) input.current.value = '' }
  }
  return (
    <div className="flex flex-wrap items-center gap-2">
      {value.map((u, i) => (
        <div key={u} className="relative">
          <img src={u} alt="" className={cn('h-16 w-24 rounded-md border object-cover', i === 0 && 'ring-2 ring-accent')} />
          <button type="button" className="absolute -right-1.5 -top-1.5 rounded-full bg-background p-0.5 shadow" onClick={() => onChange(value.filter((x) => x !== u))} aria-label="Remove photo"><X className="h-3.5 w-3.5" /></button>
          {i > 0 && <button type="button" className="absolute bottom-0.5 left-0.5 rounded bg-background/90 px-1 text-[10px]" onClick={() => onChange([u, ...value.filter((x) => x !== u)])}>Make cover</button>}
        </div>
      ))}
      {value.length < max && <>
        <input ref={input} type="file" multiple accept="image/jpeg,image/png,image/webp" className="hidden" onChange={(e) => add(e.target.files)} />
        <Button type="button" variant="outline" size="sm" loading={busy} onClick={() => input.current?.click()}><ImagePlus />Add photos</Button>
      </>}
    </div>
  )
}

/** Prints table cards: the code, the table, and what to do with it. Four to an A4 page, to cut and stand on the tables. */
export function printQrCards(cards: { label: string; url: string }[], title: string, outlet: string) {
  const html = `<!doctype html><html><head><meta charset="utf-8"><title>QR codes · ${esc(outlet)}</title><style>
    @page { size: A4; margin: 10mm } body { font: 12pt system-ui, sans-serif; margin: 0; display: grid; grid-template-columns: 1fr 1fr; gap: 8mm }
    .c { border: 1px dashed #999; border-radius: 4mm; padding: 8mm; text-align: center; height: 128mm; box-sizing: border-box; page-break-inside: avoid; display: flex; flex-direction: column; justify-content: space-between }
    .t { font: 600 16pt Georgia, serif } .q svg { width: 62mm; height: 62mm } .l { font-size: 20pt; font-weight: 700 } .h { color: #444; font-size: 11pt } .u { color: #777; font-size: 8pt; word-break: break-all }
  </style></head><body>${cards.map((c) => `<div class="c"><div class="t">${esc(title)}</div><div class="q">${qrSvg(c.url, 6)}</div>
    <div><div class="l">${esc(c.label)}</div><div class="h">Scan to see the menu, order, call a waiter or ask for the bill.</div><div class="u">${esc(c.url)}</div></div></div>`).join('')}</body></html>`
  const w = window.open('', '_blank', 'width=900,height=1000')
  if (!w) { toast.error('Allow pop-ups to print the cards.'); return }
  w.document.write(html); w.document.close(); w.focus(); setTimeout(() => w.print(), 300)
}
const esc = (s: string) => s.replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]!)
