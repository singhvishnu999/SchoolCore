import { beforeEach, describe, expect, it, vi } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { schoolsApi, studentsApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import { SchoolsPage } from './SchoolsPage'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

const school = { id: 'school-1', name: 'Green Valley Academy', academicYearStartMonth: 4, currentAcademicYear: '2026-27', status: 'Active' }
const otherSchool = { id: 'school-2', name: 'Hill Top School', directorName: 'Mr. Other', academicYearStartMonth: 4, currentAcademicYear: '2026-27', status: 'Active' }

function rowOf(name: string) {
  return screen.getAllByText(name).map((el) => el.closest('tr')).find(Boolean) as HTMLTableRowElement
}

describe('SchoolsPage', () => {
  beforeEach(() => {
    vi.mocked(schoolsApi.list).mockResolvedValue([school])
    vi.mocked(studentsApi.classes).mockResolvedValue([])
    vi.mocked(schoolsApi.update).mockResolvedValue({ ...school, name: 'Green Valley Senior School' })
  })

  it('refreshes the auth user after a school is updated so the sidebar name changes', async () => {
    authState.current = makeAuth(makeUser('Admin'))
    renderWithProviders(<SchoolsPage />, { route: '/schools' })
    const user = userEvent.setup()

    await screen.findAllByText('Green Valley Academy')
    await user.click(within(rowOf('Green Valley Academy')).getByRole('button', { name: 'Edit' }))
    const nameInput = screen.getByPlaceholderText('e.g. Rohtas Public School')
    await user.clear(nameInput)
    await user.type(nameInput, 'Green Valley Senior School')
    await user.click(screen.getByRole('button', { name: 'Update School' }))

    expect(await screen.findByText('School updated successfully.')).toBeInTheDocument()
    expect(vi.mocked(schoolsApi.update).mock.calls[0][0]).toBe('school-1')
    expect(authState.current.refreshUser).toHaveBeenCalledTimes(1)
  })

  it('does not refresh the user when the update fails, and shows the error', async () => {
    vi.mocked(schoolsApi.update).mockRejectedValue({ problem: { title: 'One or more validation errors occurred.' }, validation: { Name: ['Name is too short.'] } })
    authState.current = makeAuth(makeUser('Admin'))
    renderWithProviders(<SchoolsPage />, { route: '/schools' })
    const user = userEvent.setup()

    await screen.findAllByText('Green Valley Academy')
    await user.click(within(rowOf('Green Valley Academy')).getByRole('button', { name: 'Edit' }))
    await user.click(screen.getByRole('button', { name: 'Update School' }))

    expect(await screen.findByText('Name is too short.')).toBeInTheDocument()
    expect(authState.current.refreshUser).not.toHaveBeenCalled()
  })

  it('shows the 409 message when deleting a school with payments', async () => {
    vi.mocked(schoolsApi.delete).mockRejectedValue({ problem: { detail: { message: 'School has payments and cannot be deleted.' } } })
    authState.current = makeAuth(makeUser('SuperAdmin'))
    renderWithProviders(<SchoolsPage />, { route: '/schools' })
    const user = userEvent.setup()

    await screen.findAllByText('Green Valley Academy')
    await user.click(within(rowOf('Green Valley Academy')).getByRole('button', { name: 'Delete' }))
    await user.click(screen.getByRole('button', { name: 'Confirm' }))

    expect(await screen.findByText('School has payments and cannot be deleted.')).toBeInTheDocument()
  })

  describe('multi-school isolation', () => {
    beforeEach(() => {
      // Even if the API returned another school, an Admin must never see it.
      vi.mocked(schoolsApi.list).mockResolvedValue([school, otherSchool])
      vi.mocked(studentsApi.classes).mockResolvedValue([
        { id: 'c1', schoolId: 'school-1', name: 'Class 1', sortOrder: 1 },
        { id: 'c2', schoolId: 'school-2', name: 'Other School Class', sortOrder: 1 },
      ])
      vi.mocked(studentsApi.createClass).mockResolvedValue({})
    })

    it('Admin gets "My School": only their own school, no add / delete / school picker', async () => {
      authState.current = makeAuth(makeUser('Admin'))
      renderWithProviders(<SchoolsPage />, { route: '/schools' })

      expect(await screen.findByText('My School')).toBeInTheDocument()
      await screen.findAllByText('Green Valley Academy')
      expect(screen.queryByText('Hill Top School')).not.toBeInTheDocument()
      expect(screen.queryByText('Mr. Other')).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: 'Add School' })).not.toBeInTheDocument()
      expect(within(rowOf('Green Valley Academy')).queryByRole('button', { name: 'Delete' })).not.toBeInTheDocument()
      expect(within(rowOf('Green Valley Academy')).getByRole('button', { name: 'Edit' })).toBeInTheDocument()
      expect(screen.queryByText('No access')).not.toBeInTheDocument()
      // Classes: own school's only, and no school picker.
      expect(screen.queryByLabelText('School')).not.toBeInTheDocument()
      expect(await screen.findByText('Class 1')).toBeInTheDocument()
      expect(screen.queryByText('Other School Class')).not.toBeInTheDocument()
    })

    it("Admin edits their own school; the status is read-only and sent unchanged", async () => {
      authState.current = makeAuth(makeUser('Admin'))
      renderWithProviders(<SchoolsPage />, { route: '/schools' })
      const user = userEvent.setup()

      await screen.findAllByText('Green Valley Academy')
      await user.click(within(rowOf('Green Valley Academy')).getByRole('button', { name: 'Edit' }))
      expect(screen.queryByRole('option', { name: 'Suspended' })).not.toBeInTheDocument()
      await user.click(screen.getByRole('button', { name: 'Update School' }))

      await screen.findByText('School updated successfully.')
      expect(vi.mocked(schoolsApi.update).mock.calls[0][0]).toBe('school-1')
      expect(vi.mocked(schoolsApi.update).mock.calls[0][1]).toMatchObject({ status: 'Active' })
    })

    it('Admin adds a class to their own school without sending a schoolId', async () => {
      authState.current = makeAuth(makeUser('Admin'))
      renderWithProviders(<SchoolsPage />, { route: '/schools' })
      const user = userEvent.setup()

      await screen.findByText('Class 1')
      await user.type(screen.getByPlaceholderText('e.g. Class 1'), 'Class 2')
      await user.click(screen.getByRole('button', { name: 'Add Class' }))

      expect(await screen.findByText('Class added successfully.')).toBeInTheDocument()
      expect(vi.mocked(studentsApi.createClass).mock.calls[0][0]).toEqual({ name: 'Class 2', sortOrder: 1, schoolId: undefined })
    })

    it('Staff has no access and fires no requests', () => {
      authState.current = makeAuth(makeUser('Staff'))
      renderWithProviders(<SchoolsPage />, { route: '/schools' })
      expect(screen.getByText('Restricted')).toBeInTheDocument()
      expect(schoolsApi.list).not.toHaveBeenCalled()
      expect(studentsApi.classes).not.toHaveBeenCalled()
    })

    it('SuperAdmin sees every school, can add schools and picks the school for classes', async () => {
      authState.current = makeAuth(makeUser('SuperAdmin'))
      renderWithProviders(<SchoolsPage />, { route: '/schools' })
      const user = userEvent.setup()

      expect(await screen.findByText('Schools')).toBeInTheDocument()
      await screen.findAllByText('Hill Top School')
      expect(screen.getByRole('button', { name: 'Add School' })).toBeInTheDocument()
      expect(screen.getAllByRole('button', { name: 'Delete' })).toHaveLength(2)

      await user.selectOptions(screen.getByLabelText('School'), 'school-2')
      expect(await screen.findByText('Other School Class')).toBeInTheDocument()
      await user.type(screen.getByPlaceholderText('e.g. Class 1'), 'Class 9')
      await user.click(screen.getByRole('button', { name: 'Add Class' }))
      await screen.findByText('Class added successfully.')
      expect(vi.mocked(studentsApi.createClass).mock.calls[0][0]).toMatchObject({ schoolId: 'school-2' })
    })
  })
})
