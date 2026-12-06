import { beforeEach, describe, expect, it, vi } from 'vitest'
import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { feeStructuresApi, schoolsApi, studentsApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import { FeeStructuresPage } from './FeeStructuresPage'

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
