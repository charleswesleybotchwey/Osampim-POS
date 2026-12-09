import { isDesktopApp, parseTarget, printBytes } from './printer'

/**
 * Sprint 5.3 — till hardware besides the receipt printer: scales, pole displays, label printers, the customer screen and the room-lock encoder.
 * Serial devices and the encoder go through the desktop app; in a browser, scales can use Web Serial (Chrome/Edge) and the customer screen is a second window.
 */

export type ScaleProtocol = 'continuous' | 'request-w' | 'request-enq'
export type LabelLanguage = 'zpl' | 'tspl'

export interface TerminalHardware {
  labelPrinter?: string | null; labelLanguage?: LabelLanguage | null; labelWidthMm?: number | null; labelHeightMm?: number | null
  scalePort?: string | null; scaleBaud?: number | null; scaleProtocol?: ScaleProtocol | null
  polePort?: string | null; poleBaud?: number | null; customerScreen: boolean; lockEncoder: boolean
}

export const BAUDS = [1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200]
export const SCALE_PROTOCOLS: { value: ScaleProtocol; label: string }[] = [
  { value: 'continuous', label: 'Sends its weight all the time' },
  { value: 'request-w', label: 'Answers when asked (W)' },
  { value: 'request-enq', label: 'Answers when asked (ENQ)' },
]

async function invoke<T>(cmd: string, args: Record<string, unknown> = {}): Promise<T> {
  const { invoke } = await import('@tauri-apps/api/core')
  return invoke<T>(cmd, args)
}

// ---------------- scales ----------------

export interface Reading { kg: number; stable: boolean }

const NUMBER = /([-+]?)\s*(\d+(?:[.,]\d+)?)\s*(kg|g|lb)?/gi

/**
 * Reads a weight from what a scale sent. Scales differ, but nearly all send lines like "ST,GS,+  1.234kg", "\x02  0.456\r" or "US,GS,  0.120 kg";
 * the last complete reading wins. "US" (unsteady) or "?" marks a reading as not yet stable. Grams and pounds become kilograms.
 */
export function parseWeight(data: Uint8Array | string): Reading | null {
  const text = typeof data === 'string' ? data : Array.from(data, (b) => String.fromCharCode(b)).join('')
  const lines = text.split(/[\r\n\x02\x03]+/).map((l) => l.trim()).filter(Boolean)
  for (let i = lines.length - 1; i >= 0; i--) {
    const line = lines[i]
    // A line may carry a scale number or code first ("ST,GS,01,+0001.234kg"): take the number with a unit, else the last one.
    const all = Array.from(line.matchAll(NUMBER))
    const m = all.filter((x) => x[3]).pop() ?? all.pop()
    if (!m) continue
    let kg = Number(m[2].replace(',', '.'))
    if (!Number.isFinite(kg)) continue
    const unit = (m[3] ?? 'kg').toLowerCase()
    if (unit === 'g') kg /= 1000
    else if (unit === 'lb') kg *= 0.45359237
    if (m[1] === '-') kg = -kg
    const stable = !/\bUS\b|unstable|\?|\bM\b/i.test(line)
    return { kg: Math.round(kg * 1000) / 1000, stable }
  }
  return null
}

export function scaleRequest(p: ScaleProtocol): number[] {
  return p === 'request-w' ? [0x57, 0x0d] : p === 'request-enq' ? [0x05] : []
}

// Web Serial (Chrome/Edge): the port the cashier picked, kept for the session.
interface WebSerialPort { open(o: { baudRate: number }): Promise<void>; close(): Promise<void>; readable: ReadableStream<Uint8Array> | null; writable: WritableStream<Uint8Array> | null }
let webPort: WebSerialPort | null = null

async function webSerialExchange(baud: number, send: number[], waitMs: number): Promise<Uint8Array> {
  const serial = (navigator as unknown as { serial?: { requestPort(): Promise<WebSerialPort> } }).serial
  if (!serial) throw new Error('This browser cannot reach a scale. Use the desktop app, or Chrome/Edge, or type the weight.')
  if (!webPort) webPort = await serial.requestPort()
  const port = webPort
  await port.open({ baudRate: baud })
  try {
    if (send.length && port.writable) { const w = port.writable.getWriter(); await w.write(new Uint8Array(send)); w.releaseLock() }
    const out: number[] = []
    if (port.readable) {
      const reader = port.readable.getReader()
      const timer = setTimeout(() => { void reader.cancel() }, waitMs)
      try {
        for (;;) {
          const { value, done } = await reader.read()
          if (done) break
          if (value) out.push(...value)
          if (out.length > 4096) break
        }
      } finally { clearTimeout(timer); reader.releaseLock() }
    }
    return new Uint8Array(out)
  } finally { await port.close() }
}

