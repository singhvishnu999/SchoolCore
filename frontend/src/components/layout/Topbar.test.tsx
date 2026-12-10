import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { act, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom'
import { auth } from '@/api'
import { makeAuth, makeUser, type MockAuth } from '@/test/utils'
import type { Role } from '@/types'
import { TOAST_DURATION_MS, Topbar } from './Topbar'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

function renderTopbar(role: Role = 'Staff') {
  authState.current = makeAuth(makeUser(role))
  return render(
    <MemoryRouter initialEntries={['/users']}>
      <Routes>
        <Route path="/users" element={<Topbar title="Dashboard" onToggleSidebar={() => {}} />} />
        <Route path="/login" element={<LoginProbe />} />
      </Routes>
    </MemoryRouter>,
  )
}

function LoginProbe() {
  const location = useLocation()
  return <p data-testid="login-from">{(location.state as { from?: { pathname: string } } | null)?.from?.pathname ?? 'none'}</p>
}

async function openChangePassword(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole('button', { name: /staff\.user|admin\.user|superadmin\.user/ }))
  await user.click(screen.getByRole('menuitem', { name: 'Change password' }))
  return screen.getByRole('dialog', { name: 'Change password' })
}

describe('Topbar change password', () => {
  beforeEach(() => {
    vi.mocked(auth.changePassword).mockResolvedValue(undefined)
  })

  it.each<Role>(['Staff', 'Admin', 'SuperAdmin'])('is offered in the user menu for %s', async (role) => {
    renderTopbar(role)
    const user = userEvent.setup()
    await user.click(screen.getByRole('button', { name: new RegExp(`${role.toLowerCase()}\\.user`) }))
    expect(screen.getByRole('menuitem', { name: 'Change password' })).toBeInTheDocument()
    expect(screen.getByRole('menuitem', { name: 'Log out' })).toBeInTheDocument()
  })

  it('enforces the password rules and confirmation client-side without calling the API', async () => {
    renderTopbar()
    const user = userEvent.setup()
    const dialog = await openChangePassword(user)

    await user.type(within(dialog).getByLabelText('Current password'), 'OldPass1')
    await user.type(within(dialog).getByLabelText('New password'), 'weakpass')
    await user.type(within(dialog).getByLabelText('Confirm new password'), 'different')
    await user.click(within(dialog).getByRole('button', { name: 'Change password' }))

    expect(await within(dialog).findByText('Password must contain an uppercase letter.')).toBeInTheDocument()
    expect(within(dialog).getByText('Passwords do not match.')).toBeInTheDocument()
    expect(auth.changePassword).not.toHaveBeenCalled()
  })

  it.each([
    ['short', 'Ab1', 'at least 8 characters'],
    ['no lowercase', 'ABCDEFG1', 'lowercase'],
    ['no digit', 'Abcdefgh', 'number'],
  ])('rejects a new password with %s', async (_label, password, message) => {
    renderTopbar()
    const user = userEvent.setup()
    const dialog = await openChangePassword(user)
    await user.type(within(dialog).getByLabelText('Current password'), 'OldPass1')
    await user.type(within(dialog).getByLabelText('New password'), password)
    await user.type(within(dialog).getByLabelText('Confirm new password'), password)
    await user.click(within(dialog).getByRole('button', { name: 'Change password' }))
    expect(await within(dialog).findByText(new RegExp(message))).toBeInTheDocument()
    expect(auth.changePassword).not.toHaveBeenCalled()
  })

  it('submits a valid change and confirms success', async () => {
    renderTopbar()
    const user = userEvent.setup()
    const dialog = await openChangePassword(user)

    await user.type(within(dialog).getByLabelText('Current password'), 'OldPass1')
    await user.type(within(dialog).getByLabelText('New password'), 'NewPass123')
    await user.type(within(dialog).getByLabelText('Confirm new password'), 'NewPass123')
    await user.click(within(dialog).getByRole('button', { name: 'Change password' }))

    expect(await within(dialog).findByText('Your password has been changed.')).toBeInTheDocument()
    expect(auth.changePassword).toHaveBeenCalledWith('OldPass1', 'NewPass123')

    await user.click(within(dialog).getByRole('button', { name: 'Close' }))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })

  it('shows server validation errors next to the matching field and others above the form', async () => {
    vi.mocked(auth.changePassword).mockRejectedValue({
      problem: { title: 'One or more validation errors occurred.', status: 400 },
      validation: { currentPassword: ['Current password is incorrect.'], General: ['Try again later.'] },
    })
    renderTopbar()
    const user = userEvent.setup()
    const dialog = await openChangePassword(user)

    await user.type(within(dialog).getByLabelText('Current password'), 'WrongPass1')
    await user.type(within(dialog).getByLabelText('New password'), 'NewPass123')
    await user.type(within(dialog).getByLabelText('Confirm new password'), 'NewPass123')
    await user.click(within(dialog).getByRole('button', { name: 'Change password' }))

    expect(await within(dialog).findByText('Current password is incorrect.')).toBeInTheDocument()
    expect(within(dialog).getByRole('alert')).toHaveTextContent('Try again later.')
    expect(within(dialog).getByLabelText('Current password')).toHaveAttribute('aria-invalid', 'true')
  })

  it('shows non-validation server errors via the error helper', async () => {
    vi.mocked(auth.changePassword).mockRejectedValue({ problem: { title: 'Too Many Requests', status: 429, detail: 'Slow down.' } })
    renderTopbar()
    const user = userEvent.setup()
    const dialog = await openChangePassword(user)

    await user.type(within(dialog).getByLabelText('Current password'), 'OldPass1')
    await user.type(within(dialog).getByLabelText('New password'), 'NewPass123')
    await user.type(within(dialog).getByLabelText('Confirm new password'), 'NewPass123')
    await user.click(within(dialog).getByRole('button', { name: 'Change password' }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent('Slow down.')
  })
})

describe('Topbar API problem toast', () => {
  beforeEach(() => {
    vi.useFakeTimers()
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  function emit(problem: unknown) {
    act(() => {
      window.dispatchEvent(new CustomEvent('apiProblem', { detail: { kind: 'problem', problem } }))
    })
  }

  it('closes itself after the toast duration', () => {
    renderTopbar()
    emit({ title: 'Server error', detail: 'First' })
    expect(screen.getByText('First')).toBeInTheDocument()

    act(() => vi.advanceTimersByTime(TOAST_DURATION_MS))
    expect(screen.queryByText('First')).not.toBeInTheDocument()
  })

  it("does not let an older toast's timer close a newer toast", () => {
    renderTopbar()
    emit({ title: 'Problem', detail: 'First' })
    act(() => vi.advanceTimersByTime(5000))

    emit({ title: 'Problem', detail: 'Second' })
    // The first toast's timer would have fired here (8s after it opened).
    act(() => vi.advanceTimersByTime(TOAST_DURATION_MS - 5000 + 100))
    expect(screen.getByText('Second')).toBeInTheDocument()

    act(() => vi.advanceTimersByTime(5000))
    expect(screen.queryByText('Second')).not.toBeInTheDocument()
  })

  it('clears the pending timer when closed manually, so a later toast gets its full duration', () => {
    renderTopbar()
    emit({ title: 'Problem', detail: 'First' })
    act(() => vi.advanceTimersByTime(6000))
    act(() => screen.getByRole('button', { name: 'Close' }).click())
    expect(screen.queryByText('First')).not.toBeInTheDocument()

    emit({ title: 'Problem', detail: 'Second' })
    act(() => vi.advanceTimersByTime(3000))
    expect(screen.getByText('Second')).toBeInTheDocument()
  })

  it('renders a { message } body as text instead of crashing', () => {
    renderTopbar()
    act(() => {
      window.dispatchEvent(new CustomEvent('apiProblem', { detail: { kind: 'unknown', problem: { detail: { message: 'Charge type is in use.' } } } }))
    })
    expect(screen.getByText('Charge type is in use.')).toBeInTheDocument()
  })
})

describe('Topbar log out', () => {
  it("logs out and opens the login page without remembering the previous user's page", async () => {
    renderTopbar('Admin')
    const user = userEvent.setup()
    await user.click(screen.getByRole('button', { name: /admin\.user/ }))
    await user.click(screen.getByRole('menuitem', { name: 'Log out' }))

    expect(authState.current.logout).toHaveBeenCalledTimes(1)
    // No "from": the next user to sign in lands on the dashboard, not on /users.
    expect(screen.getByTestId('login-from')).toHaveTextContent('none')
  })
})
