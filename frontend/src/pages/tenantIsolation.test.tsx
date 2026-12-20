/**
 * Multi-school isolation in the UI: Admin and Staff never see a school selector, a school column or another
 * school's name, the school list is never even fetched for them, and no request carries a schoolId (the API
 * scopes them to their own school). SuperAdmin keeps the selectors and sends the school it picked.
 */
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { chargeRulesApi, chargeTypesApi, feeStructuresApi, schoolsApi, studentsApi, transportFeesApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import type { Role } from '@/types'
import { StudentsPage } from './StudentsPage'
import { ChargeRulesPage } from './ChargeRulesPage'
import { FeeStructuresPage } from './FeeStructuresPage'
import { TransportFeesPage } from './TransportFeesPage'
import { ImportStudentsPage } from './ImportStudentsPage'
import { aChargeRule, aFeeStructure, aSchool, aStudent, aTransportFee } from '@/test/fixtures'

vi.mock('@/api')
vi.mock('xlsx', () => ({ read: () => { throw new Error('not parsed in tests') }, utils: {} }))

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

const OWN_SCHOOL = aSchool({ id: 'school-1', name: 'Green Valley Academy', academicYearStartMonth: 4, currentAcademicYear: '2026-27', status: 'Active', receiptPrefix: '' })
const OTHER_SCHOOL = aSchool({ id: 'school-2', name: 'Hill Top School', academicYearStartMonth: 4, currentAcademicYear: '2031-32', status: 'Active', receiptPrefix: '' })

const classes = [
  { id: 'c1', schoolId: 'school-1', name: 'Class 1', sortOrder: 1 },
  { id: 'c2', schoolId: 'school-2', name: 'Other Class', sortOrder: 1 },
]

function signIn(role: Role) {
  authState.current = makeAuth(makeUser(role))
}

/** No school picker, no school column and nothing naming another school. */
function expectNoSchoolUi() {
  expect(screen.queryByLabelText(/school/i)).not.toBeInTheDocument()
  expect(screen.queryByText('School')).not.toBeInTheDocument()
  expect(screen.queryByText('School (optional)')).not.toBeInTheDocument()
  expect(screen.queryByRole('columnheader', { name: 'School' })).not.toBeInTheDocument()
  expect(screen.queryByText('All schools')).not.toBeInTheDocument()
  expect(screen.queryByText(OTHER_SCHOOL.name)).not.toBeInTheDocument()
  expect(screen.queryByText('Other Class')).not.toBeInTheDocument()
  expect(schoolsApi.list).not.toHaveBeenCalled()
}

async function typeNumber(input: HTMLElement, value: string) {
  const user = userEvent.setup()
  await user.clear(input)
  await user.type(input, value)
}

beforeEach(() => {
  // If a page did ask for the school list, it would get another school back — the assertions catch that.
  vi.mocked(schoolsApi.list).mockResolvedValue([OWN_SCHOOL, OTHER_SCHOOL])
  vi.mocked(studentsApi.classes).mockResolvedValue(classes)
  vi.mocked(studentsApi.listPaged).mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 25 })
  vi.mocked(studentsApi.create).mockResolvedValue(aStudent())
  vi.mocked(transportFeesApi.list).mockResolvedValue([])
  vi.mocked(transportFeesApi.create).mockResolvedValue(aTransportFee())
  vi.mocked(feeStructuresApi.list).mockResolvedValue([])
  vi.mocked(feeStructuresApi.create).mockResolvedValue(aFeeStructure())
  vi.mocked(studentsApi.bulkMonthlyTuition).mockResolvedValue({ createdCount: 0, skippedAlreadyExists: 0, skippedNoFeeStructure: 0 })
  vi.mocked(chargeRulesApi.list).mockResolvedValue([])
  vi.mocked(chargeRulesApi.create).mockResolvedValue(aChargeRule())
  vi.mocked(chargeTypesApi.list).mockResolvedValue([{ id: 'type-exam', name: 'Exam Fee', isRecurringMonthly: false }])
  vi.mocked(studentsApi.import).mockResolvedValue({ importedCount: 1, failedCount: 0, errors: [], dryRun: true })
})

