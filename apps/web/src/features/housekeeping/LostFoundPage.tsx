import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Search } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { useBoard } from './shared'
import type { LostItem, LostItemStatus } from './types'
import { LOST_CATEGORIES } from './types'

type Form = { foundOn: string; roomId: string; place: string; description: string; category: string; foundBy: string; storedAt: string; guestName: string; contactPhone: string; notes: string }
const blank = (): Form => ({ foundOn: new Date().toLocaleDateString('en-CA'), roomId: '', place: '', description: '', category: 'Other', foundBy: '', storedAt: '', guestName: '', contactPhone: '', notes: '' })

/** Items found in rooms and around the property: logged with where and by whom, stored, then returned or disposed of. */
export function LostFoundPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('housekeeping.lost_found'))
  const [status, setStatus] = useState<LostItemStatus | ''>('Stored'); const [search, setSearch] = useState('')
  const q = useQuery({ queryKey: ['lost-found', status, search], queryFn: () => get<LostItem[]>('/api/housekeeping/lost-found', { status: status || undefined, search: search || undefined }) })
  const board = useBoard()
  const [edit, setEdit] = useState<{ id?: string; form: Form } | null>(null)
  const [close, setClose] = useState<{ item: LostItem; mode: 'return' | 'dispose' } | null>(null)
  const [text, setText] = useState(''); const [phone, setPhone] = useState('')
  const refresh = () => qc.invalidateQueries({ queryKey: ['lost-found'] })
  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: Form }) => {
      const body = { ...form, roomId: form.roomId || null, place: form.place || null, storedAt: form.storedAt || null, guestName: form.guestName || null, contactPhone: form.contactPhone || null, notes: form.notes || null }
      return id ? put<LostItem>(`/api/housekeeping/lost-found/${id}`, body) : post<LostItem>('/api/housekeeping/lost-found', body)
    },
    onSuccess: (i) => { toast.success(`${i.number} saved${i.guestName ? ` · likely ${i.guestName}'s` : ''}`); refresh(); setEdit(null) },
    onError: (e) => toast.error(e.message),
  })
  const finish = useMutation({
    mutationFn: () => close!.mode === 'return'
      ? post<LostItem>(`/api/housekeeping/lost-found/${close!.item.id}/return`, { returnedTo: text, contactPhone: phone || null, note: null })
      : post<LostItem>(`/api/housekeeping/lost-found/${close!.item.id}/dispose`, { note: text }),
    onSuccess: (i) => { toast.success(`${i.number} ${i.status.toLowerCase()}`); refresh(); setClose(null); setText(''); setPhone('') },
    onError: (e) => toast.error(e.message),
  })
  const f = <K extends keyof Form>(k: K, v: Form[K]) => edit && setEdit({ ...edit, form: { ...edit.form, [k]: v } })
  return (
    <>
      <PageHeader title="Lost & found" description="When found in a room, the last guest in it is suggested as the owner." actions={can && <Button onClick={() => setEdit({ form: blank() })}><Plus /> Found item</Button>} />
      <div className="mb-3 flex flex-wrap gap-2">
        <Select className="w-40" value={status} onChange={(e) => setStatus(e.target.value as LostItemStatus | '')}><option value="Stored">In storage</option><option value="Returned">Returned</option><option value="Disposed">Disposed</option><option value="">All</option></Select>
        <div className="relative min-w-[14rem] flex-1"><Search className="absolute left-3 top-3 h-4 w-4 text-muted-foreground" /><Input className="pl-9" placeholder="Search item, room, guest, LF number" value={search} onChange={(e) => setSearch(e.target.value)} /></div>
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>No.</TH><TH>Item</TH><TH>Found</TH><TH>Owner</TH><TH>Stored at</TH><TH>Status</TH><TH /></TR></THead>
            <TBody>
              {q.data!.length === 0 && <EmptyRow colSpan={7}>Nothing here.</EmptyRow>}
              {q.data!.map((i) => (
                <TR key={i.id}>
                  <TD className="font-mono text-xs">{i.number}</TD>
                  <TD><div className="font-medium">{i.description}</div><div className="text-xs text-muted-foreground">{i.category}</div></TD>
                  <TD className="text-sm">{i.roomNumber ? `Room ${i.roomNumber}` : i.place}<div className="text-xs text-muted-foreground">{i.foundOn} · {i.foundBy}</div></TD>
                  <TD className="text-sm">{i.guestName ?? '—'}{i.contactPhone && <div className="text-xs text-muted-foreground">{i.contactPhone}</div>}</TD>
                  <TD className="text-sm">{i.storedAt ?? '—'}</TD>
                  <TD>{i.status === 'Stored' ? <Badge variant={i.daysHeld > 90 ? 'warning' : 'secondary'}>{i.daysHeld} day{i.daysHeld === 1 ? '' : 's'}</Badge> : <Badge variant={i.status === 'Returned' ? 'success' : 'outline'}>{i.status}</Badge>}
                    {i.returnedTo && <div className="text-xs text-muted-foreground">to {i.returnedTo}</div>}</TD>
                  <TD className="whitespace-nowrap text-right">{can && i.status === 'Stored' && <>
                    <Button size="sm" variant="ghost" onClick={() => setEdit({ id: i.id, form: { foundOn: i.foundOn, roomId: i.roomId ?? '', place: i.place ?? '', description: i.description, category: i.category, foundBy: i.foundBy, storedAt: i.storedAt ?? '', guestName: i.guestName ?? '', contactPhone: i.contactPhone ?? '', notes: i.notes ?? '' } })}>Edit</Button>
                    <Button size="sm" variant="ghost" onClick={() => { setText(i.guestName ?? ''); setPhone(i.contactPhone ?? ''); setClose({ item: i, mode: 'return' }) }}>Return</Button>
                    <Button size="sm" variant="ghost" onClick={() => { setText(''); setClose({ item: i, mode: 'dispose' }) }}>Dispose</Button>
                  </>}</TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )}
      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={edit.id ? 'Edit found item' : 'Found item'}>
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate(edit) }}>
              <Field label="What is it?"><Input value={edit.form.description} onChange={(e) => f('description', e.target.value)} required maxLength={256} autoFocus placeholder="Black iPhone in a blue case" /></Field>
              <div className="grid grid-cols-2 gap-3">
                <Field label="Category"><Select value={edit.form.category} onChange={(e) => f('category', e.target.value)}>{LOST_CATEGORIES.map((c) => <option key={c}>{c}</option>)}</Select></Field>
                <Field label="Found on"><Input type="date" value={edit.form.foundOn} onChange={(e) => f('foundOn', e.target.value)} /></Field>
                <Field label="Room"><Select value={edit.form.roomId} onChange={(e) => f('roomId', e.target.value)}><option value="">Not in a room</option>{board.data?.rooms.map((r) => <option key={r.roomId} value={r.roomId}>{r.number}</option>)}</Select></Field>
                <Field label="Or where"><Input value={edit.form.place} onChange={(e) => f('place', e.target.value)} placeholder="Pool deck, restaurant…" /></Field>
                <Field label="Found by"><Input value={edit.form.foundBy} onChange={(e) => f('foundBy', e.target.value)} required /></Field>
                <Field label="Stored at"><Input value={edit.form.storedAt} onChange={(e) => f('storedAt', e.target.value)} placeholder="HK office, shelf 2" /></Field>
                <Field label="Owner (if known)"><Input value={edit.form.guestName} onChange={(e) => f('guestName', e.target.value)} placeholder="Filled in from the room's last guest" /></Field>
                <Field label="Owner's phone"><Input value={edit.form.contactPhone} onChange={(e) => f('contactPhone', e.target.value)} inputMode="tel" /></Field>
              </div>
              <Field label="Notes"><Textarea rows={2} value={edit.form.notes} onChange={(e) => f('notes', e.target.value)} placeholder="Valuables: sealed bag, signed by duty manager" /></Field>
              <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
      <Dialog open={!!close} onOpenChange={(o) => !o && setClose(null)}>
        {close && (
          <DialogContent title={`${close.mode === 'return' ? 'Return' : 'Dispose of'} ${close.item.number}`}>
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); if (text.trim()) finish.mutate() }}>
              <p className="text-sm text-muted-foreground">{close.item.description}</p>
              <Field label={close.mode === 'return' ? 'Collected by' : 'How?'}><Input autoFocus value={text} onChange={(e) => setText(e.target.value)} placeholder={close.mode === 'return' ? 'Name, ID checked' : 'Donated, destroyed, handed to police…'} /></Field>
              {close.mode === 'return' && <Field label="Phone"><Input value={phone} onChange={(e) => setPhone(e.target.value)} inputMode="tel" /></Field>}
              <DialogFooter><Button type="submit" disabled={!text.trim()} loading={finish.isPending}>{close.mode === 'return' ? 'Mark returned' : 'Mark disposed'}</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}
