import { describe, expect, it, vi } from 'vitest'
import { screen } from '@testing-library/react'
import { Route } from 'react-router-dom'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import type { Role } from '@/types'
import { ProtectedRoute, RoleGuard } from './Guards'

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

const loginRoute = <Route path="/login" element={<p>Login screen</p>} />

describe('RoleGuard', () => {
  it('renders children for an allowed role', () => {
    authState.current = makeAuth(makeUser('Admin'))
    renderWithProviders(<RoleGuard roles={['SuperAdmin', 'Admin']}><p>Secret</p></RoleGuard>, { route: '/users' })
    expect(screen.getByText('Secret')).toBeInTheDocument()
    expect(screen.queryByText('Restricted')).not.toBeInTheDocument()
  })

  it.each<Role>(['Staff', 'Accountant'])('shows the Restricted panel instead of children for %s', (role) => {
    authState.current = makeAuth(makeUser(role))
    renderWithProviders(<RoleGuard roles={['SuperAdmin', 'Admin']}><p>Secret</p></RoleGuard>, { route: '/users' })
    expect(screen.getByText('Restricted')).toBeInTheDocument()
    expect(screen.queryByText('Secret')).not.toBeInTheDocument()
  })

  it('redirects to /login when there is no user', () => {
    authState.current = makeAuth(null)
    renderWithProviders(<RoleGuard roles={['Admin']}><p>Secret</p></RoleGuard>, { route: '/users', extraRoutes: loginRoute })
    expect(screen.getByText('Login screen')).toBeInTheDocument()
    expect(screen.getByTestId('location')).toHaveTextContent('/login')
  })
})

describe('ProtectedRoute', () => {
  const protectedTree = (
    <Route element={<ProtectedRoute />}>
      <Route path="/students" element={<p>Students list</p>} />
    </Route>
  )

  it('renders the child route for a signed-in user', () => {
    authState.current = makeAuth(makeUser('Staff'))
    renderWithProviders(<p>unused</p>, { route: '/students', path: '/unused', extraRoutes: protectedTree })
    expect(screen.getByText('Students list')).toBeInTheDocument()
  })

  it('redirects to /login when signed out', () => {
    authState.current = makeAuth(null)
    renderWithProviders(<p>unused</p>, { route: '/students', path: '/unused', extraRoutes: <>{protectedTree}{loginRoute}</> })
    expect(screen.getByText('Login screen')).toBeInTheDocument()
    expect(screen.queryByText('Students list')).not.toBeInTheDocument()
  })

  it('renders nothing while the session is loading', () => {
    authState.current = { ...makeAuth(null), loading: true }
    renderWithProviders(<p>unused</p>, { route: '/students', path: '/unused', extraRoutes: <>{protectedTree}{loginRoute}</> })
    expect(screen.queryByText('Students list')).not.toBeInTheDocument()
    expect(screen.queryByText('Login screen')).not.toBeInTheDocument()
    expect(screen.getByTestId('location')).toHaveTextContent('/students')
  })
})
