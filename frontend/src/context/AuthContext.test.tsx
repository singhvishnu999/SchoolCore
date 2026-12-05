import { beforeEach, describe, expect, it, vi } from 'vitest'
import { act, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClientProvider } from '@tanstack/react-query'
import { useState } from 'react'
import { auth } from '@/api'
import { clearAuthStorage } from '@/lib/authStorage'
import { createTestQueryClient } from '@/test/utils'
import { AuthProvider, useAuth } from './AuthContext'

vi.mock('@/api')

const adminUser = { id: 'u1', username: 'admin.rps', role: 'Admin', schoolId: 'school-1', schoolName: 'Green Valley Academy' }

function Probe() {
  const { user, loading, login, logout, hasRole } = useAuth()
  const [error, setError] = useState<string | null>(null)
  return (
    <div>
      <p data-testid="status">{loading ? 'loading' : user ? `user:${user.username}` : 'anonymous'}</p>
      <p data-testid="is-admin">{String(hasRole('Admin', 'SuperAdmin'))}</p>
      {error && <p role="alert">{error}</p>}
      <button onClick={() => login('admin.rps', 'pw').then(() => setError(null), (e: Error) => setError(e.message))}>login</button>
      <button onClick={logout}>logout</button>
    </div>
  )
}

function renderAuth() {
  const queryClient = createTestQueryClient()
  // Something cached from a previous session (possibly another school).
  queryClient.setQueryData(['students'], [{ id: 'stale-student' }])
  render(
    <QueryClientProvider client={queryClient}>
      <AuthProvider>
        <Probe />
      </AuthProvider>
    </QueryClientProvider>,
  )
  return { queryClient }
}

describe('AuthProvider', () => {
  beforeEach(() => {
    vi.mocked(auth.getCurrentUser).mockRejectedValue({ problem: { status: 401 } })
    vi.mocked(auth.logout).mockResolvedValue(undefined)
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
})
