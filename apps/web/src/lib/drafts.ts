/**
 * Drafts: what someone has typed into a set-up form is kept on this device until they press Save, so a closed dialog,
 * a refresh or a trip to another page does not lose it. Opt-in: only forms marked `data-draft` take part, and never a
 * form with a password field. A draft is put back only into the form it came from in the state it started from
 * (the same blank "new" form, or the same record unchanged), so one record's draft cannot land in another.
 */
import { useSession } from '@/stores/session'

type Field = HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement
interface Draft { sig: string; from: unknown[]; values: unknown[]; at: number }

const PREFIX = 'osampim.draft.'
const SKIP = new Set(['password', 'file', 'hidden', 'submit', 'button', 'reset', 'image'])
const MAX_AGE = 14 * 24 * 3600_000

const fields = (form: HTMLFormElement): Field[] =>
  Array.from(form.elements).filter((el): el is Field =>
    (el instanceof HTMLInputElement && !SKIP.has(el.type)) || el instanceof HTMLSelectElement || el instanceof HTMLTextAreaElement)
const kind = (el: Field) => (el instanceof HTMLInputElement ? `i:${el.type}` : el instanceof HTMLSelectElement ? 's' : 't')
const read = (el: Field): unknown => (el instanceof HTMLInputElement && (el.type === 'checkbox' || el.type === 'radio') ? el.checked : el.value)
const signature = (fs: Field[]) => fs.map(kind).join(',')
const same = (a: unknown[], b: unknown[]) => a.length === b.length && a.every((v, i) => v === b[i])
const hasSecret = (form: HTMLFormElement) => !!form.querySelector('input[type=password]')

function keyOf(form: HTMLFormElement): string {
  const user = useSession.getState().user?.id ?? 'anon'
  const dialog = form.closest('[role=dialog]')
  const title = dialog?.querySelector('h1,h2,h3')?.textContent?.trim() ?? ''
  const index = Array.from(document.querySelectorAll('form[data-draft]')).indexOf(form)
  const name = form.dataset.draft && form.dataset.draft !== 'true' ? form.dataset.draft : String(index)
  return `${PREFIX}${user}|${location.pathname}|${title}|${name}`
}

function load(key: string): Draft | null {
  try {
    const d = JSON.parse(localStorage.getItem(key) ?? 'null') as Draft | null
    if (d && Date.now() - d.at > MAX_AGE) { localStorage.removeItem(key); return null }
    return d
  } catch { return null }
}
const store = (key: string, d: Draft) => { try { localStorage.setItem(key, JSON.stringify(d)) } catch { /* storage full or off: drafts are a convenience */ } }
const drop = (key: string) => { try { localStorage.removeItem(key) } catch { /* nothing to do */ } }

/** Sets a field the way typing would, so the page's own handlers run. */
function put(el: Field, v: unknown) {
  if (el.disabled) return
  if (el instanceof HTMLInputElement && (el.type === 'checkbox' || el.type === 'radio')) { if (el.checked !== v) el.click(); return }
  const proto = el instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : el instanceof HTMLSelectElement ? HTMLSelectElement.prototype : HTMLInputElement.prototype
  Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, String(v ?? ''))
  el.dispatchEvent(new Event(el instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true }))
}

const tick = () => new Promise<void>((r) => setTimeout(r, 0))

/** Writes values into the form one field at a time, letting the page re-render between fields (its handlers read the latest state). */
async function replay(form: HTMLFormElement, kinds: string[], values: unknown[]) {
  for (let i = 0; i < values.length; i++) {
    const el = fields(form)[i]
    if (!form.isConnected || !el || kind(el) !== kinds[i]) return
    if (read(el) !== values[i]) { put(el, values[i]); await tick() }
  }
}

interface Watch { key: string; from: unknown[]; sig: string; busy: boolean; save?: number; clear?: number }
const watched = new WeakMap<HTMLFormElement, Watch>()

/**
 * Says inside the form that a draft was put back, with a way to throw it away. It sits in the form (not in a toast) because an open
 * dialog blocks clicks on everything outside it. Added as the last child, where React's own updates to the form leave it alone.
 */
