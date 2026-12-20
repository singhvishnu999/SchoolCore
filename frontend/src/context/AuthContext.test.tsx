import { beforeEach, describe, expect, it, vi } from 'vitest'
import { act, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClientProvider, useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { auth, studentsApi } from '@/api'
import { clearAuthStorage } from '@/lib/authStorage'
import { useTenantKey } from '@/lib/tenant'
import { createTestQueryClient, deferred } from '@/test/utils'
import { anAuthUser, aStudent } from '@/test/fixtures'
import type { Student } from '@/types'
import { AuthProvider, useAuth } from './AuthContext'

vi.mock('@/api')

const adminUser = anAuthUser({ id: 'u1', username: 'admin.rps', role: 'Admin', schoolId: 'school-1', schoolName: 'Green Valley Academy', currentAcademicYear: null })

function Probe() {
  const { user, loading, login, logout, refreshUser, hasRole } = useAuth()
  const [error, setError] = useState<string | null>(null)
  return (
    <div>
      <p data-testid="status">{loading ? 'loading' : user ? `user:${user.username}` : 'anonymous'}</p>
      <p data-testid="is-admin">{String(hasRole('Admin', 'SuperAdmin'))}</p>
      {error && <p role="alert">{error}</p>}
      <button onClick={() => login('admin.rps', 'pw').then(() => setError(null), (e: Error) => setError(e.message))}>login</button>
      <button onClick={logout}>logout</button>
      <button onClick={() => void refreshUser()}>refresh</button>
      <p data-testid="school">{user?.schoolName ?? ''}|{user?.currentAcademicYear ?? ''}</p>
    </div>
  )
}

/** A page-like consumer: school-scoped data cached under the signed-in user's tenant key. */
function ScopedStudents() {
  const { user } = useAuth()
  const tenantKey = useTenantKey()
  const { data } = useQuery({ queryKey: ['students', tenantKey], queryFn: () => studentsApi.list(), enabled: !!user })
  if (!user) return null
  return <ul aria-label="students">{(data as { name: string }[] | undefined)?.map((s) => <li key={s.name}>{s.name}</li>)}</ul>
}

function renderAuth({ withStudents = false } = {}) {
  const queryClient = createTestQueryClient()
  // Something cached from a previous session (possibly another school).
  queryClient.setQueryData(['students'], [{ id: 'stale-student' }])
  render(
    <QueryClientProvider client={queryClient}>
      <AuthProvider>
        <Probe />
        {withStudents && <ScopedStudents />}
      </AuthProvider>
    </QueryClientProvider>,
  )
  return { queryClient }
}

describe('AuthProvider', () => {
  beforeEach(() => {
    vi.mocked(auth.getCurrentUser).mockRejectedValue({ problem: { status: 401 } })
    vi.mocked(auth.logout).mockResolvedValue({ success: true })
  })

  it('hydrates the current user from /auth/me', async () => {
    vi.mocked(auth.getCurrentUser).mockResolvedValue({ user: adminUser })
    renderAuth()

    expect(screen.getByTestId('status')).toHaveTextContent('loading')
    expect(await screen.findByText('user:admin.rps')).toBeInTheDocument()
    expect(screen.getByTestId('is-admin')).toHaveTextContent('true')
  })

  it('is anonymous when /auth/me fails', async () => {
    renderAuth()
    expect(await screen.findByText('anonymous')).toBeInTheDocument()
    expect(screen.getByTestId('is-admin')).toHaveTextContent('false')
  })

  it('login sets the user and clears the query cache', async () => {
    vi.mocked(auth.login).mockResolvedValue({ user: adminUser })
    const { queryClient } = renderAuth()
    await screen.findByText('anonymous')

    await userEvent.click(screen.getByRole('button', { name: 'login' }))

    expect(await screen.findByText('user:admin.rps')).toBeInTheDocument()
    expect(auth.login).toHaveBeenCalledWith('admin.rps', 'pw')
    expect(queryClient.getQueryData(['students'])).toBeUndefined()
  })

  it('a 429 (normalized ProblemDetails) gives the lockout message', async () => {
    vi.mocked(auth.login).mockRejectedValue({ problem: { status: 429, title: 'Too Many Requests', detail: 'Rate limited' } })
    const { queryClient } = renderAuth()
    await screen.findByText('anonymous')

    await userEvent.click(screen.getByRole('button', { name: 'login' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Too many failed login attempts. Please wait 10 minutes and try again.')
    expect(screen.getByTestId('status')).toHaveTextContent('anonymous')
    // A failed login must not wipe the cache.
    expect(queryClient.getQueryData(['students'])).toBeDefined()
  })

  it('a 429 without a ProblemDetails body (raw axios error) also gives the lockout message', async () => {
    vi.mocked(auth.login).mockRejectedValue({ response: { status: 429 } })
    renderAuth()
    await screen.findByText('anonymous')

    await userEvent.click(screen.getByRole('button', { name: 'login' }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/Too many failed login attempts/)
  })

  it('a generic failure gives "Invalid username or password."', async () => {
    vi.mocked(auth.login).mockRejectedValue({ problem: { status: 401, title: 'Unauthorized' } })
    renderAuth()
    await screen.findByText('anonymous')

    await userEvent.click(screen.getByRole('button', { name: 'login' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Invalid username or password.')
  })

  it('a network failure (no response) says the server could not be reached, not that the password is wrong', async () => {
    vi.mocked(auth.login).mockRejectedValue(new Error('Network Error'))
    renderAuth()
    await screen.findByText('anonymous')

    await userEvent.click(screen.getByRole('button', { name: 'login' }))

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent('Could not reach the server')
    expect(alert).not.toHaveTextContent('Invalid username or password')
  })

  it('a server error (5xx) is not reported as a wrong password', async () => {
    vi.mocked(auth.login).mockRejectedValue({ problem: { status: 500, title: 'Internal Server Error' } })
    renderAuth()
    await screen.findByText('anonymous')

    await userEvent.click(screen.getByRole('button', { name: 'login' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('The server had a problem signing you in')
  })

  it('surfaces the server detail message when one is provided', async () => {
    vi.mocked(auth.login).mockRejectedValue({ problem: { status: 403, detail: 'Your school account is suspended.' } })
    renderAuth()
    await screen.findByText('anonymous')

    await userEvent.click(screen.getByRole('button', { name: 'login' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Your school account is suspended.')
  })

  it('logout calls the API, clears the user and clears the query cache', async () => {
    vi.mocked(auth.getCurrentUser).mockResolvedValue({ user: adminUser })
    const { queryClient } = renderAuth()
    await screen.findByText('user:admin.rps')

    await userEvent.click(screen.getByRole('button', { name: 'logout' }))

    expect(screen.getByTestId('status')).toHaveTextContent('anonymous')
    expect(auth.logout).toHaveBeenCalledTimes(1)
    expect(queryClient.getQueryData(['students'])).toBeUndefined()
  })

  it('a forced logout (e.g. 401 interceptor) clears the user and the query cache', async () => {
    vi.mocked(auth.getCurrentUser).mockResolvedValue({ user: adminUser })
    const { queryClient } = renderAuth()
    await screen.findByText('user:admin.rps')

    act(() => clearAuthStorage())

    await waitFor(() => expect(screen.getByTestId('status')).toHaveTextContent('anonymous'))
    expect(queryClient.getQueryData(['students'])).toBeUndefined()
  })

  it('useAuth throws outside an AuthProvider', () => {
    const spy = vi.spyOn(console, 'error').mockImplementation(() => {})
    expect(() => render(<Probe />)).toThrow('useAuth must be used within AuthProvider')
    spy.mockRestore()
  })

  describe('refreshUser', () => {
    it('re-reads /auth/me and replaces the user', async () => {
      vi.mocked(auth.getCurrentUser).mockResolvedValueOnce({ user: { ...adminUser, currentAcademicYear: '2026-27' } })
      renderAuth()
      expect(await screen.findByText('user:admin.rps')).toBeInTheDocument()
      expect(screen.getByTestId('school')).toHaveTextContent('Green Valley Academy|2026-27')

      vi.mocked(auth.getCurrentUser).mockResolvedValueOnce({ user: { ...adminUser, schoolName: 'Renamed Academy', currentAcademicYear: '2027-28' } })
      await userEvent.setup().click(screen.getByRole('button', { name: 'refresh' }))

      await waitFor(() => expect(screen.getByTestId('school')).toHaveTextContent('Renamed Academy|2027-28'))
      expect(auth.getCurrentUser).toHaveBeenCalledTimes(2)
    })

    it('keeps the current user when the refresh fails', async () => {
      vi.mocked(auth.getCurrentUser).mockResolvedValueOnce({ user: adminUser })
      renderAuth()
      expect(await screen.findByText('user:admin.rps')).toBeInTheDocument()

      vi.mocked(auth.getCurrentUser).mockRejectedValueOnce(new Error('Network Error'))
      await userEvent.setup().click(screen.getByRole('button', { name: 'refresh' }))

      await waitFor(() => expect(auth.getCurrentUser).toHaveBeenCalledTimes(2))
      expect(screen.getByTestId('status')).toHaveTextContent('user:admin.rps')
    })
  })

  describe('cached data never crosses users or schools', () => {
    const schoolAAdmin = anAuthUser({ id: 'u-a', username: 'admin.a', role: 'Admin', schoolId: 'school-1', schoolName: 'School A', currentAcademicYear: null })
    const schoolBAdmin = anAuthUser({ id: 'u-b', username: 'admin.b', role: 'Admin', schoolId: 'school-2', schoolName: 'School B', currentAcademicYear: null })

    it('after logout and login as another school, the previous school data is gone and never shown', async () => {
      vi.mocked(auth.login).mockResolvedValueOnce({ user: schoolAAdmin }).mockResolvedValueOnce({ user: schoolBAdmin })
      vi.mocked(studentsApi.list).mockResolvedValueOnce([aStudent({ name: 'School A Kid' })])
      const { queryClient } = renderAuth({ withStudents: true })
      const user = userEvent.setup()
      await screen.findByText('anonymous')

      await user.click(screen.getByRole('button', { name: 'login' }))
      expect(await screen.findByText('School A Kid')).toBeInTheDocument()

      await user.click(screen.getByRole('button', { name: 'logout' }))
      expect(screen.getByTestId('status')).toHaveTextContent('anonymous')
      // Nothing cached from School A survives the logout.
      expect(queryClient.getQueryCache().getAll().filter((q) => q.state.data !== undefined)).toHaveLength(0)

      const schoolB = deferred<Student[]>()
      vi.mocked(studentsApi.list).mockReturnValueOnce(schoolB.promise)
      await user.click(screen.getByRole('button', { name: 'login' }))
      await screen.findByText('user:admin.b')
      // While School B's request is pending nothing from School A is on screen.
      expect(screen.queryByText('School A Kid')).not.toBeInTheDocument()

      await act(async () => schoolB.resolve([aStudent({ name: 'School B Kid' })]))
      expect(await screen.findByText('School B Kid')).toBeInTheDocument()
      expect(screen.queryByText('School A Kid')).not.toBeInTheDocument()
    })

    it("a request still in flight at logout can't leak into the next user's screen", async () => {
      vi.mocked(auth.login).mockResolvedValueOnce({ user: schoolAAdmin }).mockResolvedValueOnce({ user: schoolBAdmin })
      const slowSchoolA = deferred<Student[]>()
      vi.mocked(studentsApi.list).mockReturnValueOnce(slowSchoolA.promise).mockResolvedValueOnce([aStudent({ name: 'School B Kid' })])
      renderAuth({ withStudents: true })
      const user = userEvent.setup()
      await screen.findByText('anonymous')

      await user.click(screen.getByRole('button', { name: 'login' }))
      await screen.findByText('user:admin.a')
      await user.click(screen.getByRole('button', { name: 'logout' }))
      await user.click(screen.getByRole('button', { name: 'login' }))
      expect(await screen.findByText('School B Kid')).toBeInTheDocument()

      // School A's slow response finally arrives: it belongs to School A's cache scope, not School B's.
      await act(async () => slowSchoolA.resolve([aStudent({ name: 'School A Kid' })]))
      expect(screen.getByText('School B Kid')).toBeInTheDocument()
      expect(screen.queryByText('School A Kid')).not.toBeInTheDocument()
    })

    it('when the same session comes back in another school (refreshUser), the old school data is not reused', async () => {
      vi.mocked(auth.getCurrentUser)
        .mockResolvedValueOnce({ user: schoolAAdmin })
        .mockResolvedValueOnce({ user: { ...schoolAAdmin, schoolId: 'school-2', schoolName: 'School B' } })
      vi.mocked(studentsApi.list).mockResolvedValueOnce([aStudent({ name: 'School A Kid' })]).mockResolvedValueOnce([aStudent({ name: 'School B Kid' })])
      renderAuth({ withStudents: true })
      expect(await screen.findByText('School A Kid')).toBeInTheDocument()

      await userEvent.setup().click(screen.getByRole('button', { name: 'refresh' }))

      expect(await screen.findByText('School B Kid')).toBeInTheDocument()
      expect(screen.queryByText('School A Kid')).not.toBeInTheDocument()
      expect(studentsApi.list).toHaveBeenCalledTimes(2)
    })
  })
})


describe('session expiry (401 mid-session)', () => {
  it('sends the user to /login remembering the page they were on, so signing in returns there', async () => {
    const { MemoryRouter, Route, Routes, useLocation } = await import('react-router-dom')
    const { ProtectedRoute } = await import('@/components/common/Guards')
    function LoginProbe() {
      const location = useLocation()
      return <p data-testid="login-from">{(location.state as { from?: { pathname: string } } | null)?.from?.pathname ?? 'none'}</p>
    }
    vi.mocked(auth.getCurrentUser).mockResolvedValue({ user: adminUser })
    vi.mocked(auth.logout).mockResolvedValue({ success: true })
    render(
      <QueryClientProvider client={createTestQueryClient()}>
        <AuthProvider>
          <MemoryRouter initialEntries={['/students/stu-1']}>
            <Routes>
              <Route path="/login" element={<LoginProbe />} />
              <Route element={<ProtectedRoute />}>
                <Route path="/students/:id" element={<p>Ledger screen</p>} />
              </Route>
            </Routes>
          </MemoryRouter>
        </AuthProvider>
      </QueryClientProvider>,
    )
    expect(await screen.findByText('Ledger screen')).toBeInTheDocument()

    // What the API client does on a 401.
    act(() => clearAuthStorage())

    expect(await screen.findByTestId('login-from')).toHaveTextContent('/students/stu-1')
  })
})
