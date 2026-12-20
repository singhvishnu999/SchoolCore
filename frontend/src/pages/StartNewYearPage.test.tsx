import { beforeEach, describe, expect, it, vi } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { academicYearApi, schoolsApi } from '@/api'
import { aSchool } from '@/test/fixtures'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import type { RolloverPreview, RolloverStudent, RolloverSummary } from '@/lib/academicYearRollover'
import { StartNewYearPage } from './StartNewYearPage'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

function aStudent(overrides: Partial<RolloverStudent>): RolloverStudent {
  return {
    studentId: 's',
    admissionNo: 1,
    name: 'Student',
    fatherName: null,
    classId: 'c-nur',
    className: 'Nursery',
    transportArea: null,
    outstandingBalance: 0,
    defaultAction: 'Promote',
    ...overrides,
  }
}

function aPreview(overrides: Partial<RolloverPreview> = {}): RolloverPreview {
  return {
    schoolId: 'school-1',
    schoolName: 'Green Valley Academy',
    currentAcademicYear: '2026-27',
    targetAcademicYear: '2027-28',
    academicYearStartMonth: 4,
    newYearStartDate: '2027-04-01',
    classes: [
      { classId: 'c-nur', className: 'Nursery', sortOrder: 1, studentCount: 2, nextClassId: 'c-lkg', nextClassName: 'LKG', hasFeeStructure: true, monthlyTuitionFee: 400 },
      { classId: 'c-lkg', className: 'LKG', sortOrder: 2, studentCount: 1, nextClassId: 'c-1', nextClassName: 'Class 1', hasFeeStructure: true, monthlyTuitionFee: 500 },
      { classId: 'c-1', className: 'Class 1', sortOrder: 3, studentCount: 2, nextClassId: null, nextClassName: null, hasFeeStructure: true, monthlyTuitionFee: 600 },
    ],
    students: [
      aStudent({ studentId: 's1', admissionNo: 11, name: 'Asha', outstandingBalance: 1200 }),
      aStudent({ studentId: 's2', admissionNo: 12, name: 'Bina' }),
      aStudent({ studentId: 's3', admissionNo: 13, name: 'Chetan', classId: 'c-lkg', className: 'LKG', outstandingBalance: 500 }),
      aStudent({ studentId: 's4', admissionNo: 14, name: 'Dev', classId: 'c-1', className: 'Class 1', defaultAction: 'Graduate' }),
      aStudent({ studentId: 's5', admissionNo: 15, name: 'Esha', classId: 'c-1', className: 'Class 1', outstandingBalance: 300, defaultAction: 'Graduate' }),
    ],
    totalOutstanding: 2000,
    currentYearChargeRules: 2,
    targetYearChargeRules: 0,
    warnings: ['2027-28 has no charge rules yet.'],
    ...overrides,
  }
}

function aSummary(overrides: Partial<RolloverSummary> = {}): RolloverSummary {
  return {
    id: 'r1',
    schoolId: 'school-1',
    fromYear: '2026-27',
    toYear: '2027-28',
    runAt: '2027-03-30T10:00:00Z',
    runBy: 'admin.user',
    promotedCount: 1,
    detainedCount: 2,
    graduatedCount: 1,
    leftCount: 1,
    chargesCreated: 36,
    chargeRulesCopied: 2,
    oldDuesCarriedForward: 2000,
    ...overrides,
  }
}