function notice(form: HTMLFormElement, w: Watch) {
  form.querySelector('[data-draft-note]')?.remove()
  const bar = document.createElement('div')
  bar.dataset.draftNote = ''
  bar.setAttribute('role', 'status')
  bar.className = 'flex flex-wrap items-center justify-between gap-2 rounded-lg border border-dashed border-primary/40 bg-primary/5 px-3 py-2 text-xs text-muted-foreground'
  const text = document.createElement('span')
  text.textContent = 'Your unsaved draft was put back. It is kept on this device until you save.'
  const discard = document.createElement('button')
  discard.type = 'button'
  discard.className = 'font-semibold text-primary underline-offset-2 hover:underline'
  discard.textContent = 'Discard draft'
  discard.addEventListener('click', () => {
    drop(w.key); bar.remove(); w.busy = true
    void replay(form, w.sig.split(','), w.from).finally(() => { w.busy = false })
  })
  bar.append(text, discard)
  form.append(bar)
}

async function adopt(form: HTMLFormElement) {
  if (watched.has(form) || hasSecret(form)) return
  const w: Watch = { key: '', from: [], sig: '', busy: true }
  watched.set(form, w)
  await new Promise((r) => setTimeout(r, 120))          // let the form fill in what it opens with
  if (!form.isConnected) return
  const fs = fields(form)
  w.key = keyOf(form); w.from = fs.map(read); w.sig = signature(fs)
  const d = load(w.key)
  if (d && d.sig === w.sig && same(d.from, w.from) && !same(d.values, w.from)) {
    await replay(form, d.sig.split(','), d.values)
    notice(form, w)
  }
  w.busy = false
}

function onInput(e: Event) {
  if (!e.isTrusted) return
  const form = (e.target as Element | null)?.closest?.('form[data-draft]') as HTMLFormElement | null
  const w = form && watched.get(form)
  if (!form || !w || w.busy) return
  // Typing after a refused save keeps the draft. A 'change' does not count: one fires by itself when the form closes with a field still focused.
  if (e.type === 'input') window.clearInterval(w.clear)
  window.clearTimeout(w.save)
  w.save = window.setTimeout(() => {
    if (!form.isConnected) return
    const fs = fields(form); const values = fs.map(read)
    // Fields can come and go as the form is filled in; a draft is only kept while the form still has the shape it opened with.
    if (signature(fs) !== w.sig || same(values, w.from)) drop(w.key)
    else store(w.key, { sig: w.sig, from: w.from, values, at: Date.now() })
  }, 350)
}

function onSubmit(e: Event) {
  const form = e.target as HTMLFormElement
  const w = watched.get(form)
  if (!w) return
  window.clearTimeout(w.save); window.clearInterval(w.clear)
  // Save was pressed. The draft goes once the save is seen to have worked: the form closes, or empties for the next entry.
  // If the save is refused the form stays as it is, and so does the draft.
  let tries = 0
  w.clear = window.setInterval(() => {
    const gone = !form.isConnected
    if (gone || same(fields(form).map(read), w.from)) { drop(w.key); form.querySelector('[data-draft-note]')?.remove() }
    if (gone || ++tries >= 40) window.clearInterval(w.clear)
  }, 300)
}

let started = false
/** Starts watching for forms marked data-draft. Call once, when the signed-in shell mounts. */
export function startDrafts() {
  if (started || typeof document === 'undefined') return
  started = true
  const scan = (root: ParentNode) => root.querySelectorAll?.('form[data-draft]').forEach((f) => void adopt(f as HTMLFormElement))
  scan(document)
  new MutationObserver((list) => {
    for (const m of list) m.addedNodes.forEach((n) => { if (n instanceof HTMLElement) { if (n.matches('form[data-draft]')) void adopt(n as HTMLFormElement); else scan(n) } })
  }).observe(document.body, { childList: true, subtree: true })
  document.addEventListener('input', onInput, true)
  document.addEventListener('change', onInput, true)
  document.addEventListener('submit', onSubmit, true)
}
