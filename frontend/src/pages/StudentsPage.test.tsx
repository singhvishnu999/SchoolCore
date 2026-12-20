import { beforeEach, describe, expect, it, vi } from 'vitest'
import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { feeStructuresApi, schoolsApi, studentsApi, transportFeesApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import type { Role } from '@/types'
import { STUDENTS_PAGE_SIZE, StudentsPage } from './StudentsPage'
import { aSchool } from '@/test/fixtures'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

function student(n: number) {
  return { id: `s${n}`, schoolId: 'school-1', admissionNo: n, name: `Student ${n}`, classId: 'c1', className: 'Class 1', transportOpted: false, status: 'Active' }
}

/** 60 students => 3 pages of 25. */
function pageResult(page: number, total = 60) {
  const start = (page - 1) * STUDENTS_PAGE_SIZE
  const count = Math.max(0, Math.min(STUDENTS_PAGE_SIZE, total - start))
  return { items: Array.from({ length: count }, (_, i) => student(start + i + 1)), total, page, pageSize: STUDENTS_PAGE_SIZE } as never
}

function renderPage(role: Role) {
  authState.current = makeAuth(makeUser(role))
  return renderWithProviders(<StudentsPage />, { route: '/students' })
}

const lastParams = () => vi.mocked(studentsApi.listPaged).mock.calls.at(-1)?.[0]

describe('StudentsPage server paging', () => {
  beforeEach(() => {
    vi.mocked(studentsApi.listPaged).mockImplementation(async (params) => pageResult(params.page))
    vi.mocked(studentsApi.classes).mockResolvedValue([
      { id: 'c1', schoolId: 'school-1', name: 'Class 1', sortOrder: 1 },
      { id: 'c2', schoolId: 'school-2', name: 'Class 2', sortOrder: 2 },
    ])
    vi.mocked(schoolsApi.list).mockResolvedValue([
      aSchool({ id: 'school-1', name: 'Green Valley Academy' }),
      aSchool({ id: 'school-2', name: 'Rohtas Public School' }),
    ])
    vi.mocked(transportFeesApi.list).mockResolvedValue([])
    vi.mocked(feeStructuresApi.list).mockResolvedValue([])
  })

  it('requests page 1 with the page size and no schoolId for Admin', async () => {
    renderPage('Admin')
    expect(await screen.findByText('Student 1')).toBeInTheDocument()
    expect(lastParams()).toEqual({ search: undefined, classId: undefined, status: undefined, schoolId: undefined, page: 1, pageSize: STUDENTS_PAGE_SIZE })
    expect(screen.getByText('Page 1 of 3')).toBeInTheDocument()
    expect(studentsApi.list).not.toHaveBeenCalled()
  })

  it('links each name to the student profile and "View ledger" to its Fees tab', async () => {
    renderPage('Staff')
    expect(await screen.findByRole('link', { name: 'Student 1' })).toHaveAttribute('href', '/students/s1')
    expect(screen.getAllByRole('link', { name: /View ledger/ })[0]).toHaveAttribute('href', '/students/s1?tab=fees')
  })

  it('refuses a date of birth in the future before calling the API', async () => {
    renderPage('Admin')
    const user = userEvent.setup()
    await screen.findByText('Student 1')
    await user.click(screen.getByRole('button', { name: '+ Add Student' }))
    const dob = screen.getByText('Date of Birth').nextElementSibling as HTMLInputElement
    expect(dob).toHaveAttribute('type', 'date')
    await user.type(dob, '2999-01-01')
    const admissionNo = screen.getByText('Admission Number').nextElementSibling as HTMLInputElement
    await user.clear(admissionNo)
    await user.type(admissionNo, '5')
    await user.type(screen.getByText('Student Name').nextElementSibling as HTMLInputElement, 'Future Kid')
    await user.selectOptions(screen.getByText('Class', { selector: 'label' }).nextElementSibling as HTMLSelectElement, 'c1')
    await user.click(screen.getByRole('button', { name: 'Create Student' }))

    expect(await screen.findByText('Date of birth cannot be in the future.')).toBeInTheDocument()
    expect(studentsApi.create).not.toHaveBeenCalled()
  })

  it('pages with Next / Previous', async () => {
    renderPage('Admin')
    const user = userEvent.setup()
    await screen.findByText('Student 1')

    await user.click(screen.getByRole('button', { name: 'Next' }))
    expect(await screen.findByText('Student 26')).toBeInTheDocument()
    expect(screen.getByText('Page 2 of 3')).toBeInTheDocument()
    expect(lastParams()?.page).toBe(2)

    await user.click(screen.getByRole('button', { name: 'Previous' }))
    expect(await screen.findByText('Student 1')).toBeInTheDocument()
  })

  it('passes class and status filters and resets to page 1', async () => {
    renderPage('Admin')
    const user = userEvent.setup()
    await screen.findByText('Student 1')
    await user.click(screen.getByRole('button', { name: 'Next' }))
    await screen.findByText('Page 2 of 3')

    await user.selectOptions(screen.getByLabelText('Filter by class'), 'c1')
    await waitFor(() => expect(lastParams()).toMatchObject({ classId: 'c1', page: 1 }))

    await user.selectOptions(screen.getByLabelText('Filter by status'), 'Left')
    await waitFor(() => expect(lastParams()).toMatchObject({ classId: 'c1', status: 'Left', page: 1 }))
    // No request was made for page 2 with the new filters.
    expect(vi.mocked(studentsApi.listPaged).mock.calls.some(([p]) => p.classId === 'c1' && p.page === 2)).toBe(false)
  })

  it('debounces the search box', async () => {
    renderPage('Admin')
    const user = userEvent.setup()
    await screen.findByText('Student 1')
    const callsBefore = vi.mocked(studentsApi.listPaged).mock.calls.length

    await user.type(screen.getByLabelText('Search students'), 'Aarav')

    await waitFor(() => expect(lastParams()).toMatchObject({ search: 'Aarav', page: 1 }))
    const searches = vi.mocked(studentsApi.listPaged).mock.calls.slice(callsBefore).map(([p]) => p.search)
    expect(searches).toEqual(['Aarav'])
  })

  it('sends schoolId for SuperAdmin when a school is picked (server-side filter, no client filtering)', async () => {
    // The server already filtered: whatever it returns is shown as-is.
    vi.mocked(studentsApi.listPaged).mockImplementation(async (params) =>
      (params.schoolId === 'school-2'
        ? { items: [{ ...student(900), schoolId: 'school-2', name: 'Other School Kid' }], total: 1, page: 1, pageSize: STUDENTS_PAGE_SIZE }
        : pageResult(params.page)) as never,
    )
    renderPage('SuperAdmin')
    const user = userEvent.setup()
    await screen.findByText('Student 1')
    expect(lastParams()?.schoolId).toBeUndefined()

    await user.selectOptions(screen.getByLabelText('Filter by school'), 'school-2')
    expect(await screen.findByText('Other School Kid')).toBeInTheDocument()
    expect(lastParams()).toMatchObject({ schoolId: 'school-2', page: 1 })
    expect(screen.getByText('Page 1 of 1')).toBeInTheDocument()
  })

  it('shows the 409 message when deleting a student with payments', async () => {
    vi.mocked(studentsApi.delete).mockRejectedValue({ problem: { detail: { message: 'Student has payments and cannot be deleted.' } } })
    renderPage('Admin')
    const user = userEvent.setup()
    await screen.findByText('Student 1')

    await user.click(screen.getAllByRole('button', { name: 'Delete' })[0])
    await user.click(screen.getByRole('button', { name: 'Confirm' }))

    expect(await screen.findByText('Student has payments and cannot be deleted.')).toBeInTheDocument()
    expect(screen.queryByText('Student deleted successfully.')).not.toBeInTheDocument()
  })
})

describe('StudentsPage cache refresh', () => {
  beforeEach(() => {
    vi.mocked(studentsApi.listPaged).mockImplementation(async (params) => pageResult(params.page, 1))
    vi.mocked(studentsApi.classes).mockResolvedValue([])
    vi.mocked(transportFeesApi.list).mockResolvedValue([])
    vi.mocked(feeStructuresApi.list).mockResolvedValue([])
    vi.mocked(studentsApi.delete).mockResolvedValue({ message: 'Student deleted successfully.' })
  })

  it('deleting a student also refreshes the dashboards (counts and totals)', async () => {
    const { queryClient } = renderPage('Admin')
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const user = userEvent.setup()
    await screen.findByText('Student 1')

    await user.click(screen.getByRole('button', { name: 'Delete' }))
    await user.click(screen.getByRole('button', { name: 'Confirm' }))

    await waitFor(() => expect(invalidate).toHaveBeenCalledWith({ queryKey: ['dashboard'] }))
    expect(invalidate).toHaveBeenCalledWith({ queryKey: ['students'] })
  })
})
