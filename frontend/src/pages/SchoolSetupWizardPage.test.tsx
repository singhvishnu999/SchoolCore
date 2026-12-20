import { beforeEach, describe, expect, it, vi } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { Route } from 'react-router-dom'
import { feeStructuresApi, schoolsApi, studentsApi, transportFeesApi, usersApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import type { ClassRoom, FeeStructure, Role } from '@/types'
import { SchoolSetupWizardPage } from './SchoolSetupWizardPage'
import { aFeeStructure, aSchool, aTransportFee, aUser } from '@/test/fixtures'

vi.mock('@/api')
// Multi-step flows with many typed keystrokes: allow for a busy machine (the full suite runs files in parallel).
vi.setConfig({ testTimeout: 30_000 })

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

const existingSchool = aSchool({ id: 'school-9', name: 'Other School', academicYearStartMonth: 4, currentAcademicYear: '2026-27', status: 'Active', receiptPrefix: 'GVA' })
const school = aSchool({ id: 'school-1', name: 'Green Valley Academy', academicYearStartMonth: 4, currentAcademicYear: '2026-27', status: 'Active', receiptPrefix: 'GVA2', directorName: 'Dr. Kept' })
const cls = (id: string, name: string, sortOrder: number): ClassRoom => ({ id, schoolId: 'school-1', name, sortOrder })
const fee = (id: string, classId: string, amount: number): FeeStructure => aFeeStructure({ id, schoolId: 'school-1', classId, className: classId, monthlyTuitionFee: amount })

let classes: ClassRoom[]
let fees: FeeStructure[]

/** Renders the wizard at a URL, with both wizard routes mounted (creating a school navigates to the resume URL). */
function renderWizard(route: string, role: Role = 'SuperAdmin') {
  authState.current = makeAuth(makeUser(role))
  const path = route.startsWith('/schools/new') ? '/schools/new' : '/schools/:id/setup'
  const otherPath = path === '/schools/new' ? '/schools/:id/setup' : '/schools/new'
  return renderWithProviders(<SchoolSetupWizardPage />, {
    route,
    path,
    extraRoutes: <Route path={otherPath} element={<SchoolSetupWizardPage />} />,
  })
}

const currentStep = () => screen.getByRole('button', { current: 'step' })

describe('SchoolSetupWizardPage', () => {
  beforeEach(() => {
    classes = []
    fees = []
    vi.mocked(schoolsApi.list).mockResolvedValue([existingSchool, school])
    vi.mocked(studentsApi.classes).mockImplementation(async () => classes)
    vi.mocked(feeStructuresApi.list).mockImplementation(async () => fees)
    vi.mocked(transportFeesApi.list).mockResolvedValue([])
    vi.mocked(usersApi.list).mockResolvedValue([])
  })

  it.each<Role>(['Admin', 'Staff'])('is restricted for %s', async (role) => {
    renderWizard('/schools/new', role)
    expect(await screen.findByText('Restricted')).toBeInTheDocument()
    expect(schoolsApi.create).not.toHaveBeenCalled()
  })

  it.each<Role>(['Admin', 'Staff'])('cannot be resumed by %s', async (role) => {
    renderWizard('/schools/school-1/setup', role)
    expect(await screen.findByText('Restricted')).toBeInTheDocument()
  })

  it('creates the school with the default receipt prefix and moves on to the classes step', async () => {
    vi.mocked(schoolsApi.create).mockResolvedValue({ ...school, id: 'school-new', name: 'Green Valley Academy East', receiptPrefix: 'GVAE' })
    renderWizard('/schools/new')
    const user = userEvent.setup()

    await user.type(await screen.findByLabelText('School name'), 'Green Valley Academy East')
    // The default it will get is shown before saving; another school's prefix is skipped.
    expect(screen.getByText(/Leave blank to use GVAE/)).toBeInTheDocument()
    expect((screen.getByLabelText('Current academic year') as HTMLInputElement).value).toMatch(/^\d{4}-\d{2}$/)
    await user.type(screen.getByLabelText('Address (optional)'), 'Main Road')
    await user.click(screen.getByRole('button', { name: 'Create school & continue' }))

    await waitFor(() => expect(screen.getByTestId('location')).toHaveTextContent('/schools/school-new/setup'))
    expect(vi.mocked(schoolsApi.create).mock.calls[0][0]).toMatchObject({ name: 'Green Valley Academy East', address: 'Main Road', status: 'Active', receiptPrefix: undefined })
  })

  it('shows the default prefix with a suffix when the initials are taken', async () => {
    renderWizard('/schools/new')
    const user = userEvent.setup()
    await user.type(await screen.findByLabelText('School name'), 'Green Valley Academy')
    // GVA and GVA2 are taken by the two existing schools.
    expect(screen.getByText(/Leave blank to use GVA3/)).toBeInTheDocument()
  })

  it('validates the school form before saving', async () => {
    renderWizard('/schools/new')
    const user = userEvent.setup()
    await user.type(await screen.findByLabelText('School name'), 'Other School')
    const year = screen.getByLabelText('Current academic year')
    await user.clear(year)
    await user.type(year, '2026-28')
    await user.type(screen.getByLabelText('Receipt prefix'), 'X')
    await user.click(screen.getByRole('button', { name: 'Create school & continue' }))

    expect(await screen.findByText('Use two consecutive years, e.g. 2026-27.')).toBeInTheDocument()
    expect(screen.getByText('Receipt prefix must be 2 to 6 letters (A-Z) or digits.')).toBeInTheDocument()
    expect(schoolsApi.create).not.toHaveBeenCalled()
  })

  it('shows server validation errors on the right fields', async () => {
    vi.mocked(schoolsApi.create).mockRejectedValueOnce({
      problem: { title: 'One or more validation errors occurred.' },
      validation: { CurrentAcademicYear: ['Academic year must look like 2026-27.'] },
    })
    vi.mocked(schoolsApi.create).mockRejectedValueOnce({ problem: { status: 409, detail: "Receipt prefix 'ABC' is already used by another school." } })
    renderWizard('/schools/new')
    const user = userEvent.setup()

    await user.type(await screen.findByLabelText('School name'), 'New Horizon School')
    await user.click(screen.getByRole('button', { name: 'Create school & continue' }))
    expect(await screen.findByText('Academic year must look like 2026-27.')).toBeInTheDocument()
    expect(screen.getByLabelText('Current academic year')).toHaveAttribute('aria-invalid', 'true')

    await user.type(screen.getByLabelText('Receipt prefix'), 'abc')
    await user.click(screen.getByRole('button', { name: 'Create school & continue' }))
    expect(await screen.findByText("Receipt prefix 'ABC' is already used by another school.")).toBeInTheDocument()
    expect(screen.getByLabelText('Receipt prefix')).toHaveAttribute('aria-invalid', 'true')
    expect(vi.mocked(schoolsApi.create).mock.calls[1][0]).toMatchObject({ receiptPrefix: 'ABC' })
  })

  it('resumes at the first step not done and shows which steps are done', async () => {
    classes = [cls('c1', 'Nursery', 1), cls('c2', 'LKG', 2)]
    fees = [fee('f1', 'c1', 500)]
    renderWizard('/schools/school-1/setup')

    expect(await screen.findByText('Setting up Green Valley Academy')).toBeInTheDocument()
    expect(currentStep()).toHaveTextContent('Fee structure')
    expect(screen.getByTestId('step-status-school')).toHaveTextContent('Done')
    expect(screen.getByTestId('step-status-classes')).toHaveTextContent('Done (2)')
    expect(screen.getByTestId('step-status-fees')).toHaveTextContent('1 of 2')
    expect(screen.getByTestId('step-status-transport')).toHaveTextContent('Optional')
    expect(screen.getByTestId('step-status-admin')).toHaveTextContent('To do')
    expect(screen.getByLabelText('Monthly tuition for Nursery')).toHaveValue(500)
    expect(screen.getByLabelText('Monthly tuition for LKG')).toHaveValue(null)
  })

  it('editing the saved school keeps the fields the wizard does not show', async () => {
    vi.mocked(schoolsApi.update).mockResolvedValue(school)
    renderWizard('/schools/school-1/setup?step=school')
    const user = userEvent.setup()

    await user.type(await screen.findByLabelText('Address (optional)'), 'New Road')
    await user.click(screen.getByRole('button', { name: 'Save & continue' }))

    await waitFor(() => expect(schoolsApi.update).toHaveBeenCalledTimes(1))
    expect(schoolsApi.create).not.toHaveBeenCalled()
    expect(vi.mocked(schoolsApi.update).mock.calls[0]).toEqual(['school-1', expect.objectContaining({ address: 'New Road', directorName: 'Dr. Kept', receiptPrefix: 'GVA2' })])
    await waitFor(() => expect(currentStep()).toHaveTextContent('Classes'))
  })

  it('quick-fills the preset, lets the user edit it, and saves each class once', async () => {
    vi.mocked(studentsApi.createClass).mockImplementation(async (input) => {
      const created = cls(`id-${input.name}`, input.name, input.sortOrder)
      classes = [...classes, created]
      return created
    })
    renderWizard('/schools/school-1/setup?step=classes')
    const user = userEvent.setup()

    await user.click(await screen.findByRole('button', { name: /Quick fill/ }))
    expect(screen.getAllByLabelText(/^Class name/)).toHaveLength(15)
    expect(screen.getByLabelText('Class name 1')).toHaveValue('Nursery')
    expect(screen.getByLabelText('Class name 15')).toHaveValue('Class 12')

    await user.clear(screen.getByLabelText('Class name 1'))
    await user.type(screen.getByLabelText('Class name 1'), 'Play Group')
    await user.click(screen.getByRole('button', { name: 'Remove Class 12' }))
    await user.click(screen.getByRole('button', { name: 'Save & continue' }))

    await waitFor(() => expect(currentStep()).toHaveTextContent('Fee structure'))
    expect(studentsApi.createClass).toHaveBeenCalledTimes(14)
    expect(vi.mocked(studentsApi.createClass).mock.calls[0][0]).toEqual({ name: 'Play Group', sortOrder: 1, schoolId: 'school-1' })
    expect(vi.mocked(studentsApi.createClass).mock.calls.map((call) => call[0].name)).not.toContain('Class 12')
    // The fee step lists the classes just saved.
    expect(await screen.findByLabelText('Monthly tuition for Play Group')).toBeInTheDocument()
  })

  it('going back to saved classes edits them instead of creating duplicates', async () => {
    classes = [cls('c1', 'Nursery', 1)]
    vi.mocked(studentsApi.updateClass).mockResolvedValue(cls('c1', 'Nursery A', 1))
    vi.mocked(studentsApi.createClass).mockResolvedValue(cls('c2', 'LKG', 2))
    renderWizard('/schools/school-1/setup?step=classes')
    const user = userEvent.setup()

    await user.click(await screen.findByRole('button', { name: 'Add class' }))
    await user.type(screen.getByLabelText('Class name 2'), 'LKG')

    await user.clear(screen.getByLabelText('Class name 1'))
    await user.type(screen.getByLabelText('Class name 1'), 'Nursery A')
    await user.click(screen.getByRole('button', { name: 'Save & continue' }))

    await waitFor(() => expect(studentsApi.updateClass).toHaveBeenCalledWith('c1', { name: 'Nursery A', sortOrder: 1 }))
    expect(studentsApi.createClass).toHaveBeenCalledTimes(1)
    expect(studentsApi.createClass).toHaveBeenCalledWith({ name: 'LKG', sortOrder: 2, schoolId: 'school-1' })
  })

  it('the quick fill skips classes that already exist', async () => {
    classes = [cls('c1', 'Nursery', 1)]
    renderWizard('/schools/school-1/setup?step=classes')
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: /Quick fill/ }))
    expect(screen.getAllByLabelText(/^Class name/)).toHaveLength(15)
    expect(screen.getAllByDisplayValue('Nursery')).toHaveLength(1)
    expect(screen.getByLabelText('Sort order 2')).toHaveValue(2)
  })

  it('marks invalid class rows and per-row server errors, and does not create a saved row twice on retry', async () => {
    vi.mocked(studentsApi.createClass)
      .mockResolvedValueOnce(cls('c-ok', 'UKG', 1))
      .mockRejectedValueOnce({ problem: { status: 409, detail: 'A class with this name already exists.' } })
      .mockResolvedValueOnce(cls('c-ok2', 'Class 1', 2))
    renderWizard('/schools/school-1/setup?step=classes')
    const user = userEvent.setup()

    await user.click(await screen.findByRole('button', { name: 'Add class' }))
    await user.click(screen.getByRole('button', { name: 'Add class' }))
    await user.type(screen.getByLabelText('Class name 1'), 'UKG')
    await user.type(screen.getByLabelText('Class name 2'), 'ukg')
    await user.click(screen.getByRole('button', { name: 'Save & continue' }))
    expect(await screen.findAllByText('Two classes have this name.')).toHaveLength(2)
    expect(studentsApi.createClass).not.toHaveBeenCalled()

    await user.clear(screen.getByLabelText('Class name 2'))
    await user.type(screen.getByLabelText('Class name 2'), 'Class 1')
    await user.click(screen.getByRole('button', { name: 'Save & continue' }))
    expect(await screen.findByText('A class with this name already exists.')).toBeInTheDocument()
    expect(currentStep()).toHaveTextContent('Classes')

    await user.click(screen.getByRole('button', { name: 'Save & continue' }))
    await waitFor(() => expect(studentsApi.createClass).toHaveBeenCalledTimes(3))
    expect(vi.mocked(studentsApi.createClass).mock.calls.map((call) => call[0].name)).toEqual(['UKG', 'Class 1', 'Class 1'])
  })

  it('copies one tuition amount to every class, then creates or updates each fee structure', async () => {
    classes = [cls('c1', 'Nursery', 1), cls('c2', 'LKG', 2), cls('c3', 'UKG', 3)]
    fees = [fee('f1', 'c1', 500)]
    vi.mocked(feeStructuresApi.create).mockImplementation(async (input) => aFeeStructure({ id: `f-${input.classId}`, ...input, schoolId: 'school-1' }))
    vi.mocked(feeStructuresApi.update).mockImplementation(async (id, input) => aFeeStructure({ id, schoolId: 'school-1', ...input }))
    renderWizard('/schools/school-1/setup?step=fees')
    const user = userEvent.setup()

    await user.type(await screen.findByLabelText('Same monthly tuition for every class'), '650')
    await user.click(screen.getByRole('button', { name: 'Copy to all classes' }))
    for (const name of ['Nursery', 'LKG', 'UKG']) expect(screen.getByLabelText(`Monthly tuition for ${name}`)).toHaveValue(650)
    await user.clear(screen.getByLabelText('Monthly tuition for UKG'))
    await user.type(screen.getByLabelText('Monthly tuition for UKG'), '700')
    await user.click(screen.getByRole('button', { name: 'Save & continue' }))

    await waitFor(() => expect(currentStep()).toHaveTextContent('Transport'))
    expect(feeStructuresApi.update).toHaveBeenCalledWith('f1', expect.objectContaining({ classId: 'c1', monthlyTuitionFee: 650 }))
    expect(feeStructuresApi.create).toHaveBeenCalledTimes(2)
    expect(feeStructuresApi.create).toHaveBeenCalledWith(expect.objectContaining({ classId: 'c2', monthlyTuitionFee: 650, schoolId: 'school-1' }))
    expect(feeStructuresApi.create).toHaveBeenCalledWith(expect.objectContaining({ classId: 'c3', monthlyTuitionFee: 700, schoolId: 'school-1' }))
  })

  it('rejects a zero tuition and shows a server error on its class row', async () => {
    classes = [cls('c1', 'Nursery', 1), cls('c2', 'LKG', 2)]
    vi.mocked(feeStructuresApi.create)
      .mockRejectedValueOnce({ problem: { title: 'Bad' }, validation: { classId: ['A fee structure already exists for this class.'] } })
    renderWizard('/schools/school-1/setup?step=fees')
    const user = userEvent.setup()

    await user.type(await screen.findByLabelText('Monthly tuition for Nursery'), '0')
    await user.click(screen.getByRole('button', { name: 'Save & continue' }))
    expect(await screen.findByText('Monthly tuition must be greater than zero.')).toBeInTheDocument()

    await user.clear(screen.getByLabelText('Monthly tuition for Nursery'))
    await user.type(screen.getByLabelText('Monthly tuition for Nursery'), '500')
    await user.click(screen.getByRole('button', { name: 'Save & continue' }))
    const row = (await screen.findByText('A fee structure already exists for this class.')).closest('tr')!
    expect(within(row).getByText('Nursery')).toBeInTheDocument()
    expect(currentStep()).toHaveTextContent('Fee structure')
  })

  it('transport can be skipped', async () => {
    renderWizard('/schools/school-1/setup?step=transport')
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: 'Skip this step' }))
    expect(currentStep()).toHaveTextContent('First Admin')
    expect(transportFeesApi.create).not.toHaveBeenCalled()
  })

  it('saves transport areas', async () => {
    vi.mocked(transportFeesApi.create).mockResolvedValue(aTransportFee({ id: 't1', schoolId: 'school-1', area: 'North', monthlyFee: 300 }))
    renderWizard('/schools/school-1/setup?step=transport')
    const user = userEvent.setup()
    await user.type(await screen.findByLabelText('Area 1'), 'North')
    await user.type(screen.getByLabelText('Monthly fee 1'), '300')
    await user.click(screen.getByRole('button', { name: 'Save & continue' }))
    await waitFor(() => expect(currentStep()).toHaveTextContent('First Admin'))
    expect(transportFeesApi.create).toHaveBeenCalledWith({ area: 'North', monthlyFee: 300, notes: undefined, schoolId: 'school-1' })
  })

  it('creates the first Admin for this school, with password rules and server errors on the fields', async () => {
    vi.mocked(usersApi.create)
      .mockRejectedValueOnce({ problem: { title: 'Bad' }, validation: { Username: ['A user with that username already exists.'] } })
      .mockResolvedValueOnce(aUser({ id: 'u1' }))
    renderWizard('/schools/school-1/setup?step=admin')
    const user = userEvent.setup()

    await user.type(await screen.findByLabelText('Admin username'), 'gva.admin')
    await user.type(screen.getByLabelText('Password'), 'weak')
    await user.type(screen.getByLabelText('Confirm password'), 'weak')
    await user.click(screen.getByRole('button', { name: 'Create Admin & continue' }))
    expect(await screen.findByText('Password must be at least 8 characters.')).toBeInTheDocument()
    expect(usersApi.create).not.toHaveBeenCalled()

    await user.clear(screen.getByLabelText('Password'))
    await user.type(screen.getByLabelText('Password'), 'Strong@2026')
    await user.clear(screen.getByLabelText('Confirm password'))
    await user.type(screen.getByLabelText('Confirm password'), 'Strong@2026')
    await user.click(screen.getByRole('button', { name: 'Create Admin & continue' }))
    expect(await screen.findByText('A user with that username already exists.')).toBeInTheDocument()
    expect(screen.getByLabelText('Admin username')).toHaveAttribute('aria-invalid', 'true')

    await user.clear(screen.getByLabelText('Admin username'))
    await user.type(screen.getByLabelText('Admin username'), 'gva.admin2')
    await user.click(screen.getByRole('button', { name: 'Create Admin & continue' }))
    await waitFor(() => expect(currentStep()).toHaveTextContent('Summary'))
    expect(vi.mocked(usersApi.create).mock.calls[1][0]).toEqual({ username: 'gva.admin2', password: 'Strong@2026', role: 'Admin', schoolId: 'school-1' })
  })

  it('does not offer a second Admin form when the school already has one', async () => {
    vi.mocked(usersApi.list).mockResolvedValue([aUser({ id: 'u1', username: 'gva.admin', role: 'Admin', schoolId: 'school-1', active: true })])
    renderWizard('/schools/school-1/setup?step=admin')
    expect(await screen.findByText('gva.admin')).toBeInTheDocument()
    expect(screen.queryByLabelText('Admin username')).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Add another Admin' })).toBeInTheDocument()
  })

  it('navigates with Back and the step list', async () => {
    renderWizard('/schools/school-1/setup?step=admin')
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: 'Back' }))
    expect(currentStep()).toHaveTextContent('Transport')
    await user.click(screen.getByRole('button', { name: /1\. School/ }))
    expect(currentStep()).toHaveTextContent('School')
    expect(screen.getByLabelText('School name')).toHaveValue('Green Valley Academy')
  })

  it('summarises what was created and what was skipped, with links onward', async () => {
    classes = [cls('c1', 'Nursery', 1), cls('c2', 'LKG', 2)]
    fees = [fee('f1', 'c1', 500)]
    vi.mocked(usersApi.list).mockResolvedValue([aUser({ id: 'u1', username: 'gva.admin', role: 'Admin', schoolId: 'school-1', active: true })])
    renderWizard('/schools/school-1/setup?step=summary')

    const summary = await screen.findByRole('list', { name: 'Setup summary' })
    expect(screen.getByText('Setup not finished yet')).toBeInTheDocument()
    expect(within(summary).getByText('Nursery, LKG')).toBeInTheDocument()
    expect(within(summary).getByText('No monthly tuition yet for: LKG.')).toBeInTheDocument()
    expect(within(summary).getByText(/Skipped: no transport areas/)).toBeInTheDocument()
    expect(within(summary).getByText('gva.admin')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Import students' })).toHaveAttribute('href', '/students/import')
    expect(screen.getByRole('link', { name: 'Fee Structures' })).toHaveAttribute('href', '/fee-structures')
  })

  it('shows "School not found" for an unknown school id', async () => {
    renderWizard('/schools/missing/setup')
    expect(await screen.findByText('School not found')).toBeInTheDocument()
  })
})
