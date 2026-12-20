import { beforeAll, describe, expect, it, vi } from 'vitest'
import { act, render, screen, waitFor } from '@testing-library/react'
import { QueryClientProvider } from '@tanstack/react-query'
import { createMemoryRouter, RouterProvider } from 'react-router-dom'
import { ConfirmProvider } from '@/components/common/ConfirmDialog'
import { createTestQueryClient, makeAuth, makeUser, type MockAuth } from '@/test/utils'
import type { Role } from '@/types'
import { PAGE_LOADING_LABEL, routes } from './router'

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

// No backend: simple list endpoints resolve empty, everything else stays pending (pages show loading).
vi.mock('@/api', () => {
  const pendingApi = () =>
    new Proxy({}, {
      get: (_target, method) => () =>
        method === 'list' || method === 'classes' ? Promise.resolve([]) : new Promise(() => {}),
    })
  return {
    auth: pendingApi(),
    studentsApi: pendingApi(),
    paymentsApi: pendingApi(),
    dashboardsApi: pendingApi(),
    chargeRulesApi: pendingApi(),
    chargeTypesApi: pendingApi(),
    transportFeesApi: pendingApi(),
    feeStructuresApi: pendingApi(),
    auditLogApi: pendingApi(),
    usersApi: pendingApi(),
    schoolsApi: pendingApi(),
    apiClient: pendingApi(),
  }
})

// Pages are lazy-loaded; import them once up front so the first test doesn't pay the transform cost.
beforeAll(async () => {
  await Promise.all([
    import('@/pages/LoginPage'), import('@/pages/DashboardPage'), import('@/pages/StudentsPage'), import('@/pages/ImportStudentsPage'),
    import('@/pages/StudentLedgerPage'), import('@/pages/CollectFeePage'), import('@/pages/ReceiptPage'), import('@/pages/DefaultersPage'),
    import('@/pages/ConcessionsPage'), import('@/pages/ChargeRulesPage'), import('@/pages/TransportFeesPage'), import('@/pages/FeeStructuresPage'),
    import('@/pages/AuditLogPage'), import('@/pages/ExtraChargesPage'), import('@/pages/SchoolsPage'), import('@/pages/UsersPage'), import('@/pages/SchoolSetupWizardPage'),
  ])
}, 30_000)

/** Wait for the lazy page chunk, then let resolved queries settle so late-rendering guards get a chance to show. */
async function settle() {
  await waitFor(() => expect(screen.queryByText(PAGE_LOADING_LABEL)).not.toBeInTheDocument())
  await act(() => new Promise((resolve) => setTimeout(resolve, 0)))
}

function renderAt(path: string, role: Role | null) {
  authState.current = makeAuth(role ? makeUser(role) : null)
  const router = createMemoryRouter(routes, { initialEntries: [path] })
  render(
    <QueryClientProvider client={createTestQueryClient()}>
      <ConfirmProvider>
        <RouterProvider router={router} />
      </ConfirmProvider>
    </QueryClientProvider>,
  )
  return router
}

const RESTRICTED = 'Restricted'

// Screens only Admin / SuperAdmin may open (route-level or page-level RoleGuard).
const adminOnlyRoutes = [
  '/transport-fees',
  '/fee-structures',
  '/audit-log',
  '/users',
  '/charge-rules',
  '/concessions',
  '/extra-charges',
  '/schools',
  '/academic-year',
]

describe('route access control', () => {
  describe.each(['/schools/new', '/schools/school-1/setup'])('%s (setup wizard, SuperAdmin only)', (path) => {
    it.each<Role>(['Admin', 'Staff'])('blocks %s', async (role) => {
      renderAt(path, role)
      expect(await screen.findByText(RESTRICTED)).toBeInTheDocument()
    })

    it('allows SuperAdmin', async () => {
      renderAt(path, 'SuperAdmin')
      await settle()
      expect(screen.queryByText(RESTRICTED)).not.toBeInTheDocument()
      expect(screen.getByRole('banner')).toHaveTextContent('School Setup')
    })
  })

  describe.each(adminOnlyRoutes)('%s', (path) => {
    it('blocks Staff', async () => {
      renderAt(path, 'Staff')
      expect(await screen.findByText(RESTRICTED)).toBeInTheDocument()
    })

    it.each<Role>(['Admin', 'SuperAdmin'])('allows %s', async (role) => {
      renderAt(path, role)
      await settle()
      expect(screen.queryByText(RESTRICTED)).not.toBeInTheDocument()
      expect(screen.getByRole('banner')).toBeInTheDocument() // AppShell rendered
    })
  })

  describe('/collect-fee', () => {
    it.each<Role>(['Staff', 'Admin', 'SuperAdmin'])('allows %s', async (role) => {
      renderAt('/collect-fee', role)
      expect(await screen.findByRole('button', { name: /Collect Fee & Generate Receipt/ })).toBeInTheDocument()
      expect(screen.queryByText(RESTRICTED)).not.toBeInTheDocument()
    })
  })

  it.each(['/', '/students', '/defaulters'])('Staff can open %s', async (path) => {
    renderAt(path, 'Staff')
    await settle()
    expect(screen.queryByText(RESTRICTED)).not.toBeInTheDocument()
  })

  it.each(['/', '/students', '/collect-fee', '/audit-log', '/receipts/abc'])(
    'redirects unauthenticated users from %s to /login, remembering where they came from',
    async (path) => {
      const router = renderAt(path, null)
      expect(router.state.location.pathname).toBe('/login')
      expect((router.state.location.state as { from?: { pathname: string } })?.from?.pathname).toBe(path)
      expect(await screen.findByRole('button', { name: 'Sign in' })).toBeInTheDocument()
    },
  )

  it('renders nothing while the session is still loading', () => {
    authState.current = { ...makeAuth(null), loading: true }
    const router = createMemoryRouter(routes, { initialEntries: ['/students'] })
    const { container } = render(
      <QueryClientProvider client={createTestQueryClient()}>
        <RouterProvider router={router} />
      </QueryClientProvider>,
    )
    expect(router.state.location.pathname).toBe('/students')
    expect(container).toBeEmptyDOMElement()
  })
})

describe('lazy-loaded routes', () => {
  it('renders the app shell immediately and the lazy page once its chunk has loaded', async () => {
    renderAt('/defaulters', 'Admin')
    expect(screen.getByRole('banner')).toBeInTheDocument()
    await settle()
    expect(screen.queryByText(PAGE_LOADING_LABEL)).not.toBeInTheDocument()
  })
})
