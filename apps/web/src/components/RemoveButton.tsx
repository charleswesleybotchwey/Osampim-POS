import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Trash2 } from 'lucide-react'
import { api } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'

export type RemovableKind = 'product' | 'category' | 'room-type' | 'room' | 'outlet' | 'terminal' | 'table' | 'area' | 'membership-plan' | 'facility'
interface RemovalResult { result: 'deleted' | 'switched-off' | 'already-off'; message: string; usedIn: { what: string; count: number }[] }

/**
 * Sprint 5.5 — Delete for set-up items, sample data included. The server deletes the item when nothing uses it; when sales, bookings or stock
 * already point at it, it switches it off instead (so history stays whole) and says where it is used.
 */
export function RemoveButton({ kind, id, name, invalidate, onDone, label = 'Delete', size = 'default' }: {
  kind: RemovableKind; id: string; name: string; invalidate: unknown[][]; onDone?: () => void; label?: string; size?: 'default' | 'sm'
}) {
  const qc = useQueryClient()
  const [asking, setAsking] = useState(false)
  const remove = useMutation({
    mutationFn: () => api<RemovalResult>(`/api/items/${kind}/${id}`, { method: 'DELETE' }),
    onSuccess: (r) => {
      invalidate.forEach((k) => qc.invalidateQueries({ queryKey: k }))
      if (r.result === 'deleted') toast.success(r.message); else toast(r.message, { duration: 9000 })
      setAsking(false); onDone?.()
    },
    onError: (e) => toast.error(e.message),
  })
  return (
    <>
      <Button type="button" variant="ghost" size={size} className="mr-auto text-destructive hover:bg-destructive/10 hover:text-destructive" onClick={() => setAsking(true)}><Trash2 /> {label}</Button>
      <Dialog open={asking} onOpenChange={setAsking}>
        <DialogContent title={`Delete ${name}?`} description="If it has already been used (sold, booked, stocked), it is switched off instead, so past records stay as they are.">
          <DialogFooter>
            <Button type="button" variant="outline" onClick={() => setAsking(false)}>Keep it</Button>
            <Button type="button" variant="destructive" loading={remove.isPending} onClick={() => remove.mutate()}><Trash2 /> Delete</Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </>
  )
}
