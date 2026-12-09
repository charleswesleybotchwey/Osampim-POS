import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { createBrowserRouter, RouterProvider } from 'react-router-dom'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { Toaster } from 'sonner'
import '../index.css'
import './guest.css'
import { BookingSite } from './BookingSite'
import { BookingView } from './BookingView'
import { QrMenu } from './QrMenu'
import { StayPage } from './StayPage'
import { NotFound } from './shared'

// Guests' own small app: no sign-in, no offline cache, nothing of the staff app is loaded.
document.documentElement.classList.add('guest-page')
const client = new QueryClient({ defaultOptions: { queries: { retry: 1, refetchOnWindowFocus: false } } })
const router = createBrowserRouter([
  { path: '/book', element: <BookingSite /> },
  { path: '/book/b/:token', element: <BookingView /> },
  { path: '/m/:token', element: <QrMenu /> },
  { path: '/stay/:token', element: <StayPage /> },
  { path: '*', element: <NotFound title="Page not found" text="Check the link you were sent, or scan the code again." /> },
])

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={client}>
      <RouterProvider router={router} />
      <Toaster position="top-center" richColors />
    </QueryClientProvider>
  </StrictMode>,
)
