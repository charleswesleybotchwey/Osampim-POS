import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { get, put } from '@/lib/api'
import type { Company } from './types'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Card, CardContent } from '@/components/ui/card'
import { Button } from '@/components/ui/button'
import { Input, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { useSession } from '@/stores/session'

export function CompanyPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('org.manage'))
  const q = useQuery({ queryKey: ['company'], queryFn: () => get<Company>('/api/company') })
  const [form, setForm] = useState<Partial<Company>>({})
  useEffect(() => { if (q.data) setForm(q.data) }, [q.data])
  const save = useMutation({
    mutationFn: () => put<Company>('/api/company', form),
    onSuccess: () => { toast.success('Company saved'); qc.invalidateQueries({ queryKey: ['company'] }) },
    onError: (e) => toast.error(e.message),
  })
  const f = (k: keyof Company) => ({ value: (form[k] as string) ?? '', onChange: (e: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => setForm({ ...form, [k]: e.target.value }) })

  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  return (
    <>
      <PageHeader title="Company" description="Appears on receipts, invoices and reports." />
      <Card>
        <CardContent className="pt-5">
          <form className="grid gap-4 md:grid-cols-2" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
            <Field label="Legal name"><Input {...f('name')} required disabled={!can} /></Field>
            <Field label="Trading name"><Input {...f('tradingName')} disabled={!can} /></Field>
            <Field label="TIN"><Input {...f('tinNumber')} disabled={!can} /></Field>
            <Field label="VAT registration no."><Input {...f('vatRegistrationNumber')} disabled={!can} /></Field>
            <Field label="Phone"><Input {...f('phone')} disabled={!can} /></Field>
            <Field label="Email"><Input type="email" {...f('email')} disabled={!can} /></Field>
            <Field label="Website"><Input {...f('website')} disabled={!can} /></Field>
            <Field label="Currency"><Input {...f('currency')} maxLength={3} disabled={!can} /></Field>
            <Field label="Address" className="md:col-span-2"><Textarea {...f('address')} disabled={!can} /></Field>
            {can && <div className="md:col-span-2 flex justify-end"><Button type="submit" loading={save.isPending}>Save</Button></div>}
          </form>
        </CardContent>
      </Card>
    </>
  )
}
