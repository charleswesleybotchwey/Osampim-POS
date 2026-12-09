/**
 * Minimal ESC/POS encoder for 58/80 mm thermal receipt printers (Epson-compatible command set).
 * Produces bytes; transport is handled by lib/printer.ts (Tauri → spooler/TCP).
 */
const ESC = 0x1b, GS = 0x1d

export class EscPos {
  private bytes: number[] = []
  readonly cols: number
  constructor(paperWidthMm = 80) {
    this.cols = paperWidthMm <= 58 ? 32 : 48
    this.bytes.push(ESC, 0x40) // initialise
    this.bytes.push(ESC, 0x74, 0x10) // code page 1252 (PC1252) for GH₵ fallback handled in text()
  }
  private push(...b: number[]) { this.bytes.push(...b); return this }
  align(a: 'left' | 'center' | 'right') { return this.push(ESC, 0x61, a === 'left' ? 0 : a === 'center' ? 1 : 2) }
  bold(on: boolean) { return this.push(ESC, 0x45, on ? 1 : 0) }
  size(w: 1 | 2, h: 1 | 2) { return this.push(GS, 0x21, ((w - 1) << 4) | (h - 1)) }
  feed(n = 1) { return this.push(ESC, 0x64, n) }
  cut() { return this.push(GS, 0x56, 66, 0) } // partial cut with feed
  drawer() { return this.push(ESC, 0x70, 0, 25, 250) } // kick pin 2
  text(s: string) {
    // Thermal printers rarely have the cedi glyph; print "GHS" instead. Strip other non-Latin-1 chars.
    const safe = s.replace(/GH₵/g, 'GHS ').replace(/₵/g, 'C')
    for (const ch of safe) {
      const c = ch.charCodeAt(0)
      this.bytes.push(c < 256 ? c : 0x3f)
    }
    return this
  }
  line(s = '') { return this.text(s).push(0x0a) }
  row(left: string, right: string) {
    const r = right.slice(0, this.cols)
    const l = left.slice(0, Math.max(0, this.cols - r.length - 1))
    return this.line(l + ' '.repeat(Math.max(1, this.cols - l.length - r.length)) + r)
  }
  rule(ch = '-') { return this.line(ch.repeat(this.cols)) }
  wrap(s: string, indent = 0) {
    const width = this.cols - indent
    const words = s.split(/\s+/)
    let cur = ''
    for (const w of words) {
      if ((cur + ' ' + w).trim().length > width) { this.line(' '.repeat(indent) + cur.trim()); cur = w }
      else cur = (cur + ' ' + w).trim()
    }
    if (cur) this.line(' '.repeat(indent) + cur)
    return this
  }
  /** A QR code printed by the printer itself (GS ( k, model 2, error level M). */
  qr(data: string, size = 5) {
    const bytes = Array.from(new TextEncoder().encode(data)).slice(0, 700)
    const len = bytes.length + 3
    this.push(GS, 0x28, 0x6b, 4, 0, 49, 65, 50, 0)            // model 2
    this.push(GS, 0x28, 0x6b, 3, 0, 49, 67, Math.min(8, Math.max(3, size))) // module size
    this.push(GS, 0x28, 0x6b, 3, 0, 49, 69, 49)               // error correction M
    this.push(GS, 0x28, 0x6b, len & 0xff, len >> 8, 49, 80, 48, ...bytes)
    return this.push(GS, 0x28, 0x6b, 3, 0, 49, 81, 48)        // print
  }
  build(): Uint8Array { return Uint8Array.from(this.bytes) }
}
