import { lazy, Suspense, type ComponentType, type ReactNode } from 'react'
import { createBrowserRouter, type RouteObject } from 'react-router-dom'
import { AppShell } from '@/components/layout/AppShell'
import { ProtectedRoute, RoleGuard } from '@/components/common/Guards'
import { LoadingBlock } from '@/components/common/States'

/** Code-split a page module that uses a named export. */
function lazyPage<K extends string>(load: () => Promise<Record<K, ComponentType>>, name: K) {
  return lazy(() => load().then((module) => ({ default: module[name] })))
}

const LoginPage = lazyPage(() => import('@/pages/LoginPage'), 'LoginPage')
const DashboardPage = lazyPage(() => import('@/pages/DashboardPage'), 'DashboardPage')
const StudentsPage = lazyPage(() => import('@/pages/StudentsPage'), 'StudentsPage')
const ImportStudentsPage = lazyPage(() => import('@/pages/ImportStudentsPage'), 'ImportStudentsPage')
const StudentLedgerPage = lazyPage(() => import('@/pages/StudentLedgerPage'), 'StudentLedgerPage')
const CollectFeePage = lazyPage(() => import('@/pages/CollectFeePage'), 'CollectFeePage')
const ReceiptPage = lazyPage(() => import('@/pages/ReceiptPage'), 'ReceiptPage')
const DefaultersPage = lazyPage(() => import('@/pages/DefaultersPage'), 'DefaultersPage')
const ConcessionsPage = lazyPage(() => import('@/pages/ConcessionsPage'), 'ConcessionsPage')
const ReportsPage = lazyPage(() => import('@/pages/ReportsPage'), 'ReportsPage')
const ChargeRulesPage = lazyPage(() => import('@/pages/ChargeRulesPage'), 'ChargeRulesPage')
const TransportFeesPage = lazyPage(() => import('@/pages/TransportFeesPage'), 'TransportFeesPage')
const FeeStructuresPage = lazyPage(() => import('@/pages/FeeStructuresPage'), 'FeeStructuresPage')
const AuditLogPage = lazyPage(() => import('@/pages/AuditLogPage'), 'AuditLogPage')
const ExtraChargesPage = lazyPage(() => import('@/pages/ExtraChargesPage'), 'ExtraChargesPage')
const SchoolsPage = lazyPage(() => import('@/pages/SchoolsPage'), 'SchoolsPage')
const SchoolSetupWizardPage = lazyPage(() => import('@/pages/SchoolSetupWizardPage'), 'SchoolSetupWizardPage')
const UsersPage = lazyPage(() => import('@/pages/UsersPage'), 'UsersPage')
const StartNewYearPage = lazyPage(() => import('@/pages/StartNewYearPage'), 'StartNewYearPage')

export const PAGE_LOADING_LABEL = 'Loading page…'

function page(element: ReactNode) {
  return <Suspense fallback={<LoadingBlock label={PAGE_LOADING_LABEL} />}>{element}</Suspense>
}

// Exported separately so tests can mount the real route tree in a memory router.
export const routes: RouteObject[] = [
  { path: '/login', element: page(<LoginPage />) },
  {
    element: <ProtectedRoute />,
    children: [
      {
        element: <AppShell />,
        children: [
          { path: '/', element: page(<DashboardPage />) },
          { path: '/students', element: page(<StudentsPage />) },
          { path: '/students/import', element: page(<ImportStudentsPage />) },
          { path: '/transport-fees', element: page(<RoleGuard roles={['SuperAdmin', 'Admin']}><TransportFeesPage /></RoleGuard>) },
          { path: '/fee-structures', element: page(<RoleGuard roles={['SuperAdmin', 'Admin']}><FeeStructuresPage /></RoleGuard>) },
          { path: '/students/:id', element: page(<StudentLedgerPage />) },
          { path: '/extra-charges', element: page(<ExtraChargesPage />) },
          // SuperAdmin manages every school; an Admin gets "My School" (only their own). Staff: no access.
          { path: '/schools', element: page(<RoleGuard roles={['SuperAdmin', 'Admin']}><SchoolsPage /></RoleGuard>) },
          // New-school setup wizard: SuperAdmin only (create at /schools/new, resume at /schools/:id/setup).
          { path: '/schools/new', element: page(<RoleGuard roles={['SuperAdmin']}><SchoolSetupWizardPage /></RoleGuard>) },
          { path: '/schools/:id/setup', element: page(<RoleGuard roles={['SuperAdmin']}><SchoolSetupWizardPage /></RoleGuard>) },
          { path: '/collect-fee', element: page(<RoleGuard roles={['SuperAdmin', 'Admin', 'Staff']}><CollectFeePage /></RoleGuard>) },
          { path: '/receipts/:id', element: page(<ReceiptPage />) },
          { path: '/defaulters', element: page(<DefaultersPage />) },
          { path: '/concessions', element: page(<ConcessionsPage />) },
          // Staff get the daily collection and defaulter list; the page shows each role only the reports it may run.
          { path: '/reports', element: page(<RoleGuard roles={['SuperAdmin', 'Admin', 'Staff']}><ReportsPage /></RoleGuard>) },
          { path: '/charge-rules', element: page(<ChargeRulesPage />) },
          { path: '/audit-log', element: page(<AuditLogPage />) },
          { path: '/users', element: page(<UsersPage />) },
          // Start new academic year: Admin for their own school, SuperAdmin for any school. Staff: no access.
          { path: '/academic-year', element: page(<RoleGuard roles={['SuperAdmin', 'Admin']}><StartNewYearPage /></RoleGuard>) },
        ],
      },
    ],
  },
]

export const router = createBrowserRouter(routes)
