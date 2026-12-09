import * as React from 'react'
import { cn } from '@/lib/utils'

export const Table = ({ className, ...props }: React.HTMLAttributes<HTMLTableElement>) => (
  <div className="surface relative w-full overflow-auto rounded-2xl">
    <table className={cn('w-full caption-bottom text-sm', className)} {...props} />
  </div>
)
export const THead = ({ className, ...props }: React.HTMLAttributes<HTMLTableSectionElement>) => (
  <thead className={cn('[&_tr]:border-b bg-table-head', className)} {...props} />
)
export const TBody = ({ className, ...props }: React.HTMLAttributes<HTMLTableSectionElement>) => (
  <tbody className={cn('[&_tr:last-child]:border-0', className)} {...props} />
)
export const TR = ({ className, ...props }: React.HTMLAttributes<HTMLTableRowElement>) => (
  <tr className={cn('border-b transition-colors hover:bg-muted/50 data-[state=selected]:bg-muted', className)} {...props} />
)
export const TH = ({ className, ...props }: React.ThHTMLAttributes<HTMLTableCellElement>) => (
  <th className={cn('h-12 px-4 text-left align-middle text-xs font-extrabold uppercase tracking-wide text-foreground/85 whitespace-nowrap', className)} {...props} />
)
export const TD = ({ className, ...props }: React.TdHTMLAttributes<HTMLTableCellElement>) => (
  <td className={cn('px-4 py-3.5 align-middle', className)} {...props} />
)

export function EmptyRow({ colSpan, children = 'Nothing here yet.' }: { colSpan: number; children?: React.ReactNode }) {
  return (
    <TR>
      <TD colSpan={colSpan} className="py-10 text-center text-muted-foreground">{children}</TD>
    </TR>
  )
}