/** Weighs on this till's scale. Throws with a readable message when there is no scale or no reading. */
export async function readScale(hw: TerminalHardware | null | undefined): Promise<Reading> {
  const protocol = hw?.scaleProtocol ?? 'continuous'
  const baud = hw?.scaleBaud ?? 9600
  const send = scaleRequest(protocol)
  const wait = protocol === 'continuous' ? 700 : 500
  let bytes: Uint8Array
  if (isDesktopApp()) {
    if (!hw?.scalePort) throw new Error('No scale is set up for this till (Settings → Terminals).')
    bytes = new Uint8Array(await invoke<number[]>('serial_exchange', { port: hw.scalePort, baud, send, waitMs: wait }))
  } else bytes = await webSerialExchange(baud, send, wait)
  const r = parseWeight(bytes)
  if (!r) throw new Error('The scale sent nothing readable. Check its cable and settings, or type the weight.')
  if (r.kg <= 0) throw new Error('Nothing on the scale.')
  return r
}

// ---------------- pole display ----------------

/** Text a 2×20 pole display can show: plain ASCII, cedi as "GHC", cut or padded to 20 characters. */
export function poleText(s: string): string {
  const ascii = s.replace(/₵/g, 'C').normalize('NFKD').replace(/[^\x20-\x7e]/g, '')
  return ascii.slice(0, 20).padEnd(20, ' ')
}

/** Epson DM-D (ESC/POS) commands: reset, clear, line 1, cursor to line 2, line 2. Most pole displays understand them. */
export function poleBytes(line1: string, line2: string): number[] {
  const enc = (s: string) => Array.from(poleText(s), (c) => c.charCodeAt(0))
  return [0x1b, 0x40, 0x0c, ...enc(line1), 0x1f, 0x24, 0x01, 0x02, ...enc(line2)]
}

/** Best effort: a pole display that is off or unplugged must never stop a sale. */
export async function showOnPole(hw: TerminalHardware | null | undefined, line1: string, line2: string): Promise<void> {
  if (!hw?.polePort || !isDesktopApp()) return
  try { await invoke('serial_write', { port: hw.polePort, baud: hw.poleBaud ?? 9600, data: poleBytes(line1, line2) }) } catch { /* ignored */ }
}

/** "Jollof rice        " / "x2        GHC 90.00" style two-column line. */
export function poleRow(left: string, right: string): string {
  const r = poleText(right).trimEnd()
  const l = poleText(left).trimEnd().slice(0, Math.max(0, 19 - r.length))
  return l + ' '.repeat(Math.max(1, 20 - l.length - r.length)) + r
}

// ---------------- labels ----------------

export interface LabelItem { name: string; price: string; barcode?: string | null; sku: string; copies: number }

const DOTS_PER_MM = 8   // 203 dpi, the common label printer resolution

