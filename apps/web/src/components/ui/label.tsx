import * as React from 'react'
import * as LabelPrimitive from '@radix-ui/react-label'
import { cn } from '@/lib/utils'

export const Label = React.forwardRef<React.ElementRef<typeof LabelPrimitive.Root>, React.ComponentPropsWithoutRef<typeof LabelPrimitive.Root>>(
  ({ className, ...props }, ref) => (
    <LabelPrimitive.Root ref={ref} className={cn('text-sm font-semibold leading-none text-foreground/80 peer-disabled:cursor-not-allowed peer-disabled:opacity-70', className)} {...props} />
  ),
)
Label.displayName = 'Label'

/**
 * `action` sits at the right of the label: used for the link to where the list in the field is set up
 * (see SetupLink), so a missing category or room type is one click away.
 */
export function Field({ label, children, hint, className, action }: { label: string; children: React.ReactNode; hint?: string; className?: string; action?: React.ReactNode }) {
  return (
    <div className={cn('space-y-1.5', className)}>
      <div className="flex items-baseline justify-between gap-2"><Label>{label}</Label>{action}</div>
      {children}
      {hint && <p className="text-xs text-muted-foreground">{hint}</p>}
    </div>
  )
}