describe('StudentsPage', () => {
  it.each<Role>(['Admin', 'Staff'])('%s: no school filter or picker, own classes only, no schoolId on list or create', async (role) => {
    signIn(role)
    renderWithProviders(<StudentsPage />, { route: '/students' })
    const user = userEvent.setup()
    await screen.findByText('No students found')
    await user.click(screen.getByRole('button', { name: '+ Add Student' }))
    expectNoSchoolUi()
    expect(vi.mocked(studentsApi.listPaged).mock.calls.every(([params]) => params.schoolId === undefined)).toBe(true)

    await user.type(screen.getAllByRole('spinbutton')[0], '7')
    const textboxes = screen.getAllByRole('textbox')
    await user.type(textboxes[0], 'New Kid')
    const classSelect = screen.getAllByRole('combobox').find((el) => el.querySelector('option[value="c1"]') && !el.getAttribute('aria-label'))!
    await user.selectOptions(classSelect, 'c1')
    await user.click(screen.getByRole('button', { name: 'Create Student' }))

    await waitFor(() => expect(studentsApi.create).toHaveBeenCalledTimes(1))
    expect(vi.mocked(studentsApi.create).mock.calls[0][0].schoolId).toBeUndefined()
  })

  it('SuperAdmin: school filter lists every school', async () => {
    signIn('SuperAdmin')
    renderWithProviders(<StudentsPage />, { route: '/students' })
    const filter = await screen.findByLabelText('Filter by school')
    await waitFor(() => expect(filter).toHaveTextContent(OTHER_SCHOOL.name))
    expect(schoolsApi.list).toHaveBeenCalled()
  })
})

describe('ChargeRulesPage', () => {
  it("Admin: no school picker, no schoolId sent, and the rule uses the Admin's own academic year", async () => {
    signIn('Admin')
    renderWithProviders(<ChargeRulesPage />, { route: '/charge-rules' })
    const user = userEvent.setup()
    await screen.findByText('Exam Fee')
    await user.click(screen.getByRole('button', { name: '+ New Charge Rule' }))
    expectNoSchoolUi()

    const [classSelect, typeSelect] = screen.getAllByRole('combobox')
    expect(classSelect).not.toHaveTextContent('Other Class')
    await user.selectOptions(typeSelect, 'type-exam')
    await typeNumber(screen.getAllByRole('spinbutton')[1], '500')
    await user.click(screen.getByRole('button', { name: 'Save Rule' }))

    await waitFor(() => expect(chargeRulesApi.create).toHaveBeenCalledTimes(1))
    const payload = vi.mocked(chargeRulesApi.create).mock.calls[0][0]
    expect(payload.schoolId).toBeUndefined()
    expect(payload.academicYear).toBe('2026-27')
  })

  it('SuperAdmin: school picker lists every school', async () => {
    signIn('SuperAdmin')
    renderWithProviders(<ChargeRulesPage />, { route: '/charge-rules' })
    const user = userEvent.setup()
    await screen.findByText('Exam Fee')
    await user.click(screen.getByRole('button', { name: '+ New Charge Rule' }))
    await waitFor(() => expect(screen.getByLabelText('School')).toHaveTextContent(OTHER_SCHOOL.name))
  })
})

describe('FeeStructuresPage', () => {
  it('Admin: no school pickers or column, other schools filtered out, no schoolId on create or bulk', async () => {
    vi.mocked(feeStructuresApi.list).mockResolvedValue([
      aFeeStructure({ id: 'f1', schoolId: 'school-1', classId: 'c1', className: 'Class 1', monthlyTuitionFee: 1000 }),
      aFeeStructure({ id: 'f2', schoolId: 'school-2', classId: 'c2', className: 'Other Class', monthlyTuitionFee: 9999 }),
    ])
    signIn('Admin')
    renderWithProviders(<FeeStructuresPage />, { route: '/fee-structures' })
    const user = userEvent.setup()
    await screen.findByText('₹1,000')
    expectNoSchoolUi()
    expect(screen.queryByText('₹9,999')).not.toBeInTheDocument()

    // Bulk tuition defaults to the Admin's own academic year without fetching any school.
    expect(screen.getByPlaceholderText('e.g. 2024-25')).toHaveValue('2026-27')
    await user.click(screen.getByRole('button', { name: 'Apply Monthly Tuition' }))
    await waitFor(() => expect(studentsApi.bulkMonthlyTuition).toHaveBeenCalledTimes(1))
    expect(vi.mocked(studentsApi.bulkMonthlyTuition).mock.calls[0][0]).toMatchObject({ academicYear: '2026-27', schoolId: undefined })

    await user.selectOptions(screen.getAllByRole('combobox')[0], 'c1')
    await typeNumber(screen.getAllByRole('spinbutton')[0], '1200')
    await user.click(screen.getByRole('button', { name: 'Save Fee Structure' }))
    await waitFor(() => expect(feeStructuresApi.create).toHaveBeenCalledTimes(1))
    expect(vi.mocked(feeStructuresApi.create).mock.calls[0][0].schoolId).toBeUndefined()
  })

  it('SuperAdmin: school pickers and a School column', async () => {
    vi.mocked(feeStructuresApi.list).mockResolvedValue([
      aFeeStructure({ id: 'f2', schoolId: 'school-2', classId: 'c2', className: 'Other Class', monthlyTuitionFee: 9999 }),
    ])
    signIn('SuperAdmin')
    renderWithProviders(<FeeStructuresPage />, { route: '/fee-structures' })
    expect(await screen.findByRole('columnheader', { name: 'School' })).toBeInTheDocument()
    await waitFor(() => expect(screen.getByLabelText('School')).toHaveTextContent(OTHER_SCHOOL.name))
    expect(screen.getByLabelText('Bulk school')).toBeInTheDocument()
  })
})

