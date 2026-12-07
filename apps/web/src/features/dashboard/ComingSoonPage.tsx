import { PageHeader } from '@/components/ui/page'
import { Card, CardContent } from '@/components/ui/card'

export function ComingSoonPage({ title, phase }: { title: string; phase: number }) {
  return (
    <>
      <PageHeader title={title} />
      <Card>
        <CardContent className="py-12 text-center text-muted-foreground">
          This module is built in <b>Phase {phase}</b> of the roadmap. The navigation, permissions and data model are already in place.
        </CardContent>
      </Card>
    </>
  )
}
