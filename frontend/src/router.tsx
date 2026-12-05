import { createBrowserRouter, type RouteObject } from 'react-router-dom'
import { AppShell } from '@/components/layout/AppShell'
import { ProtectedRoute, RoleGuard } from '@/components/common/Guards'
import { LoginPage } from '@/pages/LoginPage'
import { DashboardPage } from '@/pages/DashboardPage'
import { StudentsPage } from '@/pages/StudentsPage'
import { ImportStudentsPage } from '@/pages/ImportStudentsPage'
import { StudentLedgerPage } from '@/pages/StudentLedgerPage'
import { CollectFeePage } from '@/pages/CollectFeePage'
import { ReceiptPage } from '@/pages/ReceiptPage'
import { DefaultersPage } from '@/pages/DefaultersPage'
import { ConcessionsPage } from '@/pages/ConcessionsPage'
import { ChargeRulesPage } from '@/pages/ChargeRulesPage'
import { TransportFeesPage } from '@/pages/TransportFeesPage'
import { FeeStructuresPage } from '@/pages/FeeStructuresPage'
import { AuditLogPage } from '@/pages/AuditLogPage'
import { ExtraChargesPage } from '@/pages/ExtraChargesPage'
import { SchoolsPage } from '@/pages/SchoolsPage'
import { UsersPage } from '@/pages/UsersPage'

// Exported separately so tests can mount the real route tree in a memory router.
export const routes: RouteObject[] = [
  { path: '/login', element: <LoginPage /> },
  {
    element: <ProtectedRoute />,
    children: [
      {
        element: <AppShell />,
        children: [
          { path: '/', element: <DashboardPage /> },
          { path: '/students', element: <StudentsPage /> },
          { path: '/students/import', element: <ImportStudentsPage /> },
          { path: '/transport-fees', element: <RoleGuard roles={['SuperAdmin', 'Admin']}><TransportFeesPage /></RoleGuard> },
          { path: '/fee-structures', element: <RoleGuard roles={['SuperAdmin', 'Admin']}><FeeStructuresPage /></RoleGuard> },
          { path: '/students/:id', element: <StudentLedgerPage /> },
          { path: '/extra-charges', element: <ExtraChargesPage /> },
          { path: '/schools', element: <SchoolsPage /> },
          { path: '/collect-fee', element: <RoleGuard roles={['SuperAdmin', 'Admin', 'Staff']}><CollectFeePage /></RoleGuard> },
          { path: '/receipts/:id', element: <ReceiptPage /> },
          { path: '/defaulters', element: <DefaultersPage /> },
          { path: '/concessions', element: <ConcessionsPage /> },
          { path: '/charge-rules', element: <ChargeRulesPage /> },
          { path: '/audit-log', element: <AuditLogPage /> },
          { path: '/users', element: <UsersPage /> },
        ],
      },
    ],
  },
]

export const router = createBrowserRouter(routes)
