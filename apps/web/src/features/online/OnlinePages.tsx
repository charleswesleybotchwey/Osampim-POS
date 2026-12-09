import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { CheckCircle2, Circle, Copy, ExternalLink, Printer, QrCode, RotateCw, Trash2 } from 'lucide-react'
import { del, get, post, put } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Card } from '@/components/ui/card'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { QrImage } from '@/features/hr/shared'
import { useBookingDialogs } from '@/features/frontdesk/BookingDialogs'
import type { Outlet } from '@/features/settings/types'
import { ImageField, copy, fmtDay, fmtWhen, printQrCards, publicBase, useSite } from './shared'
import type { BookingState, Enquiry, EnquiryStatus, GuideCategory, GuideEntry, OnlineBooking, Overview, QrPoint, Site } from './types'

// ================= overview =================

export function OverviewPage() {
  const has = useSession((s) => s.has)
  const site = useSite()
  const o = useQuery({ queryKey: ['portal-overview'], queryFn: () => get<Overview>('/api/portal/overview'), refetchInterval: 60_000 })
  if (o.isLoading || site.isLoading) return <Loading />
  if (o.error) return <ErrorBox error={o.error} />
  const d = o.data!; const s = site.data!
  const bookUrl = `${publicBase(s)}/book${s.branchCode ? `?branch=${encodeURIComponent(s.branchCode)}` : ''}`
  const steps: { done: boolean; text: string; to?: string }[] = [
    { done: d.siteReady, text: 'Write the booking site: name, pictures, contacts and how guests pay the deposit', to: '../site' },
    { done: !!s.publicUrl, text: 'Set the public address guests use to reach this server (Settings → System, public URL), so links in messages and QR codes work from outside', to: '/settings/system' },
    { done: d.bookingEnabled, text: 'Mark at least one rate plan "Sell online" (Front desk → Rate plans) and open online booking', to: '/frontdesk/rates' },
    { done: d.qrEnabled, text: 'Switch on QR menus and print the table codes', to: '../qr' },
  ]
  return (
    <>
      <PageHeader title="Online" description="Bookings from the hotel's website, orders from table QR codes, and the channel manager that sells rooms on Booking.com, Expedia and others." />
      <div className="mb-5 grid grid-cols-2 gap-3 md:grid-cols-5">
        <Stat label="Unpaid online bookings" value={d.heldBookings} to="../bookings" />
        <Stat label="Booked online today" value={d.bookingsToday} to="../bookings" />
        <Stat label="New enquiries" value={d.newEnquiries} to="../enquiries" warn={d.newEnquiries > 0} />
        <Stat label="Table requests waiting" value={d.pendingRequests} to="/pos" warn={d.pendingRequests > 0} />
        <Stat label="Channel pushes failed" value={d.failedPushes} to="../channels" warn={d.failedPushes > 0} />
      </div>
      <div className="grid gap-4 lg:grid-cols-[2fr_1fr]">
        <Card className="p-5">
          <h2 className="mb-3 font-semibold">Getting ready</h2>
          <ul className="space-y-2 text-sm">
            {steps.map((x) => (
              <li key={x.text} className="flex gap-2">{x.done ? <CheckCircle2 className="h-5 w-5 shrink-0 text-success" /> : <Circle className="h-5 w-5 shrink-0 text-muted-foreground" />}
                <span>{x.to && !x.done ? <Link className="underline-offset-2 hover:underline" to={x.to}>{x.text}</Link> : x.text}</span></li>
            ))}
          </ul>
        </Card>
        {d.bookingEnabled && (
          <Card className="flex gap-4 p-5">
            <QrImage text={bookUrl} className="h-28 w-28 shrink-0" />
            <div className="min-w-0 text-sm">
              <div className="font-semibold">Booking site</div>
              <div className="break-all text-muted-foreground">{bookUrl}</div>
              <div className="mt-2 flex flex-wrap gap-2">
                <Button size="sm" variant="outline" onClick={() => copy(bookUrl, 'Link copied')}><Copy />Copy link</Button>
                <Button size="sm" variant="outline" asChild><a href={bookUrl} target="_blank" rel="noreferrer"><ExternalLink />Open</a></Button>
              </div>
              {has('portal.manage') && <p className="mt-2 text-xs text-muted-foreground">Put this link on the hotel's website, Google profile and social pages.</p>}
            </div>
          </Card>
        )}
      </div>
    </>
  )
}

function Stat({ label, value, to, warn }: { label: string; value: number; to: string; warn?: boolean }) {
  return (
    <Link to={to}><Card className={`p-4 transition-colors hover:bg-secondary/50 ${warn ? 'border-warning' : ''}`}><div className="text-xs text-muted-foreground">{label}</div><div className="text-2xl font-semibold">{value}</div></Card></Link>
  )
}

// ================= bookings =================

const STATE_V: Record<BookingState, 'warning' | 'success' | 'secondary' | 'outline' | 'accent'> = { Held: 'warning', Confirmed: 'success', Cancelled: 'secondary', Expired: 'outline', Completed: 'accent' }
const STATE_L: Record<BookingState, string> = { Held: 'Waiting for deposit', Confirmed: 'Confirmed', Cancelled: 'Cancelled', Expired: 'Released', Completed: 'Stayed' }

export function BookingsPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const [state, setState] = useState<BookingState | ''>('')
  const dialogs = useBookingDialogs()
  const list = useQuery({ queryKey: ['portal-bookings', state], queryFn: () => get<OnlineBooking[]>('/api/portal/bookings', { state: state || undefined }) })
  const release = useMutation({
    mutationFn: (b: OnlineBooking) => post<OnlineBooking>(`/api/portal/bookings/${b.id}/release`),
    onSuccess: (b) => { toast.success(`${b.number} released; the guest is told`); qc.invalidateQueries({ queryKey: ['portal-bookings'] }) }, onError: (e) => toast.error(e.message),
  })
  return (
    <>
      <PageHeader title="Online bookings" description="Bookings made on the booking site. Unpaid ones hold their rooms until the deposit arrives; take the deposit on the reservation as usual and the guest is told it is confirmed." />
      <div className="mb-3"><Select className="h-9 w-52" value={state} onChange={(e) => setState(e.target.value as BookingState | '')}><option value="">All</option>{(Object.keys(STATE_L) as BookingState[]).map((s) => <option key={s} value={s}>{STATE_L[s]}</option>)}</Select></div>
      {list.isLoading ? <Loading /> : list.error ? <ErrorBox error={list.error} /> : (
        <Table>
          <THead><TR><TH>Booking</TH><TH>Guest</TH><TH>Stay</TH><TH className="text-right">Total</TH><TH>Status</TH><TH /></TR></THead>
          <TBody>
            {list.data!.length === 0 && <EmptyRow colSpan={6}>No online bookings yet.</EmptyRow>}
            {list.data!.map((b) => (
              <TR key={b.id}>
                <TD><button className="font-mono text-xs underline-offset-2 hover:underline" onClick={() => dialogs.open(b.reservationId)}>{b.number}</button><div className="text-xs text-muted-foreground">{fmtWhen(b.createdAt)}</div></TD>
                <TD className="text-sm">{b.guestName}<div className="text-xs text-muted-foreground">{b.email ?? b.phone}</div></TD>
                <TD className="text-sm">{fmtDay(b.arrival)} – {fmtDay(b.departure)}</TD>
                <TD className="text-right tabular-nums">{formatMoney(b.grandTotal)}{b.depositRequired > 0 && <div className="text-xs text-muted-foreground">deposit {formatMoney(b.depositRequired)}</div>}</TD>
                <TD><Badge variant={STATE_V[b.state]}>{STATE_L[b.state]}</Badge>{b.state === 'Held' && b.holdUntil && <div className="text-xs text-muted-foreground">until {fmtWhen(b.holdUntil)}</div>}</TD>
                <TD className="space-x-1 whitespace-nowrap text-right">
                  <Button size="sm" variant="ghost" onClick={() => copy(b.link, 'Guest link copied')} title="Copy the guest's link"><Copy /></Button>
                  {b.state === 'Held' && has('frontdesk.reservations.manage') && <Button size="sm" variant="outline" loading={release.isPending && release.variables?.id === b.id}
                    onClick={() => { if (confirm(`Release ${b.number}? The rooms go back on sale and ${b.guestName} is told.`)) release.mutate(b) }}>Release</Button>}
                </TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {dialogs.dialogs}
    </>
  )
}

// ================= enquiries =================

const ENQ_V: Record<EnquiryStatus, 'warning' | 'accent' | 'success' | 'outline'> = { New: 'warning', Contacted: 'accent', Converted: 'success', Closed: 'outline' }

export function EnquiriesPage() {
  const [status, setStatus] = useState<EnquiryStatus | ''>('')
  const [open, setOpen] = useState<Enquiry | null>(null)
  const list = useQuery({ queryKey: ['portal-enquiries', status], queryFn: () => get<Enquiry[]>('/api/portal/enquiries', { status: status || undefined }) })
  return (
    <>
      <PageHeader title="Enquiries" description="Questions sent from the booking site about events, group stays and anything else. Reply, then record what happened." />
      <div className="mb-3"><Select className="h-9 w-44" value={status} onChange={(e) => setStatus(e.target.value as EnquiryStatus | '')}><option value="">All</option>{(['New', 'Contacted', 'Converted', 'Closed'] as const).map((s) => <option key={s}>{s}</option>)}</Select></div>
      {list.isLoading ? <Loading /> : list.error ? <ErrorBox error={list.error} /> : (
        <Table>
          <THead><TR><TH>Received</TH><TH>From</TH><TH>About</TH><TH>Status</TH></TR></THead>
          <TBody>
            {list.data!.length === 0 && <EmptyRow colSpan={4}>No enquiries.</EmptyRow>}
            {list.data!.map((e) => (
              <TR key={e.id} className="cursor-pointer" onClick={() => setOpen(e)}>
                <TD className="whitespace-nowrap text-sm">{fmtWhen(e.createdAt)}</TD>
                <TD className="text-sm">{e.name}<div className="text-xs text-muted-foreground">{[e.phone, e.email].filter(Boolean).join(', ')}</div></TD>
                <TD className="max-w-md text-sm"><Badge variant="secondary" className="mr-1">{e.kind}</Badge>{e.eventDate && `${fmtDay(e.eventDate)}, `}{e.guests && `${e.guests} guests, `}<span className="text-muted-foreground">{e.message.slice(0, 90)}{e.message.length > 90 ? '…' : ''}</span></TD>
                <TD><Badge variant={ENQ_V[e.status]}>{e.status}</Badge></TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {open && <EnquiryDialog e={open} onClose={() => setOpen(null)} />}
    </>
  )
}

function EnquiryDialog({ e, onClose }: { e: Enquiry; onClose: () => void }) {
  const qc = useQueryClient()
  const [status, setStatus] = useState<EnquiryStatus>(e.status === 'New' ? 'Contacted' : e.status)
  const [note, setNote] = useState(e.staffNote ?? '')
  const save = useMutation({
    mutationFn: () => put<Enquiry>(`/api/portal/enquiries/${e.id}`, { status, staffNote: note || null }),
    onSuccess: () => { toast.success('Enquiry updated'); qc.invalidateQueries({ queryKey: ['portal-enquiries'] }); onClose() }, onError: (x) => toast.error(x.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`${e.kind} enquiry from ${e.name}`} description={fmtWhen(e.createdAt)}>
        <div className="space-y-1 text-sm">
          {e.phone && <div>Phone: <a className="underline" href={`tel:${e.phone}`}>{e.phone}</a></div>}
          {e.email && <div>E-mail: <a className="underline" href={`mailto:${e.email}`}>{e.email}</a></div>}
          {(e.eventDate || e.guests) && <div>{e.eventDate && `Date ${fmtDay(e.eventDate)}`}{e.eventDate && e.guests ? ', ' : ''}{e.guests && `${e.guests} guests`}</div>}
          <p className="mt-2 whitespace-pre-line rounded-md bg-secondary p-3">{e.message}</p>
          {e.handledByName && <p className="text-xs text-muted-foreground">Last updated by {e.handledByName}, {fmtWhen(e.handledAt)}</p>}
        </div>
        <form className="space-y-3" onSubmit={(x) => { x.preventDefault(); save.mutate() }}>
          <Field label="Status"><Select value={status} onChange={(x) => setStatus(x.target.value as EnquiryStatus)}>{(['New', 'Contacted', 'Converted', 'Closed'] as const).map((s) => <option key={s}>{s}</option>)}</Select></Field>
          <Field label="Note"><Textarea rows={3} value={note} onChange={(x) => setNote(x.target.value)} placeholder="e.g. Quotation EVT-00012 sent" /></Field>
          <DialogFooter>{e.kind === 'Event' && <Button type="button" variant="outline" asChild><Link to="/events/bookings">Open event bookings</Link></Button>}<Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

// ================= QR codes =================

export function QrPage() {
  const qc = useQueryClient()
  const site = useSite()
  const outlets = useQuery({ queryKey: ['outlets'], queryFn: () => get<Outlet[]>('/api/outlets') })
  const sellable = (outlets.data ?? []).filter((o) => o.isActive && o.type !== 'Store')
  const [outletId, setOutletId] = useState('')
  const outlet = sellable.find((o) => o.id === outletId) ?? sellable[0]
  const points = useQuery({ queryKey: ['portal-qr', outlet?.id], enabled: !!outlet, queryFn: () => get<QrPoint[]>('/api/portal/qr', { outletId: outlet!.id }) })
  const [pickup, setPickup] = useState(false); const [label, setLabel] = useState('')
  const [edit, setEdit] = useState<QrPoint | null>(null)
  const refresh = () => qc.invalidateQueries({ queryKey: ['portal-qr'] })
  const generate = useMutation({ mutationFn: () => post<QrPoint[]>('/api/portal/qr/generate', { outletId: outlet!.id }), onSuccess: (r) => { toast.success(`${r.filter((p) => p.kind === 'Table').length} table codes ready`); refresh() }, onError: (e) => toast.error(e.message) })
  const addPickup = useMutation({ mutationFn: () => post<QrPoint>('/api/portal/qr/pickup', { outletId: outlet!.id, label }), onSuccess: () => { setPickup(false); setLabel(''); refresh() }, onError: (e) => toast.error(e.message) })
  const rotate = useMutation({ mutationFn: (p: QrPoint) => post<QrPoint>(`/api/portal/qr/${p.id}/rotate`), onSuccess: () => { toast.success('New code made; print it again'); refresh() }, onError: (e) => toast.error(e.message) })
  const remove = useMutation({ mutationFn: (p: QrPoint) => del(`/api/portal/qr/${p.id}`), onSuccess: refresh, onError: (e) => toast.error(e.message) })
  const base = publicBase(site.data)
  const url = (p: QrPoint) => base + p.path
  if (outlets.isLoading || site.isLoading) return <Loading />
  const s = site.data!
  return (
    <>
      <PageHeader title="QR codes" description="A code on each table opens the outlet's menu on the guest's phone. Guests order, call a waiter or ask for the bill; a waiter accepts each order on the till before it reaches the kitchen."
        actions={<>
          <Button variant="outline" disabled={!outlet} loading={generate.isPending} onClick={() => generate.mutate()}><QrCode />Make table codes</Button>
          <Button variant="outline" disabled={!outlet} onClick={() => setPickup(true)}>Add pick-up code</Button>
          <Button disabled={!points.data?.length} onClick={() => printQrCards(points.data!.filter((p) => p.isActive).map((p) => ({ label: p.label, url: url(p) })), s.title || 'Menu', outlet!.name)}><Printer />Print</Button>
        </>} />
      {!s.qrEnabled && <div className="mb-3 rounded-lg border border-warning bg-warning/10 px-4 py-3 text-sm">QR menus are switched off. Guests who scan see "not in use" until you switch them on under <Link className="underline" to="../site">Booking site</Link>.</div>}
      {!s.publicUrl && <div className="mb-3 rounded-lg border bg-secondary px-4 py-3 text-sm">Codes point to {window.location.origin}, which works only for phones on the hotel's network. Set the public address in Settings → System before printing for guests on mobile data.</div>}
      <div className="mb-3"><Select className="h-9 w-56" value={outlet?.id ?? ''} onChange={(e) => setOutletId(e.target.value)}>{sellable.map((o) => <option key={o.id} value={o.id}>{o.name}</option>)}</Select></div>
      {points.isLoading ? <Loading /> : points.error ? <ErrorBox error={points.error} /> : (
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          {points.data!.length === 0 && <p className="text-sm text-muted-foreground sm:col-span-4">No codes yet. Make table codes from the outlet's floor plan, or add a pick-up code for a counter.</p>}
          {points.data!.map((p) => (
            <Card key={p.id} className={`p-4 ${p.isActive ? '' : 'opacity-50'}`}>
              <QrImage text={url(p)} className="mx-auto h-32 w-32" />
              <div className="mt-2 text-center font-medium">{p.label}</div>
              <div className="text-center text-xs text-muted-foreground">{p.kind === 'Pickup' ? 'Pick-up' : 'Table'}{p.isActive ? '' : ', switched off'}</div>
              <div className="mt-2 flex justify-center gap-1">
                <Button size="sm" variant="ghost" title="Copy link" onClick={() => copy(url(p), 'Link copied')}><Copy /></Button>
                <Button size="sm" variant="ghost" title="Open as a guest" asChild><a href={url(p)} target="_blank" rel="noreferrer"><ExternalLink /></a></Button>
                <Button size="sm" variant="ghost" title="New code (old prints stop working)" onClick={() => { if (confirm(`Make a new code for ${p.label}? The printed one stops working.`)) rotate.mutate(p) }}><RotateCw /></Button>
                <Button size="sm" variant="ghost" onClick={() => setEdit(p)}>Edit</Button>
                <Button size="sm" variant="ghost" title="Delete" onClick={() => { if (confirm(`Delete the code for ${p.label}?`)) remove.mutate(p) }}><Trash2 /></Button>
              </div>
            </Card>
          ))}
        </div>
      )}
      <Dialog open={pickup} onOpenChange={setPickup}>
        <DialogContent title="Pick-up code" description="For a counter or pool bar: guests order with their name and phone and collect when called.">
          <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); addPickup.mutate() }}>
            <Field label="Label"><Input required maxLength={64} placeholder="e.g. Pool bar pick-up" value={label} onChange={(e) => setLabel(e.target.value)} /></Field>
            <DialogFooter><Button type="submit" loading={addPickup.isPending}>Add</Button></DialogFooter>
          </form>
        </DialogContent>
      </Dialog>
      {edit && <EditQr p={edit} onClose={() => setEdit(null)} />}
    </>
  )
}

function EditQr({ p, onClose }: { p: QrPoint; onClose: () => void }) {
  const qc = useQueryClient()
  const [f, setF] = useState({ label: p.label, isActive: p.isActive })
  const save = useMutation({ mutationFn: () => put(`/api/portal/qr/${p.id}`, f), onSuccess: () => { qc.invalidateQueries({ queryKey: ['portal-qr'] }); onClose() }, onError: (e) => toast.error(e.message) })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Edit code">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <Field label="Label"><Input required maxLength={64} value={f.label} onChange={(e) => setF({ ...f, label: e.target.value })} /></Field>
          <SwitchField label="In use" checked={f.isActive} onCheckedChange={(v) => setF({ ...f, isActive: v })} />
          <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

// ================= site =================

export function SitePage() {
  const can = useSession((s) => s.has('portal.manage'))
  const site = useSite()
  if (site.isLoading) return <Loading />
  if (site.error) return <ErrorBox error={site.error} />
  return <SiteForm site={site.data!} can={can} />
}

function SiteForm({ site, can }: { site: Site; can: boolean }) {
  const qc = useQueryClient()
  const outlets = useQuery({ queryKey: ['outlets'], queryFn: () => get<Outlet[]>('/api/outlets') })
  const [f, setF] = useState(site)
  const set = (p: Partial<Site>) => setF({ ...f, ...p })
  const save = useMutation({
    mutationFn: () => put<Site>('/api/portal/site', { ...f, branchId: site.branchId }),
    onSuccess: (s) => { toast.success('Booking site saved'); qc.setQueryData(['portal-site'], s); qc.invalidateQueries({ queryKey: ['portal-overview'] }) }, onError: (e) => toast.error(e.message),
  })
  const preview = `${publicBase(site)}/book${site.branchCode ? `?branch=${encodeURIComponent(site.branchCode)}` : ''}`
  return (
    <>
      <PageHeader title="Booking site" description="What guests see when they book online or scan a table's code, and what they may do there."
        actions={site.id && <Button variant="outline" asChild><a href={preview} target="_blank" rel="noreferrer"><ExternalLink />Preview</a></Button>} />
      <form className="grid gap-5 lg:grid-cols-2" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <fieldset disabled={!can} className="contents">
          <Card className="space-y-3 p-5">
            <h2 className="font-semibold">The hotel</h2>
            <Field label="Name shown to guests"><Input required maxLength={128} value={f.title} onChange={(e) => set({ title: e.target.value })} /></Field>
            <Field label="One line under the name"><Input maxLength={256} value={f.tagline ?? ''} onChange={(e) => set({ tagline: e.target.value })} placeholder="e.g. Rooms by the Volta, ten minutes from the beach" /></Field>
            <Field label="Cover picture"><ImageField value={f.heroImageUrl} onChange={(v) => set({ heroImageUrl: v })} /></Field>
            <Field label="About" hint="A few sentences: where you are, what makes a stay good."><Textarea rows={5} maxLength={4000} value={f.about ?? ''} onChange={(e) => set({ about: e.target.value })} /></Field>
            <div className="grid gap-3 sm:grid-cols-2">
              <Field label="Address"><Input maxLength={256} value={f.address ?? ''} onChange={(e) => set({ address: e.target.value })} /></Field>
              <Field label="Phone"><Input maxLength={32} value={f.phone ?? ''} onChange={(e) => set({ phone: e.target.value })} /></Field>
              <Field label="E-mail"><Input type="email" maxLength={128} value={f.email ?? ''} onChange={(e) => set({ email: e.target.value })} /></Field>
              <Field label="WhatsApp number"><Input maxLength={32} value={f.whatsApp ?? ''} onChange={(e) => set({ whatsApp: e.target.value })} /></Field>
            </div>
            <Field label="Brand colour" hint="Buttons and links on the guests' pages.">
              <div className="flex items-center gap-2"><input type="color" className="h-10 w-14 rounded border" value={f.accentColor ?? '#1f6f5c'} onChange={(e) => set({ accentColor: e.target.value })} />
                <Input className="w-32 font-mono" value={f.accentColor ?? ''} placeholder="#1F6F5C" onChange={(e) => set({ accentColor: e.target.value || null })} /></div>
            </Field>
          </Card>
          <div className="space-y-5">
            <Card className="space-y-3 p-5">
              <h2 className="font-semibold">Room bookings</h2>
              <SwitchField label="Take bookings online" hint="Guests book rooms on rate plans marked Sell online." checked={f.bookingEnabled} onCheckedChange={(v) => set({ bookingEnabled: v })} />
              <Field label="How guests pay the deposit" hint="Shown on the booking and in the message the guest receives. They use the booking number as the reference.">
                <Textarea rows={3} maxLength={1000} value={f.paymentInstructions ?? ''} onChange={(e) => set({ paymentInstructions: e.target.value })} placeholder="MTN MoMo 024 000 0000 (Osampim Lodge), or bank transfer to …" />
              </Field>
              <Field label="Hold unpaid bookings for (hours)" hint="Never past 18:00 the day before arrival; then the rooms go back on sale."><Input type="number" min={1} max={168} className="w-28" value={f.holdHours} onChange={(e) => set({ holdHours: Number(e.target.value) })} /></Field>
              <Field label="Booking terms"><Textarea rows={4} maxLength={4000} value={f.terms ?? ''} onChange={(e) => set({ terms: e.target.value })} placeholder="Check-in from 14:00, check-out by 11:00. Children under 5 stay free…" /></Field>
              <SwitchField label="Take enquiries" hint="Events, group stays and questions, followed up under Enquiries." checked={f.enquiriesEnabled} onCheckedChange={(v) => set({ enquiriesEnabled: v })} />
            </Card>
            <Card className="space-y-3 p-5">
              <h2 className="font-semibold">Guests' stay page</h2>
              <p className="text-sm text-muted-foreground">In-house guests get a private link at check-in: requests, their bill, room service and the <Link className="underline underline-offset-2" to="/online/guide">hotel guide</Link>.</p>
              <div className="grid gap-3 sm:grid-cols-2">
                <Field label="Wi-Fi name"><Input maxLength={64} value={f.wifiName ?? ''} onChange={(e) => set({ wifiName: e.target.value || null })} /></Field>
                <Field label="Wi-Fi password"><Input maxLength={64} value={f.wifiPassword ?? ''} onChange={(e) => set({ wifiPassword: e.target.value || null })} /></Field>
                <Field label="Check-out time"><Input type="time" value={f.checkoutTime ?? ''} onChange={(e) => set({ checkoutTime: e.target.value || null })} /></Field>
                <Field label="Room service from" hint="Orders land in that outlet's guest orders, marked with the room.">
                  <Select value={f.roomServiceOutletId ?? ''} onChange={(e) => set({ roomServiceOutletId: e.target.value || null })}>
                    <option value="">No room service online</option>
                    {outlets.data?.filter((o) => o.isActive && o.branchId === site.branchId).map((o) => <option key={o.id} value={o.id}>{o.name}</option>)}
                  </Select>
                </Field>
              </div>
            </Card>
            <Card className="space-y-3 p-5">
              <h2 className="font-semibold">Table QR codes</h2>
              <SwitchField label="QR menus in use" checked={f.qrEnabled} onCheckedChange={(v) => set({ qrEnabled: v })} />
              <SwitchField label="Guests can order" hint="Off: menu only, plus call a waiter and ask for the bill." checked={f.qrOrdering} onCheckedChange={(v) => set({ qrOrdering: v })} />
              <SwitchField label="Send accepted orders to the kitchen" hint="Off: the waiter sends them from the till." checked={f.qrSendToKitchen} onCheckedChange={(v) => set({ qrSendToKitchen: v })} />
            </Card>
            {can && <div className="flex items-center justify-end gap-3">{site.updatedAt && <span className="text-xs text-muted-foreground">Saved by {site.updatedByName}, {fmtWhen(site.updatedAt)}</span>}<Button type="submit" loading={save.isPending}>Save</Button></div>}
          </div>
        </fieldset>
      </form>
    </>
  )
}

const GUIDE_SECTIONS: { value: GuideCategory; label: string; example: string }[] = [
  { value: 'Hotel', label: 'At the hotel', example: 'Breakfast: served in the Garden Restaurant, 6:30 to 10:00.' },
  { value: 'Dining', label: 'Eating and drinking', example: 'Our pick for grilled tilapia: a short walk along the river.' },
  { value: 'Wellness', label: 'Wellness', example: 'Pool open 7:00 to 19:00; towels at the pool bar.' },
  { value: 'Transport', label: 'Getting around', example: 'Airport transfer: GHS 250 one way; ask the desk a day ahead.' },
  { value: 'Explore', label: 'Things to do nearby', example: 'Canopy walk at Kakum, about 40 minutes by car.' },
  { value: 'Emergency', label: 'In an emergency', example: 'Nearest hospital, police and fire numbers.' },
]
const EMPTY_GUIDE = { category: 'Hotel' as GuideCategory, title: '', body: '', hours: '', phone: '', url: '', sortOrder: 0, isActive: true }

/** The digital concierge: what guests read on their stay page, by section. */
export function GuidePage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('portal.manage'))
  const q = useQuery({ queryKey: ['portal-guide'], queryFn: () => get<GuideEntry[]>('/api/portal/guide') })
  const [edit, setEdit] = useState<GuideEntry | 'new' | null>(null)
  const [f, setF] = useState(EMPTY_GUIDE)
  const begin = (g: GuideEntry | 'new') => {
    setEdit(g)
    setF(g === 'new' ? EMPTY_GUIDE : { category: g.category, title: g.title, body: g.body, hours: g.hours ?? '', phone: g.phone ?? '', url: g.url ?? '', sortOrder: g.sortOrder, isActive: g.isActive })
  }
  const save = useMutation({
    mutationFn: () => {
      const body = { ...f, hours: f.hours || null, phone: f.phone || null, url: f.url || null }
      return edit === 'new' ? post<GuideEntry>('/api/portal/guide', body) : put<GuideEntry>(`/api/portal/guide/${(edit as GuideEntry).id}`, body)
    },
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['portal-guide'] }); setEdit(null); toast.success('Saved') },
    onError: (e) => toast.error(e.message),
  })
  const remove = useMutation({
    mutationFn: (id: string) => del(`/api/portal/guide/${id}`),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['portal-guide'] }); setEdit(null); toast.success('Removed') },
    onError: (e) => toast.error(e.message),
  })
  const section = GUIDE_SECTIONS.find((x) => x.value === f.category)!
  return (
    <>
      <PageHeader title="Hotel guide" description="Hotel information and local tips on every in-house guest's stay page. Wi-Fi and check-out time are set under Booking site."
        actions={can && <Button onClick={() => begin('new')}>Add entry</Button>} />
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        (q.data ?? []).length === 0 ? (
          <Card className="p-6 text-sm text-muted-foreground">Nothing yet. Start with what guests ask the desk most: breakfast times, the pool, the airport transfer, a good place to eat.</Card>
        ) : (
          <div className="space-y-6">
            {GUIDE_SECTIONS.filter((sec) => q.data!.some((g) => g.category === sec.value)).map((sec) => (
              <section key={sec.value}>
                <h2 className="mb-2 text-sm font-semibold text-muted-foreground">{sec.label}</h2>
                <div className="divide-y divide-border rounded-lg border border-border">
                  {q.data!.filter((g) => g.category === sec.value).map((g) => (
                    <button key={g.id} type="button" disabled={!can} onClick={() => begin(g)} className="flex w-full items-start justify-between gap-4 px-4 py-3 text-left hover:bg-muted/40 disabled:cursor-default">
                      <div className="min-w-0"><div className="font-medium">{g.title}</div><p className="line-clamp-2 text-sm text-muted-foreground">{g.body}</p></div>
                      <div className="shrink-0 text-right text-sm">{g.hours && <div>{g.hours}</div>}{!g.isActive && <Badge variant="outline">Hidden</Badge>}</div>
                    </button>
                  ))}
                </div>
              </section>
            ))}
          </div>
        )
      )}
      {edit && (
        <Dialog open onOpenChange={(o) => !o && setEdit(null)}>
          <DialogContent title={edit === 'new' ? 'New guide entry' : 'Edit guide entry'}>
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
              <div className="grid gap-3 sm:grid-cols-[1fr_7rem]">
                <Field label="Section"><Select value={f.category} onChange={(e) => setF({ ...f, category: e.target.value as GuideCategory })}>{GUIDE_SECTIONS.map((x) => <option key={x.value} value={x.value}>{x.label}</option>)}</Select></Field>
                <Field label="Order"><Input type="number" min={0} max={999} value={f.sortOrder} onChange={(e) => setF({ ...f, sortOrder: Number(e.target.value) })} /></Field>
              </div>
              <Field label="Title"><Input required maxLength={128} value={f.title} onChange={(e) => setF({ ...f, title: e.target.value })} /></Field>
              <Field label="Text"><Textarea required rows={5} maxLength={2000} placeholder={section.example} value={f.body} onChange={(e) => setF({ ...f, body: e.target.value })} /></Field>
              <div className="grid gap-3 sm:grid-cols-2">
                <Field label="Hours (optional)"><Input maxLength={64} placeholder="7:00 to 22:00" value={f.hours} onChange={(e) => setF({ ...f, hours: e.target.value })} /></Field>
                <Field label="Phone (optional)"><Input maxLength={32} value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} /></Field>
              </div>
              <Field label="Web address (optional)"><Input type="url" maxLength={512} placeholder="https://" value={f.url} onChange={(e) => setF({ ...f, url: e.target.value })} /></Field>
              <SwitchField label="Show to guests" checked={f.isActive} onCheckedChange={(v) => setF({ ...f, isActive: v })} />
              <DialogFooter>
                {edit !== 'new' && <Button type="button" variant="ghost" className="mr-auto text-destructive" loading={remove.isPending} onClick={() => remove.mutate(edit.id)}><Trash2 /> Remove</Button>}
                <Button type="button" variant="ghost" onClick={() => setEdit(null)}>Cancel</Button>
                <Button type="submit" loading={save.isPending}>Save</Button>
              </DialogFooter>
            </form>
          </DialogContent>
        </Dialog>
      )}
    </>
  )
}
