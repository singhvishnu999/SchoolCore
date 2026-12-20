import { beforeEach, describe, expect, it, vi } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { auditLogApi, chargeRulesApi, chargeTypesApi, schoolsApi, studentsApi, transportFeesApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import type { Role } from '@/types'
import { useLocation } from 'react-router-dom'
import { StudentLedgerPage } from './StudentLedgerPage'
import { aCharge, aChargeRule, aPayment, aSchool, aStudent, aTransportFee } from '@/test/fixtures'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

const student = aStudent({
  id: 'stu-1', schoolId: 'school-1', admissionNo: 101, name: 'Aarav Kumar', classId: 'c1', className: 'Class 1',
  transportOpted: false, birthCertificateSubmitted: false, aadhaarSubmitted: false, status: 'Active',
})

function SearchDisplay() {
  return <div data-testid="search">{useLocation().search}</div>
}

function renderLedger(role: Role, route = '/students/stu-1') {
  authState.current = makeAuth(makeUser(role))
  return renderWithProviders(<><StudentLedgerPage /><SearchDisplay /></>, { route, path: '/students/:id' })
}

const payment = (id: string, receiptNo: string, status: 'Active' | 'Voided', amountReceived: number) => aPayment({
  id, schoolId: 'school-1', studentId: 'stu-1', studentName: 'Aarav Kumar', admissionNo: 101, className: 'Class 1', receiptNo,
  paymentDate: '2026-11-02', amountReceived, concessionGiven: 0, mode: 'Cash', receivedBy: 'admin.rps', status,
  allocations: [{ id: `a-${id}`, studentChargeId: 'ch-1', chargeTypeName: 'Tuition', amountApplied: amountReceived }],
})

describe('StudentLedgerPage (student profile)', () => {
  beforeEach(() => {
    vi.mocked(studentsApi.get).mockResolvedValue(student)
    vi.mocked(studentsApi.feeStatus).mockResolvedValue({ studentId: 'stu-1', academicYear: '2026-27', totalDue: 0, totalPaid: 0, balance: 0 })
    vi.mocked(studentsApi.ledger).mockResolvedValue({ charges: [], payments: [] })
    vi.mocked(studentsApi.classes).mockResolvedValue([])
    vi.mocked(studentsApi.addCharge).mockResolvedValue(aCharge())
    vi.mocked(transportFeesApi.list).mockResolvedValue([])
    vi.mocked(chargeTypesApi.list).mockResolvedValue([{ id: 'type-exam', name: 'Exam Fee', isRecurringMonthly: false }])
    vi.mocked(chargeRulesApi.create).mockResolvedValue(aChargeRule())
    vi.mocked(schoolsApi.list).mockResolvedValue([aSchool({ id: 'school-2', name: 'Hill Top School', currentAcademicYear: '2031-32' })])
    vi.mocked(auditLogApi.list).mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 })
  })

  it.each<Role>(['Admin', 'Staff'])('%s: a student of another school (404) shows "Student not found", not a crash', async (role) => {
    vi.mocked(studentsApi.get).mockRejectedValue({ problem: { status: 404, title: 'Not Found' } })
    vi.mocked(studentsApi.feeStatus).mockRejectedValue({ problem: { status: 404, title: 'Not Found' } })
    vi.mocked(studentsApi.ledger).mockRejectedValue({ problem: { status: 404, title: 'Not Found' } })
    renderLedger(role, '/students/other-school-student')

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

  it('header: name, admission no, class, status, father, contact, transport, balance and quick actions', async () => {
    vi.mocked(studentsApi.get).mockResolvedValue({ ...student, fatherName: 'Ramesh Kumar', contactNo: '9876543210', transportOpted: true, transportArea: 'Sasaram Town' })
    vi.mocked(studentsApi.feeStatus).mockResolvedValue({ studentId: 'stu-1', academicYear: '2026-27', totalDue: 1500, totalPaid: 500, balance: 1000 })
    renderLedger('Staff')

    expect(await screen.findByRole('heading', { name: 'Aarav Kumar' })).toBeInTheDocument()
    expect(screen.getByText(/Adm\. No\. 101 · Class 1/)).toBeInTheDocument()
    expect(screen.getAllByText('Active').length).toBeGreaterThan(0)
    expect(screen.getAllByText('Ramesh Kumar').length).toBeGreaterThan(0)
    expect(screen.getAllByText('9876543210').length).toBeGreaterThan(0)
    expect(screen.getAllByText('Sasaram Town').length).toBeGreaterThan(0)
    expect(screen.getByText('Due to Date').nextElementSibling).toHaveTextContent('1,000')
    expect(screen.getByRole('link', { name: 'Collect Fee' })).toHaveAttribute('href', '/collect-fee?studentId=stu-1')
    // Staff may edit students (the API allows it), but has no History tab (the audit log is Admin-only).
    expect(screen.getByRole('button', { name: 'Edit Student' })).toBeInTheDocument()
    expect(screen.getAllByRole('tab').map((t) => t.textContent)).toEqual(['Overview', 'Fees & Ledger', 'Payments'])
  })

  it('Overview shows every detail with dates formatted', async () => {
    vi.mocked(studentsApi.get).mockResolvedValue({ ...student, dob: '2015-03-04', admissionDate: '2026-06-01', motherName: 'Sunita Devi', remarks: 'Scholar' })
    renderLedger('Admin')

    const panel = await screen.findByRole('tabpanel')
    expect(screen.getByRole('tab', { name: 'Overview' })).toHaveAttribute('aria-selected', 'true')
    expect(within(panel).getByText(/^04[ -]Mar[ -]2015$/)).toBeInTheDocument()
    expect(within(panel).getByText(/^01[ -]Jun[ -]2026$/)).toBeInTheDocument()
    expect(within(panel).getByText('Sunita Devi')).toBeInTheDocument()
    expect(within(panel).getByText('Scholar')).toBeInTheDocument()
  })

  it('the active tab comes from ?tab= and switching tabs updates the URL; unknown values fall back to Overview', async () => {
    renderLedger('Admin', '/students/stu-1?tab=payments')
    const user = userEvent.setup()

    expect(await screen.findByRole('tab', { name: 'Payments' })).toHaveAttribute('aria-selected', 'true')
    expect(screen.getByText('No payments yet')).toBeInTheDocument()

    await user.click(screen.getByRole('tab', { name: 'Fees & Ledger' }))
    expect(screen.getByTestId('search')).toHaveTextContent('?tab=fees')
    expect(screen.getByRole('button', { name: '+ Add Charge' })).toBeInTheDocument()
  })

  it('unknown tab values fall back to Overview', async () => {
    renderLedger('Admin', '/students/stu-1?tab=bogus')
    expect(await screen.findByRole('tab', { name: 'Overview' })).toHaveAttribute('aria-selected', 'true')
  })

  it('tabs are keyboard accessible: arrows, Home and End move and select, with a roving tabindex', async () => {
    renderLedger('Admin')
    const user = userEvent.setup()
    const overview = await screen.findByRole('tab', { name: 'Overview' })
    expect(screen.getByRole('tablist')).toHaveAccessibleName('Student profile')
    expect(overview).toHaveAttribute('tabindex', '0')
    expect(screen.getByRole('tab', { name: 'Payments' })).toHaveAttribute('tabindex', '-1')
    expect(screen.getByRole('tabpanel')).toHaveAttribute('aria-labelledby', overview.id)

    overview.focus()
    await user.keyboard('{ArrowRight}')
    const fees = screen.getByRole('tab', { name: 'Fees & Ledger' })
    expect(fees).toHaveFocus()
    expect(fees).toHaveAttribute('aria-selected', 'true')
    expect(screen.getByTestId('search')).toHaveTextContent('?tab=fees')

    await user.keyboard('{End}')
    expect(screen.getByRole('tab', { name: 'History' })).toHaveFocus()
    await user.keyboard('{ArrowRight}')
    expect(screen.getByRole('tab', { name: 'Overview' })).toHaveFocus()
    await user.keyboard('{ArrowLeft}')
    expect(screen.getByRole('tab', { name: 'History' })).toHaveAttribute('aria-selected', 'true')
    await user.keyboard('{Home}')
    expect(screen.getByRole('tab', { name: 'Overview' })).toHaveAttribute('aria-selected', 'true')
  })

  it('Payments: receipt numbers link to the receipt and voided payments are marked', async () => {
    vi.mocked(studentsApi.ledger).mockResolvedValue({
      charges: [],
      payments: [payment('p-1', 'RPS-00012', 'Active', 500), payment('p-2', 'RPS-00013', 'Voided', 300)],
    })
    renderLedger('Staff', '/students/stu-1?tab=payments')

    expect(await screen.findByRole('link', { name: 'RPS-00012' })).toHaveAttribute('href', '/receipts/p-1')
    expect(screen.getByRole('link', { name: 'RPS-00013' })).toHaveAttribute('href', '/receipts/p-2')
    const voidedRow = screen.getByRole('link', { name: 'RPS-00013' }).closest('tr')!
    expect(within(voidedRow).getByText('Voided')).toBeInTheDocument()
    const activeRow = screen.getByRole('link', { name: 'RPS-00012' }).closest('tr')!
    expect(within(activeRow).queryByText('Voided')).not.toBeInTheDocument()
  })

  it('Fees: charges show what was paid on them by active payments only', async () => {
    vi.mocked(studentsApi.ledger).mockResolvedValue({
      charges: [
        aCharge({ id: 'ch-1', schoolId: 'school-1', studentId: 'stu-1', chargeTypeId: 'ct-tuition', chargeTypeName: 'Tuition', amount: 800, dueDate: '2026-04-05', academicYear: '2026-27', status: 'Active' }),
      ],
      payments: [payment('p-1', 'RPS-00012', 'Active', 500), payment('p-2', 'RPS-00013', 'Voided', 300)],
    })
    renderLedger('Admin', '/students/stu-1?tab=fees')

    const row = (await screen.findByText('Tuition')).closest('tr')!
    expect(within(row).getByText('Partly paid')).toBeInTheDocument()
    expect(within(row).getByText('₹500')).toBeInTheDocument()
  })

  it('History (Admin): lists the audit entries of this student only', async () => {
    vi.mocked(auditLogApi.list).mockResolvedValue({
      items: [{ id: 'au-1', schoolId: 'school-1', tableName: 'students', recordId: 'stu-1', field: 'dob', oldValue: '2015-03-04', newValue: '2015-03-05', changedBy: 'admin.rps', changedAt: '2026-12-10T06:30:00.000Z', reason: 'Student updated' }],
      total: 1, page: 1, pageSize: 20,
    })
    renderLedger('Admin', '/students/stu-1?tab=history')

    expect(await screen.findByText('Student updated')).toBeInTheDocument()
    expect(screen.getByText('2015-03-05')).toBeInTheDocument()
    expect(auditLogApi.list).toHaveBeenCalledWith(expect.objectContaining({ table: 'students', recordId: 'stu-1' }))
  })

  it('History is never requested for Staff, even with ?tab=history', async () => {
    renderLedger('Staff', '/students/stu-1?tab=history')
    expect(await screen.findByRole('tab', { name: 'Overview' })).toHaveAttribute('aria-selected', 'true')
    expect(screen.queryByRole('tab', { name: 'History' })).not.toBeInTheDocument()
    expect(auditLogApi.list).not.toHaveBeenCalled()
  })

  it("Admin: never fetches the school list; a class-wide rule uses the Admin's own year and sends no schoolId", async () => {
    renderLedger('Admin', '/students/stu-1?tab=fees')
    const user = userEvent.setup()
    await screen.findByRole('heading', { name: 'Aarav Kumar' })
    expect(schoolsApi.list).not.toHaveBeenCalled()
    expect(screen.queryByText('Hill Top School')).not.toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: '+ Add Charge' }))
    await user.selectOptions(screen.getByRole('combobox', { name: 'Charge type' }), 'type-exam')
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
      aTransportFee({ id: 't1', schoolId: 'school-1', area: 'Sasaram Town', monthlyFee: 400 }),
      aTransportFee({ id: 't2', schoolId: 'school-2', area: 'Hill Road', monthlyFee: 500 }),
    ])
    vi.mocked(studentsApi.get).mockResolvedValue({ ...student, transportOpted: true, transportArea: 'Sasaram Town' })
    renderLedger('SuperAdmin', '/students/stu-1?tab=payments')
    const user = userEvent.setup()
    await screen.findByRole('heading', { name: 'Aarav Kumar' })

    // Edit Student from any tab opens the form on Overview.
    await user.click(screen.getByRole('button', { name: 'Edit Student' }))
    expect(screen.getByRole('tab', { name: 'Overview' })).toHaveAttribute('aria-selected', 'true')

    expect(screen.getByRole('option', { name: 'Class 1' })).toBeInTheDocument()
    expect(screen.queryByRole('option', { name: 'Class 1 (Hill Top)' })).not.toBeInTheDocument()
    expect(screen.getByRole('option', { name: 'Sasaram Town' })).toBeInTheDocument()
    expect(screen.queryByRole('option', { name: 'Hill Road' })).not.toBeInTheDocument()
  })

  it('Staff: adding a charge offers no class-wide charge rule (Admin only)', async () => {
    renderLedger('Staff', '/students/stu-1?tab=fees')
    const user = userEvent.setup()
    await screen.findByRole('heading', { name: 'Aarav Kumar' })

    await user.click(screen.getByRole('button', { name: '+ Add Charge' }))

    expect(screen.getByRole('button', { name: 'Add Charge' })).toBeInTheDocument()
    expect(screen.queryByLabelText('Also create class-wide charge rule')).not.toBeInTheDocument()
  })

  it('saving the student sends yyyy-MM-dd dates and refreshes the student list and dashboards too', async () => {
    vi.mocked(studentsApi.get).mockResolvedValue({ ...student, dob: '2015-03-04' })
    vi.mocked(studentsApi.update).mockResolvedValue(student)
    vi.mocked(studentsApi.classes).mockResolvedValue([{ id: 'c1', schoolId: 'school-1', name: 'Class 1', sortOrder: 1 }])
    const { queryClient } = renderLedger('Admin')
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const user = userEvent.setup()
    await screen.findByRole('heading', { name: 'Aarav Kumar' })

    await user.click(screen.getByRole('button', { name: 'Edit Student' }))
    expect(screen.getByLabelText('Date of Birth')).toHaveValue('2015-03-04')
    expect(screen.getByLabelText('Date of Birth')).toHaveAttribute('type', 'date')
    await user.click(screen.getByRole('button', { name: 'Save changes' }))

    await waitFor(() => expect(studentsApi.update).toHaveBeenCalledTimes(1))
    expect(vi.mocked(studentsApi.update).mock.calls[0][1]).toMatchObject({ dob: '2015-03-04' })
    await waitFor(() => expect(invalidate).toHaveBeenCalledWith({ queryKey: ['students'] }))
    expect(invalidate).toHaveBeenCalledWith({ queryKey: ['dashboard'] })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: ['student', 'stu-1'] })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: ['audit-log'] })
  })

  it('a date of birth in the future is refused before calling the API', async () => {
    vi.mocked(studentsApi.classes).mockResolvedValue([{ id: 'c1', schoolId: 'school-1', name: 'Class 1', sortOrder: 1 }])
    renderLedger('Admin')
    const user = userEvent.setup()
    await screen.findByRole('heading', { name: 'Aarav Kumar' })

    await user.click(screen.getByRole('button', { name: 'Edit Student' }))
    await user.type(screen.getByLabelText('Date of Birth'), '2999-01-01')
    await user.click(screen.getByRole('button', { name: 'Save changes' }))

    expect(await screen.findByText('Date of birth cannot be in the future.')).toBeInTheDocument()
    expect(studentsApi.update).not.toHaveBeenCalled()
  })
})