describe('StartNewYearPage', () => {
  beforeEach(() => {
    authState.current = makeAuth(makeUser('Admin'))
    vi.mocked(academicYearApi.preview).mockResolvedValue(aPreview())
    vi.mocked(academicYearApi.history).mockResolvedValue([])
    vi.mocked(academicYearApi.run).mockResolvedValue(aSummary())
    vi.mocked(schoolsApi.list).mockResolvedValue([aSchool({ id: 'school-1' }), aSchool({ id: 'school-2', name: 'Hill View School', receiptPrefix: 'HVS' })])
  })

  it('walks through mapping, student overrides and a typed confirmation, then shows the result', async () => {
    const user = userEvent.setup()
    renderWithProviders(<StartNewYearPage />, { route: '/academic-year' })

    // Step 1: default mapping, the last class leaves as Alumni; warnings and the rule copy are shown.
    expect(await screen.findByLabelText('Nursery moves to')).toHaveValue('c-lkg')
    expect(screen.getByLabelText('Class 1 moves to')).toHaveValue('')
    expect(screen.getByText(/has no charge rules yet/)).toBeInTheDocument()
    expect(screen.getByRole('checkbox', { name: /Copy the 2 charge rule/ })).toBeChecked()
    expect(academicYearApi.preview).toHaveBeenCalledWith(undefined)
    await user.click(screen.getByRole('button', { name: 'Next: students' }))

    // Step 2: detain the whole Nursery in bulk, mark Dev Left; old dues are visible.
    expect(screen.getByText('₹1,200')).toBeInTheDocument()
    await user.selectOptions(screen.getByLabelText('Class'), 'c-nur')
    expect(screen.queryByText('Chetan')).not.toBeInTheDocument()
    await user.click(screen.getByLabelText('Select all shown'))
    await user.click(screen.getByRole('button', { name: 'Detain selected' }))
    expect(screen.getByLabelText('Action for Asha')).toHaveValue('Detain')
    expect(screen.getByLabelText('Action for Bina')).toHaveValue('Detain')
    await user.selectOptions(screen.getByLabelText('Class'), '')
    await user.selectOptions(screen.getByLabelText('Action for Dev'), 'Leave')
    const chetanRow = screen.getByText('Chetan').closest('tr')!
    expect(within(chetanRow).getByText('→ Class 1')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Next: confirm' }))

    // Step 3: summary, and the button only works once the year is typed.
    expect(screen.getByTestId('rollover-summary')).toHaveTextContent('1 promoted, 2 detained, 1 graduated, 1 marked left; ₹2,000 old dues carried forward')
    const start = screen.getByRole('button', { name: 'Start 2027-28' })
    expect(start).toBeDisabled()
    await user.type(screen.getByLabelText(/to confirm/), '2027-2')
    expect(start).toBeDisabled()
    await user.type(screen.getByLabelText(/to confirm/), '8')
    expect(start).toBeEnabled()
    await user.click(start)

    expect(academicYearApi.run).toHaveBeenCalledWith({
      schoolId: undefined,
      expectedCurrentAcademicYear: '2026-27',
      targetAcademicYear: '2027-28',
      classMappings: [
        { fromClassId: 'c-nur', toClassId: 'c-lkg' },
        { fromClassId: 'c-lkg', toClassId: 'c-1' },
        { fromClassId: 'c-1', toClassId: null },
      ],
      studentOverrides: [
        { studentId: 's1', action: 'Detain' },
        { studentId: 's2', action: 'Detain' },
        { studentId: 's4', action: 'Leave' },
      ],
      copyChargeRules: true,
    })
    expect(await screen.findByText('Academic year 2027-28 started')).toBeInTheDocument()
    expect(screen.getByText(/36 new charges generated, 2 charge rule\(s\) copied/)).toBeInTheDocument()
    expect(authState.current.refreshUser).toHaveBeenCalled()
  })

  it('updates the summary when the class mapping changes', async () => {
    const user = userEvent.setup()
    renderWithProviders(<StartNewYearPage />, { route: '/academic-year' })

    // LKG stays in LKG (detained), Nursery leaves as Alumni.
    await user.selectOptions(await screen.findByLabelText('LKG moves to'), 'c-lkg')
    await user.selectOptions(screen.getByLabelText('Nursery moves to'), '')
    await user.click(screen.getByRole('button', { name: 'Next: students' }))
    await user.click(screen.getByRole('button', { name: 'Next: confirm' }))

    expect(screen.getByTestId('rollover-summary')).toHaveTextContent('0 promoted, 1 detained, 4 graduated, 0 marked left')
  })

  it('shows why the server refused to run it', async () => {
    vi.mocked(academicYearApi.run).mockRejectedValue({ problem: { status: 409, detail: { message: 'Academic year 2027-28 was already started for this school.' } } })
    const user = userEvent.setup()
    renderWithProviders(<StartNewYearPage />, { route: '/academic-year' })

    await user.click(await screen.findByRole('button', { name: 'Next: students' }))
    await user.click(screen.getByRole('button', { name: 'Next: confirm' }))
    await user.type(screen.getByLabelText(/to confirm/), '2027-28')
    await user.click(screen.getByRole('button', { name: 'Start 2027-28' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Academic year 2027-28 was already started for this school.')
    expect(authState.current.refreshUser).not.toHaveBeenCalled()
  })

  it('lets a SuperAdmin pick the school first and shows its previous rollovers', async () => {
    authState.current = makeAuth(makeUser('SuperAdmin'))
    vi.mocked(academicYearApi.history).mockResolvedValue([aSummary({ fromYear: '2025-26', toYear: '2026-27' })])
    const user = userEvent.setup()
    renderWithProviders(<StartNewYearPage />, { route: '/academic-year' })

    expect(await screen.findByText('Choose a school')).toBeInTheDocument()
    expect(academicYearApi.preview).not.toHaveBeenCalled()
    await user.selectOptions(await screen.findByLabelText('School'), 'school-2')

    expect(await screen.findByLabelText('Nursery moves to')).toBeInTheDocument()
    expect(academicYearApi.preview).toHaveBeenCalledWith('school-2')
    expect(academicYearApi.history).toHaveBeenCalledWith('school-2')
    expect(await screen.findByText('2025-26 → 2026-27')).toBeInTheDocument()
  })
})
