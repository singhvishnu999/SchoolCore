import { beforeEach, describe, expect, it, vi } from 'vitest'
import { act, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { chargeTypesApi, schoolsApi, studentsApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import type { Role } from '@/types'
import { ExtraChargesPage } from './ExtraChargesPage'
import { aCharge, aStudent } from '@/test/fixtures'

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

describe('ExtraChargesPage editing', () => {
  const students = [
    aStudent({ id: 'stu-a', schoolId: 'school-1', name: 'Aarav', admissionNo: 1 }),
    aStudent({ id: 'stu-b', schoolId: 'school-1', name: 'Bela', admissionNo: 2 }),
  ]
  const chargeOf = (studentId: string) => aCharge({
    id: `charge-${studentId}`, schoolId: 'school-1', studentId, chargeTypeId: 't-other', chargeTypeName: 'Other',
    amount: 250, dueDate: '2026-08-01', academicYear: '2026-27', status: 'Active',
  })

  beforeEach(() => {
    vi.mocked(studentsApi.list).mockResolvedValue(students)
    vi.mocked(chargeTypesApi.list).mockResolvedValue([{ id: 't-other', name: 'Other', isRecurringMonthly: false }])
    vi.mocked(studentsApi.ledger).mockImplementation(async (id: string) => ({ charges: [chargeOf(id)], payments: [] }))
    vi.mocked(studentsApi.updateCharge).mockResolvedValue(aCharge())
  })

  it('switching to another student drops the charge being edited (it belongs to the previous student)', async () => {
    renderPage('Admin')
    const user = userEvent.setup()
    const studentSelect = () => screen.getByRole('option', { name: 'Select student' }).closest('select') as HTMLSelectElement

    await screen.findByRole('option', { name: 'Aarav (1)' })
    await user.selectOptions(studentSelect(), 'stu-a')
    await user.click(await screen.findByRole('button', { name: 'Edit' }))
    expect(screen.getByRole('button', { name: 'Save charge' })).toBeInTheDocument()

    await user.selectOptions(studentSelect(), 'stu-b')
    await screen.findByRole('button', { name: 'Edit' })

    expect(screen.queryByRole('button', { name: 'Save charge' })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Add Extra Charge' })).toBeInTheDocument()
    expect(studentsApi.updateCharge).not.toHaveBeenCalled()
  })
})
