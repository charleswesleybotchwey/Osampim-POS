export type Theme = 'light' | 'dark' | 'system'
const KEY = 'osampim.theme'

export function getTheme(): Theme {
  try { return (localStorage.getItem(KEY) as Theme) || 'system' } catch { return 'system' }
}

export function applyTheme(theme: Theme) {
  const prefersDark = window.matchMedia?.('(prefers-color-scheme: dark)').matches
  const dark = theme === 'dark' || (theme === 'system' && prefersDark)
  document.documentElement.classList.toggle('dark', dark)
  document.querySelector('meta[name="theme-color"]')?.setAttribute('content', dark ? '#1b2431' : '#f5f6fa')
}

export function setTheme(theme: Theme) {
  try { localStorage.setItem(KEY, theme) } catch { /* private mode */ }
  applyTheme(theme)
}

export function initTheme() {
  applyTheme(getTheme())
  window.matchMedia?.('(prefers-color-scheme: dark)').addEventListener('change', () => applyTheme(getTheme()))
}
