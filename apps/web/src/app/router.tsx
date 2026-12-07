import { createBrowserRouter, Navigate } from 'react-router-dom'
import { AppShell } from '@/components/layout/AppShell'
import { RequireAuth, RequirePermission } from './guards'
import { LoginPage } from '@/features/auth/LoginPage'
import { PinLoginPage } from '@/features/auth/PinLoginPage'
import { DeviceSetupPage } from '@/features/auth/DeviceSetupPage'
import { ChangePasswordPage } from '@/features/auth/ChangePasswordPage'
import { DashboardPage } from '@/features/dashboard/DashboardPage'
import { SettingsLayout } from '@/features/settings/SettingsLayout'
import { CompanyPage } from '@/features/settings/CompanyPage'
import { OutletsPage } from '@/features/settings/OutletsPage'
import { TerminalsPage } from '@/features/settings/TerminalsPage'
import { TaxesPage } from '@/features/settings/TaxesPage'
import { UsersPage } from '@/features/settings/UsersPage'
import { RolesPage } from '@/features/settings/RolesPage'
import { SystemPage } from '@/features/settings/SystemPage'
import { CatalogueLayout } from '@/features/catalogue/CatalogueLayout'
import { ProductsPage } from '@/features/catalogue/ProductsPage'
import { CategoriesPage } from '@/features/catalogue/CategoriesPage'
import { ModifierGroupsPage } from '@/features/catalogue/ModifierGroupsPage'
import { PosPage } from '@/features/pos/PosPage'

export const router = createBrowserRouter([
  { path: '/login', element: <LoginPage /> },
  { path: '/pin', element: <PinLoginPage /> },
  { path: '/device-setup', element: <DeviceSetupPage /> },
  {
    element: <RequireAuth />,
    children: [
      { path: '/change-password', element: <ChangePasswordPage /> },
      { element: <RequirePermission permission="sales.sell" />, children: [{ path: '/pos', element: <PosPage /> }] },
      {
        element: <AppShell />,
        children: [
          { path: '/', element: <DashboardPage /> },
          {
            element: <RequirePermission permission="catalogue.view" />,
            children: [
              {
                path: '/catalogue',
                element: <CatalogueLayout />,
                children: [
                  { index: true, element: <Navigate to="products" replace /> },
                  { path: 'products', element: <ProductsPage /> },
                  { path: 'categories', element: <CategoriesPage /> },
                  { path: 'modifiers', element: <ModifierGroupsPage /> },
                ],
              },
            ],
          },
          {
            element: <RequirePermission permission="org.view" />,
            children: [
              {
                path: '/settings',
                element: <SettingsLayout />,
                children: [
                  { index: true, element: <Navigate to="company" replace /> },
                  { path: 'company', element: <CompanyPage /> },
                  { path: 'outlets', element: <OutletsPage /> },
                  { path: 'terminals', element: <TerminalsPage /> },
                  { path: 'taxes', element: <TaxesPage /> },
                  { path: 'users', element: <UsersPage /> },
                  { path: 'roles', element: <RolesPage /> },
                  { path: 'system', element: <SystemPage /> },
                ],
              },
            ],
          },
        ],
      },
    ],
  },
  { path: '*', element: <Navigate to="/" replace /> },
])
