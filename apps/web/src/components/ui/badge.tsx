import * as React from 'react'
import { cva, type VariantProps } from 'class-variance-authority'
import { cn } from '@/lib/utils'

/** Status labels in the kit's style: tinted pills on light, solid on dark. */
const badgeVariants = cva('inline-flex items-center rounded-md border px-2.5 py-0.5 text-xs font-bold transition-colors', {
  variants: {
    variant: {
      default: 'border-transparent bg-primary/15 text-primary dark:bg-primary dark:text-primary-foreground',
      secondary: 'border-transparent bg-secondary text-secondary-foreground dark:bg-muted-foreground/25',
      accent: 'border-transparent bg-info/20 text-info dark:bg-info dark:text-white',
      success: 'border-transparent bg-success/20 text-success dark:bg-success dark:text-white',
      warning: 'border-transparent bg-warning/25 text-[#c96a12] dark:bg-warning dark:text-white',
      destructive: 'border-transparent bg-destructive/20 text-destructive dark:bg-destructive dark:text-white',
      outline: 'text-foreground',
    },
  },
  defaultVariants: { variant: 'default' },
})

export interface BadgeProps extends React.HTMLAttributes<HTMLDivElement>, VariantProps<typeof badgeVariants> {}
export function Badge({ className, variant, ...props }: BadgeProps) {
  return <div className={cn(badgeVariants({ variant }), className)} {...props} />
}
