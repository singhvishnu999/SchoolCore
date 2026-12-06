import type { ComponentProps, ReactElement, ReactNode } from 'react'
import { render } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom'
import { vi } from 'vitest'
import { ConfirmProvider } from '@/components/common/ConfirmDialog'
import type { AuthUser, Role } from '@/types'

type InitialEntry = NonNullable<ComponentProps<typeof MemoryRouter>['initialEntries']>[number]

export function createTestQueryClient() {
  return new QueryClient({
    defaultOptions: {
      queries: { retry: false, gcTime: Infinity, staleTime: Infinity },
      mutations: { retry: false },
    },
  })
}

/** Shape returned by useAuth(); used with vi.mock('@/context/AuthContext'). */
export interface MockAuth {
  user: AuthUser | null
  loading: boolean
  login: ReturnType<typeof vi.fn>
  logout: ReturnType<typeof vi.fn>
  refreshUser: ReturnType<typeof vi.fn>
  hasRole: (...roles: Role[]) => boolean
}

export function makeUser(role: Role, overrides: Partial<AuthUser> = {}): AuthUser {
  return {
    id: `user-${role.toLowerCase()}`,
    username: `${role.toLowerCase()}.user`,
    role,
    schoolId: role === 'SuperAdmin' ? null : 'school-1',
    schoolName: role === 'SuperAdmin' ? undefined : 'Green Valley Academy',
    currentAcademicYear: role === 'SuperAdmin' ? null : '2026-27',
    ...overrides,
  }
}

export function makeAuth(user: AuthUser | null, overrides: Partial<MockAuth> = {}): MockAuth {
  return {
    user,
    loading: false,
    login: vi.fn(),
    logout: vi.fn(),
    refreshUser: vi.fn().mockResolvedValue(undefined),
    hasRole: (...roles: Role[]) => !!user && roles.includes(user.role),
    ...overrides,
  }
}

/** Renders the current pathname so tests can assert on redirects. */
export function LocationDisplay() {
  const location = useLocation()
  return <div data-testid="location">{location.pathname}</div>
}

interface RenderOptions {
  /** Initial history entry (path string or { pathname, state }). */
  route?: InitialEntry
  /** Route pattern the UI is mounted at, e.g. '/receipts/:id'. */
  path?: string
  /** Extra routes (e.g. redirect targets). */
  extraRoutes?: ReactNode
  queryClient?: QueryClient
}

export function renderWithProviders(ui: ReactElement, options: RenderOptions = {}) {
  const queryClient = options.queryClient ?? createTestQueryClient()
  const route = options.route ?? '/'
  const path = options.path ?? (typeof route === 'string' ? route : route.pathname ?? '/')

  const result = render(
    <QueryClientProvider client={queryClient}>
      <ConfirmProvider>
        <MemoryRouter initialEntries={[route]}>
          <Routes>
            <Route path={path} element={ui} />
            {options.extraRoutes}
          </Routes>
          <LocationDisplay />
        </MemoryRouter>
      </ConfirmProvider>
    </QueryClientProvider>,
  )
  return { ...result, queryClient }
}

/** A promise whose settlement is controlled by the test. */
export function deferred<T>() {
  let resolve!: (value: T) => void
  let reject!: (reason?: unknown) => void
  const promise = new Promise<T>((res, rej) => {
    resolve = res
    reject = rej
  })
  return { promise, resolve, reject }
}
