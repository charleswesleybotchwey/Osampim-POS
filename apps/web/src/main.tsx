import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { RouterProvider } from 'react-router-dom'
import { registerSW } from 'virtual:pwa-register'
import './index.css'
import { Providers } from './app/providers'
import { router } from './app/router'
import { initTheme } from './lib/theme'
import { applyCachedBranding } from './lib/branding'
import { findMovedServer } from './lib/discovery'

initTheme()
applyCachedBranding()
registerSW({ immediate: true })
// Desktop tills: if the server PC got a new address, find it again.
void findMovedServer()

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <Providers>
      <RouterProvider router={router} />
    </Providers>
  </StrictMode>,
)
