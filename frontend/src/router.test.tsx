import { describe, expect, it, vi } from 'vitest'
import { act, render, screen } from '@testing-library/react'
import { QueryClientProvider } from '@tanstack/react-query'
import { createMemoryRouter, RouterProvider } from 'react-router-dom'
import { ConfirmProvider } from '@/components/common/ConfirmDialog'
import { createTestQueryClient, makeAuth, makeUser, type MockAuth } from '@/test/utils'
import type { Role } from '@/types'
import { routes } from './router'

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

/** Let resolved queries settle so late-rendering guards get a chance to show. */
async function settle() {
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
]

describe('route access control', () => {
  describe.each(adminOnlyRoutes)('%s', (path) => {
    it.each<Role>(['Staff', 'Accountant'])('blocks %s', async (role) => {
      renderAt(path, role)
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
    it.each<Role>(['Staff', 'Admin', 'SuperAdmin'])('allows %s', (role) => {
      renderAt('/collect-fee', role)
      expect(screen.queryByText(RESTRICTED)).not.toBeInTheDocument()
      expect(screen.getByRole('button', { name: /Collect Fee & Generate Receipt/ })).toBeInTheDocument()
    })

    it('blocks Accountant', () => {
      renderAt('/collect-fee', 'Accountant')
      expect(screen.getByText(RESTRICTED)).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: /Collect Fee & Generate Receipt/ })).not.toBeInTheDocument()
    })
  })

  it.each(['/', '/students', '/defaulters'])('Staff can open %s', async (path) => {
    renderAt(path, 'Staff')
    await settle()
    expect(screen.queryByText(RESTRICTED)).not.toBeInTheDocument()
  })

  it.each(['/', '/students', '/collect-fee', '/audit-log', '/receipts/abc'])(
    'redirects unauthenticated users from %s to /login, remembering where they came from',
    (path) => {
      const router = renderAt(path, null)
      expect(router.state.location.pathname).toBe('/login')
      expect((router.state.location.state as { from?: { pathname: string } })?.from?.pathname).toBe(path)
      expect(screen.getByRole('button', { name: 'Sign in' })).toBeInTheDocument()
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
