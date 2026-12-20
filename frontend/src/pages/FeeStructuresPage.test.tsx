import { beforeEach, describe, expect, it, vi } from 'vitest'
import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { feeStructuresApi, schoolsApi, studentsApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import { FeeStructuresPage } from './FeeStructuresPage'
import { aFeeStructure } from '@/test/fixtures'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

describe('FeeStructuresPage errors', () => {
  beforeEach(() => {
    authState.current = makeAuth(makeUser('Admin'))
    vi.mocked(studentsApi.classes).mockResolvedValue([{ id: 'c1', schoolId: 'school-1', name: 'Class 1', sortOrder: 1 }])
    vi.mocked(schoolsApi.list).mockResolvedValue([])
    vi.mocked(feeStructuresApi.list).mockResolvedValue([])
  })

  it('shows the normalized validation message from the server on create', async () => {
    vi.mocked(feeStructuresApi.create).mockRejectedValue({
      problem: { title: 'One or more validation errors occurred.', status: 400 },
      validation: { ClassId: ['A fee structure already exists for this class.'] },
    })
    renderWithProviders(<FeeStructuresPage />, { route: '/fee-structures' })
    const user = userEvent.setup()
    await screen.findByText('No fee structures')

    await user.selectOptions(screen.getAllByRole('combobox')[0], 'c1')
    const fee = screen.getAllByRole('spinbutton')[0]
    await user.clear(fee)
    await user.type(fee, '1200')
    await user.click(screen.getByRole('button', { name: 'Save Fee Structure' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('A fee structure already exists for this class.')
  })
})

describe('FeeStructuresPage delete', () => {
  beforeEach(() => {
    authState.current = makeAuth(makeUser('Admin'))
    vi.mocked(studentsApi.classes).mockResolvedValue([{ id: 'c1', schoolId: 'school-1', name: 'Class 1', sortOrder: 1 }])
    vi.mocked(feeStructuresApi.list).mockResolvedValue([aFeeStructure({ id: 'fs-1', schoolId: 'school-1', classId: 'c1', className: 'Class 1', monthlyTuitionFee: 1200 })])
    vi.mocked(feeStructuresApi.delete).mockResolvedValue(undefined)
  })

  it('asks for confirmation and does nothing when cancelled', async () => {
    renderWithProviders(<FeeStructuresPage />, { route: '/fee-structures' })
    const user = userEvent.setup()

    await user.click(await screen.findByRole('button', { name: 'Delete' }))
    expect(screen.getByText(/Delete the fee structure for Class 1\?/)).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Cancel' }))
    expect(feeStructuresApi.delete).not.toHaveBeenCalled()

    await user.click(screen.getByRole('button', { name: 'Delete' }))
    await user.click(screen.getByRole('button', { name: 'Confirm' }))
    await waitFor(() => expect(feeStructuresApi.delete).toHaveBeenCalledTimes(1))
    expect(vi.mocked(feeStructuresApi.delete).mock.calls[0][0]).toBe('fs-1')
  })
})
