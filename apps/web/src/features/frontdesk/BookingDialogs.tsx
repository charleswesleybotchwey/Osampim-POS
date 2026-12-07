import { useState } from 'react'
import { ReservationDetail } from './ReservationDetail'
import { ReservationEditor, type EditorSeed } from './ReservationEditor'

/** Detail and editor dialogs shared by the calendar and the reservations list. */
export function useBookingDialogs() {
  const [detailId, setDetailId] = useState<string | null>(null)
  const [seed, setSeed] = useState<EditorSeed | null>(null)
  const dialogs = (
    <>
      <ReservationDetail id={detailId} onClose={() => setDetailId(null)} onEdit={(r) => { setDetailId(null); setSeed({ reservation: r }) }} />
      <ReservationEditor seed={seed} onClose={() => setSeed(null)} onSaved={(r) => { setSeed(null); setDetailId(r.id) }} />
    </>
  )
  return { open: setDetailId, create: setSeed, dialogs }
}
