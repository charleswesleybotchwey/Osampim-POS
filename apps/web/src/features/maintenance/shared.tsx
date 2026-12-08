import { NavLink, Outlet } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { get } from '@/lib/api'
import { cn } from '@/lib/utils'
import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { Badge } from '@/components/ui/badge'
import type { Asset, MoneyAccount, Person, Room, Settings, TicketPriority, TicketStatus } from './types'

const TABS = [
  { to: 'overview', label: 'Overview', permission: 'maintenance.view' },
  { to: 'tickets', label: 'Tickets', permission: 'maintenance.ticket.create' },
  { to: 'assets', label: 'Assets', permission: 'assets.view' },
  { to: 'preventive', label: 'Preventive', permission: 'maintenance.view' },
  { to: 'meters', label: 'Meters & fuel', permission: 'maintenance.view' },
]

export function MaintenanceLayout() {
  const has = useSession((s) => s.has)
  return (
    <div className="space-y-5">
      <nav className="-mx-3 flex gap-1 overflow-x-auto px-3 pb-1 md:mx-0 md:px-0">
        {TABS.filter((t) => has(t.permission)).map((t) => (
          <NavLink key={t.to} to={t.to} className={({ isActive }) => cn('whitespace-nowrap rounded-full px-4 py-2 text-sm font-medium transition-colors', isActive ? 'bg-primary text-primary-foreground' : 'bg-secondary text-secondary-foreground hover:bg-secondary/70')}>
            {t.label}
          </NavLink>
        ))}
      </nav>
      <Outlet />
    </div>
  )
}

export const money = (v: number) => formatMoney(v)
export const todayIso = () => new Date().toLocaleDateString('en-CA')
export const fmtDate = (iso: string | null) => (iso ? new Date(iso.length === 10 ? iso + 'T12:00:00' : iso).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }) : '—')
export const fmtWhen = (iso: string | null) => (iso ? new Date(iso).toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }) : '—')
export const hours = (minutes: number) => (minutes >= 60 ? `${Math.floor(minutes / 60)} h ${minutes % 60 ? `${minutes % 60} min` : ''}`.trim() : `${minutes} min`)

export const useSettings = () => useQuery({ queryKey: ['mnt-settings'], queryFn: () => get<Settings>('/api/maintenance/settings'), staleTime: 10 * 60_000 })
export const useRooms = () => useQuery({ queryKey: ['mnt-rooms'], queryFn: () => get<Room[]>('/api/maintenance/rooms'), staleTime: 5 * 60_000 })
export const useAssets = (includeDisposed = false) => useQuery({ queryKey: ['assets', includeDisposed], queryFn: () => get<Asset[]>('/api/assets', { includeDisposed }) })
export const useTechnicians = (enabled = true) => useQuery({ queryKey: ['mnt-techs'], enabled, queryFn: () => get<Person[]>('/api/maintenance/technicians'), staleTime: 5 * 60_000 })
export const useMoneyAccounts = (path: '/api/maintenance/accounts' | '/api/assets/accounts', enabled = true) =>
  useQuery({ queryKey: ['mnt-accounts', path], enabled, queryFn: () => get<MoneyAccount[]>(path), staleTime: 5 * 60_000 })

const P: Record<TicketPriority, 'destructive' | 'warning' | 'secondary' | 'outline'> = { Urgent: 'destructive', High: 'warning', Normal: 'secondary', Low: 'outline' }
export const PriorityBadge = ({ p }: { p: TicketPriority }) => <Badge variant={P[p]}>{p}</Badge>
const S: Record<string, 'warning' | 'success' | 'outline' | 'secondary' | 'destructive' | 'accent'> = {
  Open: 'warning', Assigned: 'accent', InProgress: 'accent', OnHold: 'secondary', Resolved: 'success', Closed: 'outline', Cancelled: 'outline',
  InService: 'success', UnderRepair: 'warning', Retired: 'secondary', Disposed: 'outline',
}
const LABEL: Record<string, string> = { InProgress: 'In progress', OnHold: 'On hold', InService: 'In service', UnderRepair: 'Under repair' }
export const StatusBadge = ({ s }: { s: TicketStatus | string }) => <Badge variant={S[s] ?? 'outline'}>{LABEL[s] ?? s}</Badge>

/** Reads a picked image file as base64 (without the data: prefix). */
export const fileToBase64 = (file: File) => new Promise<string>((res, rej) => {
  const r = new FileReader(); r.onload = () => res(String(r.result).split(',')[1] ?? ''); r.onerror = () => rej(r.error); r.readAsDataURL(file)
})

/** Shrinks a photo to at most 1600 px on its long side (JPEG) so tickets stay light on mobile data. */
export async function compressImage(file: File): Promise<{ name: string; contentType: string; data: string }> {
  if (!file.type.startsWith('image/') || file.type === 'image/gif') return { name: file.name, contentType: file.type, data: await fileToBase64(file) }
  try {
    const bmp = await createImageBitmap(file)
    const scale = Math.min(1, 1600 / Math.max(bmp.width, bmp.height))
    const c = document.createElement('canvas'); c.width = Math.round(bmp.width * scale); c.height = Math.round(bmp.height * scale)
    c.getContext('2d')!.drawImage(bmp, 0, 0, c.width, c.height)
    const data = c.toDataURL('image/jpeg', 0.82).split(',')[1] ?? ''
    return { name: file.name.replace(/\.\w+$/, '') + '.jpg', contentType: 'image/jpeg', data }
  } catch { return { name: file.name, contentType: file.type, data: await fileToBase64(file) } }
}