describe('TransportFeesPage', () => {
  it('Admin: no school picker and no schoolId on create', async () => {
    signIn('Admin')
    renderWithProviders(<TransportFeesPage />, { route: '/transport-fees' })
    const user = userEvent.setup()
    await screen.findByText('No transport fees')
    expectNoSchoolUi()

    await user.type(screen.getByPlaceholderText('e.g. Sasaram Town'), 'Town')
    await typeNumber(screen.getByRole('spinbutton'), '500')
    await user.click(screen.getByRole('button', { name: 'Add Transport Fee' }))
    await waitFor(() => expect(transportFeesApi.create).toHaveBeenCalledTimes(1))
    expect(vi.mocked(transportFeesApi.create).mock.calls[0][0].schoolId).toBeUndefined()
  })

  it('SuperAdmin: must pick a school, which is sent', async () => {
    signIn('SuperAdmin')
    renderWithProviders(<TransportFeesPage />, { route: '/transport-fees' })
    const user = userEvent.setup()
    await screen.findByText('No transport fees')
    await user.type(screen.getByPlaceholderText('e.g. Sasaram Town'), 'Town')
    await typeNumber(screen.getByRole('spinbutton'), '500')
    expect(screen.getByRole('button', { name: 'Add Transport Fee' })).toBeDisabled()

    await waitFor(() => expect(screen.getByLabelText('School')).toHaveTextContent(OTHER_SCHOOL.name))
    await user.selectOptions(screen.getByLabelText('School'), 'school-2')
    await user.click(screen.getByRole('button', { name: 'Add Transport Fee' }))
    await waitFor(() => expect(transportFeesApi.create).toHaveBeenCalledTimes(1))
    expect(vi.mocked(transportFeesApi.create).mock.calls[0][0].schoolId).toBe('school-2')
  })
})

describe('ImportStudentsPage', () => {
  const file = new File(['fake'], 'students.xlsx')

  it.each<Role>(['Admin', 'Staff'])('%s: no school picker and no schoolId on import', async (role) => {
    signIn(role)
    renderWithProviders(<ImportStudentsPage />, { route: '/students/import' })
    const user = userEvent.setup()
    await user.upload(screen.getByLabelText('Excel file (.xlsx/.xls)'), file)
    expectNoSchoolUi()

    await user.click(screen.getByRole('button', { name: 'Check file' }))
    await waitFor(() => expect(studentsApi.import).toHaveBeenCalledTimes(1))
    expect(vi.mocked(studentsApi.import).mock.calls[0][1]).toBeUndefined()
  })

  it('SuperAdmin: must pick the target school, which is sent', async () => {
    signIn('SuperAdmin')
    renderWithProviders(<ImportStudentsPage />, { route: '/students/import' })
    const user = userEvent.setup()
    await user.upload(screen.getByLabelText('Excel file (.xlsx/.xls)'), file)
    expect(screen.getByRole('button', { name: 'Check file' })).toBeDisabled()

    await waitFor(() => expect(screen.getByLabelText('School')).toHaveTextContent(OTHER_SCHOOL.name))
    await user.selectOptions(screen.getByLabelText('School'), 'school-2')
    await user.click(screen.getByRole('button', { name: 'Check file' }))
    await waitFor(() => expect(studentsApi.import).toHaveBeenCalledTimes(1))
    expect(vi.mocked(studentsApi.import).mock.calls[0][1]).toBe('school-2')
  })
})
