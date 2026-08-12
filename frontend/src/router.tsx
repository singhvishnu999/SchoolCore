import { createBrowserRouter } from 'react-router-dom'
import { AppShell } from '@/components/layout/AppShell'
import { ProtectedRoute } from '@/components/common/Guards'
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

export const router = createBrowserRouter([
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
          { path: '/transport-fees', element: <TransportFeesPage /> },
          { path: '/fee-structures', element: <FeeStructuresPage /> },
          { path: '/students/:id', element: <StudentLedgerPage /> },
          { path: '/extra-charges', element: <ExtraChargesPage /> },
          { path: '/schools', element: <SchoolsPage /> },
          { path: '/collect-fee', element: <CollectFeePage /> },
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
)