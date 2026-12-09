import path from 'node:path'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
import { VitePWA } from 'vite-plugin-pwa'
import { defineConfig, type Plugin } from 'vite'

/** The guests' pages (booking site, QR menus, stay pages) are a separate light page: /book…, /m/… and /stay/… are served guest.html, like the API server does. */
const guestPages = (): Plugin => {
  const rewrite = (req: { url?: string }, _res: unknown, next: () => void) => {
    if (req.url && /^\/(book(\/|\?|$)|m\/|stay\/)/.test(req.url)) req.url = '/guest.html'
    next()
  }
  return { name: 'guest-pages', configureServer: (s) => { s.middlewares.use(rewrite) }, configurePreviewServer: (s) => { s.middlewares.use(rewrite) } }
}

// https://vite.dev/config/
export default defineConfig({
  plugins: [
    guestPages(),
    react(),
    tailwindcss(),
    VitePWA({
      registerType: 'autoUpdate',
      includeAssets: ['favicon.svg', 'icons/*.png'],
      manifest: {
        name: 'Osampim POS',
        short_name: 'Osampim',
        description: 'Hotel, restaurant and bar point of sale',
        theme_color: '#0f172a',
        background_color: '#0f172a',
        display: 'standalone',
        orientation: 'any',
        start_url: '/',
        icons: [
          { src: '/icons/icon-192.png', sizes: '192x192', type: 'image/png' },
          { src: '/icons/icon-512.png', sizes: '512x512', type: 'image/png' },
          { src: '/icons/icon-512.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' },
        ],
      },
      workbox: {
        // App shell is precached; API calls are never cached by the SW (Dexie handles offline data).
        globPatterns: ['**/*.{js,css,html,svg,png,woff2}'],
        navigateFallback: '/index.html',
        navigateFallbackDenylist: [/^\/api\//, /^\/hubs\//, /^\/swagger/, /^\/book(\/|$)/, /^\/m\//, /^\/stay\//],
        runtimeCaching: [],
      },
      devOptions: { enabled: false },
    }),
  ],
  define: { __APP_VERSION__: JSON.stringify(process.env.npm_package_version ?? '0.0.0') },
  resolve: { alias: { '@': path.resolve(import.meta.dirname, './src') } },
  server: {
    port: 5173,
    host: true,
    proxy: {
      '/api': { target: 'http://localhost:5000', changeOrigin: true },
      '/hubs': { target: 'http://localhost:5000', changeOrigin: true, ws: true },
    },
  },
  build: {
    sourcemap: false,
    chunkSizeWarningLimit: 1200,
    rollupOptions: { input: { main: path.resolve(import.meta.dirname, 'index.html'), guest: path.resolve(import.meta.dirname, 'guest.html') } },
  },
})
