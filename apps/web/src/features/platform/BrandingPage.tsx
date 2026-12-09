import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ImageUp, Save, Trash2 } from 'lucide-react'
import { get, put } from '@/lib/api'
import { logoSrc, type Branding } from '@/lib/branding'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'

interface Form { productName: string; shortName: string; primaryColor: string; supportEmail: string; supportPhone: string; supportUrl: string; showPoweredBy: boolean; logoDataUrl: string | null; removeLogo: boolean }

const toForm = (b: Branding): Form => ({ productName: b.productName, shortName: b.shortName, primaryColor: b.primaryColor ?? '', supportEmail: b.supportEmail ?? '', supportPhone: b.supportPhone ?? '',
  supportUrl: b.supportUrl ?? '', showPoweredBy: b.showPoweredBy, logoDataUrl: null, removeLogo: false })

/** Settings → Branding: the name, logo and colour staff and guests see (renaming needs the white-label licence). */
export function BrandingPage() {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['branding'], queryFn: () => get<Branding>('/api/branding') })
  const [f, setF] = useState<Form | null>(null)
  useEffect(() => { if (q.data && !f) setF(toForm(q.data)) }, [q.data, f])
  const save = useMutation({
    mutationFn: () => put<Branding>('/api/platform/branding', { ...f, primaryColor: f!.primaryColor || null }),
    onSuccess: (b) => { qc.setQueryData(['branding'], b); setF(toForm(b)); toast.success('Branding saved') },
    onError: (e) => toast.error(e.message),
  })
  if (q.isLoading || !f) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const b = q.data!
  const set = (p: Partial<Form>) => setF({ ...f, ...p })
  const pick = (file: File | undefined) => {
    if (!file) return
    if (file.size > 256 * 1024) { toast.error('The logo can be at most 256 KB.'); return }
    const r = new FileReader()
    r.onload = () => set({ logoDataUrl: String(r.result), removeLogo: false })
    r.readAsDataURL(file)
  }
  const preview = f.logoDataUrl ?? (f.removeLogo ? '/favicon.svg' : logoSrc(b))
  return (
    <>
      <PageHeader title="Branding" description="The name, logo and colour on sign-in, the menu, printouts, receipts and guests' pages." />
      {!b.whiteLabel && <p className="mb-4 max-w-2xl rounded-lg bg-secondary px-4 py-2.5 text-sm">This licence does not include white label: you can set the logo, colour and support contacts, but the product name stays Osampim POS.</p>}
      <form className="grid max-w-4xl gap-6 md:grid-cols-[1fr_260px]" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <div className="space-y-3">
          <div className="grid gap-3 sm:grid-cols-[2fr_1fr]">
            <Field label="Product name"><Input maxLength={64} disabled={!b.whiteLabel} value={f.productName} onChange={(e) => set({ productName: e.target.value })} /></Field>
            <Field label="Short name" hint="On phones"><Input maxLength={24} disabled={!b.whiteLabel} value={f.shortName} onChange={(e) => set({ shortName: e.target.value })} /></Field>
          </div>
          <Field label="Brand colour" hint="Buttons and highlights">
            <div className="flex gap-2">
              <input type="color" aria-label="Pick the colour" className="h-10 w-12 cursor-pointer rounded-md border bg-background p-1" value={f.primaryColor || '#e8a93a'} onChange={(e) => set({ primaryColor: e.target.value })} />
              <Input className="font-mono" placeholder="#RRGGBB (empty: the standard amber)" value={f.primaryColor} onChange={(e) => set({ primaryColor: e.target.value })} />
            </div>
          </Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Support phone"><Input maxLength={32} value={f.supportPhone} onChange={(e) => set({ supportPhone: e.target.value })} /></Field>
            <Field label="Support e-mail"><Input type="email" maxLength={128} value={f.supportEmail} onChange={(e) => set({ supportEmail: e.target.value })} /></Field>
          </div>
          <Field label="Support website"><Input type="url" maxLength={256} placeholder="https://" value={f.supportUrl} onChange={(e) => set({ supportUrl: e.target.value })} /></Field>
          {b.whiteLabel && <SwitchField label='Show "Powered by Osampim"' hint="On sign-in and at the foot of receipts" checked={f.showPoweredBy} onCheckedChange={(v) => set({ showPoweredBy: v })} />}
          <Button type="submit" loading={save.isPending}><Save /> Save branding</Button>
        </div>
        <div className="space-y-3">
          <div className="text-sm font-medium">Logo</div>
          <div className="flex aspect-square items-center justify-center rounded-xl border bg-sidebar p-6">
            <img src={preview} alt="Logo preview" className="max-h-full max-w-full object-contain" />
          </div>
          <div className="flex gap-2">
            <Button type="button" variant="outline" asChild>
              <label className="cursor-pointer"><ImageUp /> Choose…<input type="file" accept="image/png,image/jpeg,image/webp" className="sr-only" onChange={(e) => pick(e.target.files?.[0])} /></label>
            </Button>
            {(b.logoUrl || f.logoDataUrl) && !f.removeLogo && <Button type="button" variant="ghost" onClick={() => set({ logoDataUrl: null, removeLogo: true })}><Trash2 /> Remove</Button>}
          </div>
          <p className="text-xs text-muted-foreground">PNG, JPEG or WebP, square, up to 256 KB.</p>
        </div>
      </form>
    </>
  )
}
