import { beforeEach, describe, expect, it, vi } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { chargeRulesApi, chargeTypesApi, schoolsApi, studentsApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import type { Role } from '@/types'
import { ChargeRulesPage } from './ChargeRulesPage'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

const chargeTypes = [
  { id: 'type-tuition', name: 'Tuition', isRecurringMonthly: true },
  { id: 'type-exam', name: 'Exam Fee', isRecurringMonthly: false },
]

const rules = [
  { id: 'rule-1', schoolId: 'school-1', classId: null, className: 'All', chargeTypeId: 'type-exam', chargeTypeName: 'Exam Fee', monthIndex: 6, amount: 500, mandatory: true, academicYear: '2026-27' },
]

function renderPage(role: Role) {
  authState.current = makeAuth(makeUser(role))
  return renderWithProviders(<ChargeRulesPage />, { route: '/charge-rules' })
}

/** The Charge Types table is the one whose header has a "Recurring" column. */
async function chargeTypesTable() {
  const header = await screen.findByRole('columnheader', { name: 'Recurring' })
  return header.closest('table') as HTMLTableElement
}

describe('ChargeRulesPage', () => {
  beforeEach(() => {
    vi.mocked(chargeTypesApi.list).mockResolvedValue(chargeTypes)
    vi.mocked(chargeRulesApi.list).mockResolvedValue(rules)
    vi.mocked(studentsApi.classes).mockResolvedValue([])
    vi.mocked(schoolsApi.list).mockResolvedValue([])
    vi.mocked(chargeTypesApi.delete).mockResolvedValue(undefined)
  })

  it('hides the charge-type Delete button from Admin', async () => {
    renderPage('Admin')
    const table = await chargeTypesTable()

    expect(within(table).getByText('Tuition')).toBeInTheDocument()
    expect(within(table).queryByRole('button', { name: 'Delete' })).not.toBeInTheDocument()
  })

  it('hides the Add Charge Type form from Admin and shows it to SuperAdmin', async () => {
    const { unmount } = renderPage('Admin')
    await chargeTypesTable()
    expect(screen.queryByRole('button', { name: 'Add Charge Type' })).not.toBeInTheDocument()
    expect(screen.getByText(/managed by the SuperAdmin/i)).toBeInTheDocument()
    unmount()

    renderPage('SuperAdmin')
    await chargeTypesTable()
    expect(screen.getByRole('button', { name: 'Add Charge Type' })).toBeInTheDocument()
  })

  it('still lets Admin delete charge rules', async () => {
    renderPage('Admin')
    const rulesTable = (await screen.findByRole('columnheader', { name: 'Actions' })).closest('table') as HTMLTableElement

    expect(within(rulesTable).getByRole('button', { name: 'Delete' })).toBeInTheDocument()
  })

  it('shows the charge-type Delete button to SuperAdmin and deletes after confirmation', async () => {
    renderPage('SuperAdmin')
    const table = await chargeTypesTable()
    const user = userEvent.setup()

    const deleteButtons = within(table).getAllByRole('button', { name: 'Delete' })
    expect(deleteButtons).toHaveLength(chargeTypes.length)

    await user.click(deleteButtons[0])
    expect(screen.getByText('Delete this charge type? This cannot be undone.')).toBeInTheDocument()
    expect(chargeTypesApi.delete).not.toHaveBeenCalled()

    await user.click(screen.getByRole('button', { name: 'Confirm' }))
    expect(await screen.findByText('Charge type deleted successfully.')).toBeInTheDocument()
    expect(vi.mocked(chargeTypesApi.delete).mock.calls[0][0]).toBe('type-tuition')
  })

  it('does not delete when the SuperAdmin cancels', async () => {
    renderPage('SuperAdmin')
    const table = await chargeTypesTable()
    const user = userEvent.setup()

    await user.click(within(table).getAllByRole('button', { name: 'Delete' })[0])
    await user.click(screen.getByRole('button', { name: 'Cancel' }))

    expect(screen.queryByText('Delete this charge type? This cannot be undone.')).not.toBeInTheDocument()
    expect(chargeTypesApi.delete).not.toHaveBeenCalled()
  })

  it('is restricted for Staff', () => {
    renderPage('Staff')
    expect(screen.getByText('Restricted')).toBeInTheDocument()
    expect(chargeTypesApi.list).not.toHaveBeenCalled()
  })

  it('shows the 409 message when the charge type is still in use', async () => {
    vi.mocked(chargeTypesApi.delete).mockRejectedValue({ problem: { detail: { message: 'Charge type is used by 3 charges and cannot be deleted.' } } })
    renderPage('SuperAdmin')
    const table = await chargeTypesTable()
    const user = userEvent.setup()

    await user.click(within(table).getAllByRole('button', { name: 'Delete' })[0])
    await user.click(screen.getByRole('button', { name: 'Confirm' }))

    expect(await screen.findByText('Charge type is used by 3 charges and cannot be deleted.')).toBeInTheDocument()
  })
})
