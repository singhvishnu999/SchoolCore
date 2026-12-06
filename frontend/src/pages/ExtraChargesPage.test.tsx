import { beforeEach, describe, expect, it, vi } from 'vitest'
import { act, screen } from '@testing-library/react'
import { chargeTypesApi, schoolsApi, studentsApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import type { Role } from '@/types'
import { ExtraChargesPage } from './ExtraChargesPage'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

function renderPage(role: Role) {
  authState.current = makeAuth(makeUser(role))
  return renderWithProviders(<ExtraChargesPage />, { route: '/extra-charges' })
}

describe('ExtraChargesPage role gating', () => {
  beforeEach(() => {
    vi.mocked(studentsApi.list).mockResolvedValue([])
    vi.mocked(chargeTypesApi.list).mockResolvedValue([])
    vi.mocked(schoolsApi.list).mockResolvedValue([])
  })

  it('shows Restricted to Staff immediately (no spinner) and fires no requests', async () => {
    renderPage('Staff')
    expect(screen.getByText('Restricted')).toBeInTheDocument()
    expect(screen.queryByText('Loading…')).not.toBeInTheDocument()
    await act(() => new Promise((resolve) => setTimeout(resolve, 0)))
    expect(studentsApi.list).not.toHaveBeenCalled()
    expect(chargeTypesApi.list).not.toHaveBeenCalled()
    expect(schoolsApi.list).not.toHaveBeenCalled()
    expect(studentsApi.ledger).not.toHaveBeenCalled()
  })

  it.each<Role>(['Admin', 'SuperAdmin'])('loads data for %s', async (role) => {
    renderPage(role)
    expect(await screen.findByText('Extra Charges')).toBeInTheDocument()
    expect(studentsApi.list).toHaveBeenCalledTimes(1)
    expect(chargeTypesApi.list).toHaveBeenCalledTimes(1)
    // Only a SuperAdmin needs the list of schools; an Admin uses their own school's academic year.
    expect(schoolsApi.list).toHaveBeenCalledTimes(role === 'SuperAdmin' ? 1 : 0)
  })
})
