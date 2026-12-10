import { beforeEach, describe, expect, it, vi } from 'vitest'
import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { chargeRulesApi, chargeTypesApi, schoolsApi, studentsApi, transportFeesApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import type { Role } from '@/types'
import { StudentLedgerPage } from './StudentLedgerPage'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

const student = {
  id: 'stu-1', schoolId: 'school-1', admissionNo: 101, name: 'Aarav Kumar', classId: 'c1', className: 'Class 1',
  transportOpted: false, birthCertificateSubmitted: false, aadhaarSubmitted: false, status: 'Active',
}

function renderLedger(role: Role, id = 'stu-1') {
  authState.current = makeAuth(makeUser(role))
  return renderWithProviders(<StudentLedgerPage />, { route: `/students/${id}`, path: '/students/:id' })
}

describe('StudentLedgerPage', () => {
  beforeEach(() => {
    vi.mocked(studentsApi.get).mockResolvedValue(student)
    vi.mocked(studentsApi.feeStatus).mockResolvedValue({ studentId: 'stu-1', academicYear: '2026-27', totalDue: 0, totalPaid: 0, balance: 0 })
    vi.mocked(studentsApi.ledger).mockResolvedValue({ charges: [], payments: [] })
    vi.mocked(studentsApi.classes).mockResolvedValue([])
    vi.mocked(studentsApi.addCharge).mockResolvedValue({})
    vi.mocked(transportFeesApi.list).mockResolvedValue([])
    vi.mocked(chargeTypesApi.list).mockResolvedValue([{ id: 'type-exam', name: 'Exam Fee', isRecurringMonthly: false }])
    vi.mocked(chargeRulesApi.create).mockResolvedValue({})
    vi.mocked(schoolsApi.list).mockResolvedValue([{ id: 'school-2', name: 'Hill Top School', currentAcademicYear: '2031-32' }])
  })

  it.each<Role>(['Admin', 'Staff'])('%s: a student of another school (404) shows "Student not found", not a crash', async (role) => {
    vi.mocked(studentsApi.get).mockRejectedValue({ problem: { status: 404, title: 'Not Found' } })
    vi.mocked(studentsApi.feeStatus).mockRejectedValue({ problem: { status: 404, title: 'Not Found' } })
    vi.mocked(studentsApi.ledger).mockRejectedValue({ problem: { status: 404, title: 'Not Found' } })
    renderLedger(role, 'other-school-student')

    expect(await screen.findByText('Student not found')).toBeInTheDocument()
    expect(studentsApi.get).toHaveBeenCalledWith('other-school-student')
    expect(screen.queryByText('Student unavailable')).not.toBeInTheDocument()
  })

  it('a server error (not a 404) shows a retryable error instead of "not found"', async () => {
    vi.mocked(studentsApi.get).mockRejectedValue({ problem: { status: 500, title: 'Server Error' } })
    renderLedger('Admin')

    expect(await screen.findByText('Student unavailable')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Retry' })).toBeInTheDocument()
    expect(screen.queryByText('Student not found')).not.toBeInTheDocument()
  })

  it("Admin: never fetches the school list; a class-wide rule uses the Admin's own year and sends no schoolId", async () => {
    renderLedger('Admin')
    const user = userEvent.setup()
    await screen.findByText('Aarav Kumar')
    expect(schoolsApi.list).not.toHaveBeenCalled()
    expect(screen.queryByText('Hill Top School')).not.toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: '+ Add Charge' }))
    await user.selectOptions(screen.getByRole('combobox'), 'type-exam')
    const amount = screen.getByPlaceholderText('Amount')
    await user.clear(amount)
    await user.type(amount, '300')
    await user.type(screen.getByPlaceholderText('Due date'), '2026-08-01')
    await user.click(screen.getByLabelText('Also create class-wide charge rule'))
    await user.click(screen.getByRole('button', { name: 'Add Charge' }))

    await waitFor(() => expect(chargeRulesApi.create).toHaveBeenCalledTimes(1))
    expect(vi.mocked(chargeRulesApi.create).mock.calls[0][0]).toMatchObject({ schoolId: undefined, academicYear: '2026-27' })
    expect(vi.mocked(studentsApi.addCharge).mock.calls[0][1]).toMatchObject({ academicYear: '2026-27' })
  })

  it('SuperAdmin: editing a student offers only the classes and routes of that student’s school', async () => {
    vi.mocked(studentsApi.classes).mockResolvedValue([
      { id: 'c1', schoolId: 'school-1', name: 'Class 1', sortOrder: 1 },
      { id: 'c1-other', schoolId: 'school-2', name: 'Class 1 (Hill Top)', sortOrder: 1 },
    ])
    vi.mocked(transportFeesApi.list).mockResolvedValue([
      { id: 't1', schoolId: 'school-1', area: 'Sasaram Town', monthlyFee: 400 },
      { id: 't2', schoolId: 'school-2', area: 'Hill Road', monthlyFee: 500 },
    ])
    vi.mocked(studentsApi.get).mockResolvedValue({ ...student, transportOpted: true, transportArea: 'Sasaram Town' })
    renderLedger('SuperAdmin')
    const user = userEvent.setup()
    await screen.findByText('Aarav Kumar')

    await user.click(screen.getByRole('button', { name: 'Edit Student' }))

    expect(screen.getByRole('option', { name: 'Class 1' })).toBeInTheDocument()
    expect(screen.queryByRole('option', { name: 'Class 1 (Hill Top)' })).not.toBeInTheDocument()
    expect(screen.getByRole('option', { name: 'Sasaram Town' })).toBeInTheDocument()
    expect(screen.queryByRole('option', { name: 'Hill Road' })).not.toBeInTheDocument()
  })

  it('Staff: adding a charge offers no class-wide charge rule (Admin only)', async () => {
    renderLedger('Staff')
    const user = userEvent.setup()
    await screen.findByText('Aarav Kumar')

    await user.click(screen.getByRole('button', { name: '+ Add Charge' }))

    expect(screen.getByRole('button', { name: 'Add Charge' })).toBeInTheDocument()
    expect(screen.queryByLabelText('Also create class-wide charge rule')).not.toBeInTheDocument()
  })

  it('saving the student refreshes the student list and dashboards too', async () => {
    vi.mocked(studentsApi.update).mockResolvedValue(student)
    vi.mocked(studentsApi.classes).mockResolvedValue([{ id: 'c1', schoolId: 'school-1', name: 'Class 1', sortOrder: 1 }])
    const { queryClient } = renderLedger('Admin')
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const user = userEvent.setup()
    await screen.findByText('Aarav Kumar')

    await user.click(screen.getByRole('button', { name: 'Edit Student' }))
    await user.click(screen.getByRole('button', { name: 'Save changes' }))

    await waitFor(() => expect(studentsApi.update).toHaveBeenCalledTimes(1))
    await waitFor(() => expect(invalidate).toHaveBeenCalledWith({ queryKey: ['students'] }))
    expect(invalidate).toHaveBeenCalledWith({ queryKey: ['dashboard'] })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: ['student', 'stu-1'] })
  })
})
