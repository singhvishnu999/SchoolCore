import { beforeEach, describe, expect, it, vi } from 'vitest'
import { screen } from '@testing-library/react'
import { feeStructuresApi, studentsApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import type { Role } from '@/types'
import { SetupChecklist } from './SetupChecklist'
import { aFeeStructure } from '@/test/fixtures'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

function renderAs(role: Role) {
  authState.current = makeAuth(makeUser(role))
  return renderWithProviders(<SetupChecklist />)
}

describe('SetupChecklist', () => {
  beforeEach(() => {
    vi.mocked(studentsApi.classes).mockResolvedValue([])
    vi.mocked(feeStructuresApi.list).mockResolvedValue([])
  })

  it('asks an Admin of an empty school to add classes and fees', async () => {
    renderAs('Admin')
    expect(await screen.findByText('Finish setting up your school')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'My School' })).toHaveAttribute('href', '/schools')
    expect(screen.getByRole('link', { name: 'Fee Structures' })).toHaveAttribute('href', '/fee-structures')
  })

  it('counts the classes still without a monthly tuition', async () => {
    vi.mocked(studentsApi.classes).mockResolvedValue([
      { id: 'c1', schoolId: 'school-1', name: 'Nursery', sortOrder: 1 },
      { id: 'c2', schoolId: 'school-1', name: 'LKG', sortOrder: 2 },
    ])
    vi.mocked(feeStructuresApi.list).mockResolvedValue([aFeeStructure({ id: 'f1', schoolId: 'school-1', classId: 'c1', className: 'Nursery', monthlyTuitionFee: 500 })])
    renderAs('Admin')
    expect(await screen.findByText('Set the monthly tuition (1 class has none)')).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'My School' })).not.toBeInTheDocument()
  })

  it('is hidden once classes and fees are set', async () => {
    vi.mocked(studentsApi.classes).mockResolvedValue([{ id: 'c1', schoolId: 'school-1', name: 'Nursery', sortOrder: 1 }])
    vi.mocked(feeStructuresApi.list).mockResolvedValue([aFeeStructure({ id: 'f1', schoolId: 'school-1', classId: 'c1', className: 'Nursery', monthlyTuitionFee: 500 })])
    renderAs('Admin')
    await vi.waitFor(() => expect(feeStructuresApi.list).toHaveBeenCalled())
    await new Promise((resolve) => setTimeout(resolve, 0))
    expect(screen.queryByText('Finish setting up your school')).not.toBeInTheDocument()
  })

  it.each<Role>(['Staff', 'SuperAdmin'])('is not shown to %s and loads nothing', (role) => {
    renderAs(role)
    expect(screen.queryByText('Finish setting up your school')).not.toBeInTheDocument()
    expect(studentsApi.classes).not.toHaveBeenCalled()
  })
})
