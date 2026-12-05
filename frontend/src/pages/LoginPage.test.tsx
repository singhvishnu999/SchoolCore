import { describe, expect, it, vi } from 'vitest'
import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { Route } from 'react-router-dom'
import { deferred, makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import { LoginPage } from './LoginPage'

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

const targets = (
  <>
    <Route path="/" element={<p>Dashboard screen</p>} />
    <Route path="/fee-structures" element={<p>Fee structures screen</p>} />
  </>
)

function renderLogin(from?: string) {
  return renderWithProviders(<LoginPage />, {
    route: { pathname: '/login', state: from ? { from: { pathname: from } } : undefined },
    path: '/login',
    extraRoutes: targets,
  })
}

async function signIn(username = 'admin.rps', password = 'secret') {
  const user = userEvent.setup()
  await user.type(screen.getByLabelText('Username'), username)
  await user.type(screen.getByLabelText('Password'), password)
  await user.click(screen.getByRole('button', { name: 'Sign in' }))
}

describe('LoginPage', () => {
  it('sends the user back to the page they originally requested', async () => {
    authState.current = makeAuth(null, { login: vi.fn().mockResolvedValue(undefined) })
    renderLogin('/fee-structures')

    await signIn('admin.rps', 'secret')

    expect(authState.current.login).toHaveBeenCalledWith('admin.rps', 'secret')
    expect(await screen.findByText('Fee structures screen')).toBeInTheDocument()
  })

  it('goes to the dashboard when there is no original location', async () => {
    authState.current = makeAuth(null, { login: vi.fn().mockResolvedValue(undefined) })
    renderLogin()

    await signIn()

    expect(await screen.findByText('Dashboard screen')).toBeInTheDocument()
  })

  it('redirects an already signed-in user to the original location', () => {
    authState.current = makeAuth(makeUser('Admin'))
    renderLogin('/fee-structures')
    expect(screen.getByText('Fee structures screen')).toBeInTheDocument()
  })

  it('shows the login error and stays on the page', async () => {
    authState.current = makeAuth(null, {
      login: vi.fn().mockRejectedValue(new Error('Too many failed login attempts. Please wait 10 minutes and try again.')),
    })
    renderLogin('/fee-structures')

    await signIn()

    expect(await screen.findByText('Too many failed login attempts. Please wait 10 minutes and try again.')).toBeInTheDocument()
    expect(screen.getByTestId('location')).toHaveTextContent('/login')
    expect(screen.getByRole('button', { name: 'Sign in' })).toBeEnabled()
  })

  it('disables the button while signing in', async () => {
    const pending = deferred<void>()
    authState.current = makeAuth(null, { login: vi.fn().mockReturnValue(pending.promise) })
    renderLogin()

    await signIn()

    expect(screen.getByRole('button', { name: 'Signing in…' })).toBeDisabled()
    pending.resolve()
    expect(await screen.findByText('Dashboard screen')).toBeInTheDocument()
  })

  it('shows the seeded demo accounts in dev builds', () => {
    vi.stubEnv('DEV', true)
    authState.current = makeAuth(null)
    renderLogin()
    expect(screen.getByText('Dev seeded accounts')).toBeInTheDocument()
  })

  it('hides the seeded demo accounts in production builds', () => {
    vi.stubEnv('DEV', false)
    vi.stubEnv('PROD', true)
    authState.current = makeAuth(null)
    renderLogin()
    expect(screen.queryByText('Dev seeded accounts')).not.toBeInTheDocument()
    expect(screen.queryByText(/Admin@2026!/)).not.toBeInTheDocument()
  })
})
