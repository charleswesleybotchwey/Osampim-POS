import { brand } from '@/lib/branding'
import { buildXlsx, type CellKind, type Sheet } from './xlsx'
import { formatMoney } from './money'

/**
 * One description of a report table, three outputs: Excel workbook, CSV, and a print view (Print → Save as PDF).
 */
export interface ReportColumn<T> { header: string; kind: CellKind; value: (row: T) => string | number | null; total?: number | string | null }
export interface ReportTable<T> { name: string; columns: ReportColumn<T>[]; rows: T[]; showTotals?: boolean }

export interface ReportMeta { title: string; subtitle: string; company?: string }

// eslint-disable-next-line @typescript-eslint/no-explicit-any
type AnyTable = ReportTable<any>

function toSheet(t: AnyTable, meta: ReportMeta): Sheet {
  return {
    name: t.name, title: `${meta.title} — ${t.name} · ${meta.subtitle}`,
    columns: t.columns.map((c) => ({ header: c.header, kind: c.kind })),
    rows: t.rows.map((r) => t.columns.map((c) => c.value(r))),
    totals: t.showTotals ? t.columns.map((c, i) => (i === 0 ? 'Total' : c.total ?? null)) : undefined,
  }
}

export function fileName(meta: ReportMeta, ext: string) {
  return `${meta.title} ${meta.subtitle}`.replace(/[^\p{L}\p{N} ._-]+/gu, ' ').replace(/\s+/g, ' ').trim() + '.' + ext
}

function download(data: BlobPart, type: string, name: string) {
  const url = URL.createObjectURL(new Blob([data], { type }))
  const a = document.createElement('a')
  a.href = url; a.download = name
  document.body.appendChild(a); a.click(); a.remove()
  setTimeout(() => URL.revokeObjectURL(url), 2000)
}

export function exportXlsx(meta: ReportMeta, tables: AnyTable[]) {
  const bytes = buildXlsx(tables.map((t) => toSheet(t, meta)))
  download(bytes as BlobPart, 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet', fileName(meta, 'xlsx'))
}

export function exportCsv(meta: ReportMeta, table: AnyTable) {
  const q = (v: unknown) => { const s = v === null || v === undefined ? '' : String(v); return /[",\n\r]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s }
  const lines = [table.columns.map((c) => q(c.header)).join(','), ...table.rows.map((r) => table.columns.map((c) => q(c.value(r))).join(','))]
  download('﻿' + lines.join('\r\n'), 'text/csv;charset=utf-8', fileName({ ...meta, subtitle: `${table.name} ${meta.subtitle}` }, 'csv'))
}

const esc = (s: string) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
function fmt(v: string | number | null | undefined, kind: CellKind) {
  if (v === null || v === undefined || v === '') return ''
  if (typeof v !== 'number') return esc(String(v))
  if (kind === 'money') return formatMoney(v)
  if (kind === 'pct') return `${(v * 100).toFixed(1)}%`
  if (kind === 'int') return v.toLocaleString('en-GH', { maximumFractionDigits: 0 })
  return v.toLocaleString('en-GH', { maximumFractionDigits: 3 })
}

/** Opens the browser print dialog with an A4 layout; choose "Save as PDF" for a PDF copy. */
export function printTables(meta: ReportMeta, tables: AnyTable[], summary?: { label: string; value: string }[]) {
  const body = tables.map((t) => `
    <h2>${esc(t.name)}</h2>
    <table><thead><tr>${t.columns.map((c) => `<th class="${c.kind === 'text' || c.kind === 'date' ? '' : 'n'}">${esc(c.header)}</th>`).join('')}</tr></thead>
    <tbody>${t.rows.map((r) => `<tr>${t.columns.map((c) => `<td class="${c.kind === 'text' || c.kind === 'date' ? '' : 'n'}">${fmt(c.value(r), c.kind)}</td>`).join('')}</tr>`).join('')}</tbody>
    ${t.showTotals ? `<tfoot><tr>${t.columns.map((c, i) => `<td class="${i === 0 ? '' : 'n'}">${i === 0 ? 'Total' : fmt(c.total ?? null, c.kind)}</td>`).join('')}</tr></tfoot>` : ''}
    </table>`).join('')
  const html = `<!doctype html><html><head><meta charset="utf-8"><title>${esc(meta.title)}</title><style>
    @page { size: A4; margin: 14mm }
    body { font: 10.5pt/1.35 system-ui, -apple-system, "Segoe UI", Roboto, sans-serif; color: #111 }
    header { border-bottom: 2px solid #111; padding-bottom: 6px; margin-bottom: 10px }
    h1 { font-size: 16pt; margin: 0 } .sub { color: #555 } h2 { font-size: 12pt; margin: 16px 0 6px }
    .kpis { display: grid; grid-template-columns: repeat(4, 1fr); gap: 6px; margin: 8px 0 }
    .kpi { border: 1px solid #ccc; border-radius: 4px; padding: 4px 6px } .kpi b { display: block; font-size: 11.5pt }
    table { width: 100%; border-collapse: collapse; page-break-inside: auto } tr { page-break-inside: avoid }
    th, td { padding: 3px 5px; border-bottom: 1px solid #ddd; text-align: left } th { background: #f2f2f2 }
    .n { text-align: right; font-variant-numeric: tabular-nums } tfoot td { font-weight: 600; border-top: 1.5px solid #111 }
    footer { margin-top: 14px; color: #777; font-size: 8.5pt }
  </style></head><body>
    <header><h1>${esc(meta.title)}</h1><div class="sub">${esc(meta.company ? `${meta.company} · ` : '')}${esc(meta.subtitle)}</div></header>
    ${summary?.length ? `<div class="kpis">${summary.map((k) => `<div class="kpi">${esc(k.label)}<b>${esc(k.value)}</b></div>`).join('')}</div>` : ''}
    ${body}
    <footer>Printed ${esc(new Date().toLocaleString('en-GH'))} · ${esc(brand().productName)}</footer>
  </body></html>`
  const frame = document.createElement('iframe')
  Object.assign(frame.style, { position: 'fixed', right: '0', bottom: '0', width: '0', height: '0', border: '0' })
  document.body.appendChild(frame)
  const doc = frame.contentDocument!
  doc.open(); doc.write(html); doc.close()
  setTimeout(() => { frame.contentWindow?.focus(); frame.contentWindow?.print(); setTimeout(() => frame.remove(), 1000) }, 250)
}