function zplText(s: string) { return s.replace(/[\^~]/g, ' ') }
function tsplText(s: string) { return s.replace(/"/g, "'").replace(/[\r\n]/g, ' ') }
const isEan13 = (code: string) => /^\d{12,13}$/.test(code)

/** ZPL (Zebra and compatibles), one label per item with its copies: name, price, and the barcode (EAN-13 when it is one, else Code 128). */
export function zplLabels(items: LabelItem[], widthMm: number, heightMm: number): string {
  const w = widthMm * DOTS_PER_MM, h = heightMm * DOTS_PER_MM
  const nameH = Math.max(20, Math.round(h * 0.13)), priceH = Math.max(24, Math.round(h * 0.15)), barH = Math.max(30, Math.round(h * 0.28))
  return items.filter((i) => i.copies > 0).map((i) => {
    const code = (i.barcode || i.sku).trim()
    const bar = isEan13(code) ? `^FO16,${h - barH - 34}^BY2^BEN,${barH},Y,N^FD${code.slice(0, 12)}^FS` : `^FO16,${h - barH - 34}^BY2^BCN,${barH},Y,N,N^FD${zplText(code)}^FS`
    return [
      '^XA', '^CI28', `^PW${w}`, `^LL${h}`,
      `^FO16,10^A0N,${nameH},${nameH}^FB${w - 32},2,0,L^FD${zplText(i.name)}^FS`,
      `^FO16,${10 + nameH * 2 + 4}^A0N,${priceH},${priceH}^FD${zplText(i.price)}^FS`,
      bar, `^PQ${Math.min(999, i.copies)}`, '^XZ',
    ].join('\n')
  }).join('\n')
}

/** TSPL (TSC, Xprinter, Gainscha and most low-cost label printers). */
export function tsplLabels(items: LabelItem[], widthMm: number, heightMm: number): string {
  const h = heightMm * DOTS_PER_MM
  const barH = Math.max(30, Math.round(h * 0.32))
  return items.filter((i) => i.copies > 0).map((i) => {
    const code = (i.barcode || i.sku).trim()
    const type = isEan13(code) ? 'EAN13' : '128'
    return [
      `SIZE ${widthMm} mm,${heightMm} mm`, 'GAP 2 mm,0 mm', 'DIRECTION 1', 'CLS',
      `TEXT 16,10,"3",0,1,1,"${tsplText(i.name).slice(0, 40)}"`,
      `TEXT 16,${Math.round(h * 0.3)},"4",0,1,1,"${tsplText(i.price)}"`,
      `BARCODE 16,${h - barH - 30},"${type}",${barH},1,0,2,2,"${tsplText(isEan13(code) ? code.slice(0, 12) : code)}"`,
      `PRINT 1,${Math.min(999, i.copies)}`,
    ].join('\r\n')
  }).join('\r\n') + '\r\n'
}

/** Sends labels to this till's label printer (desktop app). Label fonts are plain ASCII: give prices as "GHS 8.00". */
export async function printLabels(hw: TerminalHardware | null | undefined, items: LabelItem[]): Promise<void> {
  if (!hw?.labelPrinter) throw new Error('No label printer is set up for this till (Settings → Terminals).')
  const w = hw.labelWidthMm ?? 50, h = hw.labelHeightMm ?? 30
  const text = hw.labelLanguage === 'tspl' ? tsplLabels(items, w, h) : zplLabels(items, w, h)
  await printBytes(parseTarget(hw.labelPrinter), new TextEncoder().encode(text))
}

// ---------------- room-lock encoder ----------------

export interface EncoderStatus { configured: boolean; programFound: boolean; actions: string[]; configPath: string; problem?: string | null }
export interface EncoderResult { ok: boolean; card?: string | null; output: string }
export interface EncodeValues { room: string; from: string; until: string; guest: string; card?: string; count?: number }

/** Null when not in the desktop app (keys are then cut on the lock vendor's program and recorded by hand). */
export async function encoderStatus(): Promise<EncoderStatus | null> {
  if (!isDesktopApp()) return null
  return invoke<EncoderStatus>('encoder_status')
}

export async function runEncoder(action: 'issue' | 'erase' | 'read', values: EncodeValues): Promise<EncoderResult> {
  return invoke<EncoderResult>('encoder_run', { action, values: { card: '', count: 1, ...values } })
}

// ---------------- customer display ----------------

export interface DisplayLine { name: string; qty: number; total: number }
export type DisplayState =
  | { kind: 'idle'; brand: string; message?: string }
  | { kind: 'order'; brand: string; lines: DisplayLine[]; subtotal: number; discount: number; tax: number; total: number }
  | { kind: 'paid'; brand: string; total: number; paid: number; change: number }

const CHANNEL = 'osampim-display'
const STORE_KEY = 'osampim.display'
let channel: BroadcastChannel | null = null

/** Tells the customer display (another window of this app on this computer) what to show. */
export function publishDisplay(state: DisplayState) {
  try {
    if (typeof BroadcastChannel !== 'undefined') { channel ??= new BroadcastChannel(CHANNEL); channel.postMessage(state) }
    localStorage.setItem(STORE_KEY, JSON.stringify({ at: Date.now(), state }))
  } catch { /* the display is a nicety */ }
}

export function lastDisplay(): DisplayState | null {
  try { return (JSON.parse(localStorage.getItem(STORE_KEY) ?? 'null') as { state: DisplayState } | null)?.state ?? null } catch { return null }
}

export function subscribeDisplay(onState: (s: DisplayState) => void): () => void {
  const bc = typeof BroadcastChannel !== 'undefined' ? new BroadcastChannel(CHANNEL) : null
  const onMsg = (e: MessageEvent<DisplayState>) => onState(e.data)
  const onStorage = (e: StorageEvent) => { if (e.key === STORE_KEY && e.newValue) { try { onState((JSON.parse(e.newValue) as { state: DisplayState }).state) } catch { /* ignore */ } } }
  bc?.addEventListener('message', onMsg)
  window.addEventListener('storage', onStorage)
  return () => { bc?.removeEventListener('message', onMsg); bc?.close(); window.removeEventListener('storage', onStorage) }
}

export async function openCustomerDisplay(): Promise<void> {
  if (isDesktopApp()) { await invoke('open_customer_display'); return }
  const w = window.open('/display', 'osampim-display', 'popup,width=1024,height=600')
  if (!w) throw new Error('The browser blocked the window. Allow pop-ups for this site, then try again.')
}
