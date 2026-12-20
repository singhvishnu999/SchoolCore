import { beforeEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { reportsApi, schoolsApi, studentsApi } from '@/api'
import { exportReportToExcel } from '@/lib/reportExcel'
import { todayIST } from '@/lib/utils'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import { aClass, aSchool } from '@/test/fixtures'
import { aClassDuesReport, aCollectionSummaryReport, aConcessionReport, aDailyCollectionReport, aDefaulterReport } from '@/test/reportFixtures'
import { ReportsPage } from './ReportsPage'

vi.mock('@/api')
vi.mock('@/lib/reportExcel', () => ({ exportReportToExcel: vi.fn().mockResolvedValue(undefined) }))

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

const tabs = () => screen.getAllByRole('tab').map((tab) => tab.textContent)

describe('ReportsPage', () => {
  beforeEach(() => {
    authState.current = makeAuth(makeUser('Admin'))
    vi.mocked(reportsApi.dailyCollection).mockResolvedValue(aDailyCollectionReport())
    vi.mocked(reportsApi.collectionSummary).mockResolvedValue(aCollectionSummaryReport())
    vi.mocked(reportsApi.classDues).mockResolvedValue(aClassDuesReport())
    vi.mocked(reportsApi.defaulters).mockResolvedValue(aDefaulterReport())
    vi.mocked(reportsApi.concessions).mockResolvedValue(aConcessionReport())
    vi.mocked(studentsApi.classes).mockResolvedValue([
      aClass({ id: 'cls-nur', name: 'Nursery', schoolId: 'school-1', sortOrder: 1 }),
      aClass({ id: 'cls-other', name: 'Other School Class', schoolId: 'school-2', sortOrder: 1 }),
    ])
    vi.mocked(schoolsApi.list).mockResolvedValue([aSchool(), aSchool({ id: 'school-2', name: 'Hill View School', currentAcademicYear: '2025-26' })])
  })

  it('gives Staff only the daily collection and the defaulter list', async () => {
    authState.current = makeAuth(makeUser('Staff'))
    renderWithProviders(<ReportsPage />, { route: '/reports' })
    expect(tabs()).toEqual(['Daily Collection', 'Defaulter List'])
    expect(await screen.findByText('GVA-00001')).toBeInTheDocument()
  })

  it('gives an Admin every report', () => {
    renderWithProviders(<ReportsPage />, { route: '/reports' })
    expect(tabs()).toEqual(['Daily Collection', 'Collection Summary', 'Class-wise Dues', 'Defaulter List', 'Concessions'])
  })

  it("shows today's collection with the school header, voided receipts struck and the totals", async () => {
    renderWithProviders(<ReportsPage />, { route: '/reports' })
    expect(await screen.findByText('GVA-00001')).toBeInTheDocument()
    expect(reportsApi.dailyCollection).toHaveBeenCalledWith({ schoolId: undefined, from: todayIST(), to: todayIST() })
    expect(screen.getByText('Green Valley Academy')).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Daily Collection' })).toBeInTheDocument()

    const receipts = screen.getByRole('region', { name: 'Receipts' })
    expect(within(receipts).getByText('GVA-00002').closest('tr')).toHaveAttribute('data-struck', 'true')
    expect(within(receipts).getByText('Total (2 receipts, 1 voided excluded)')).toBeInTheDocument()
    expect(within(receipts).getByText('₹3,500.50')).toBeInTheDocument()
    expect(screen.getByRole('region', { name: 'By payment mode' })).toHaveTextContent('UPI')
  })

  it('reloads for a new date range', async () => {
    renderWithProviders(<ReportsPage />, { route: '/reports' })
    await screen.findByText('GVA-00001')
    fireEvent.change(screen.getByLabelText('From'), { target: { value: '2026-12-01' } })
    await waitFor(() => expect(reportsApi.dailyCollection).toHaveBeenLastCalledWith({ schoolId: undefined, from: '2026-12-01', to: todayIST() }))
  })

  it('exports the shown report to Excel and prints it', async () => {
    const print = vi.spyOn(window, 'print').mockImplementation(() => {})
    renderWithProviders(<ReportsPage />, { route: '/reports' })
    await screen.findByText('GVA-00001')
    const user = userEvent.setup()

    await user.click(screen.getByRole('button', { name: 'Export Excel' }))
    expect(exportReportToExcel).toHaveBeenCalledWith(expect.objectContaining({ schoolName: 'Green Valley Academy', reportName: 'Daily Collection', fileName: 'daily-collection_2026-12-20' }))

    await user.click(screen.getByRole('button', { name: 'Print / PDF' }))
    expect(print).toHaveBeenCalled()
    print.mockRestore()
  })

  it('makes a SuperAdmin choose a school and sends its id', async () => {
    authState.current = makeAuth(makeUser('SuperAdmin'))
    renderWithProviders(<ReportsPage />, { route: '/reports?type=summary', path: '/reports' })
    expect(screen.getByText('Choose a school')).toBeInTheDocument()
    expect(reportsApi.collectionSummary).not.toHaveBeenCalled()

    const user = userEvent.setup()
    await screen.findByRole('option', { name: 'Hill View School' })
    await user.selectOptions(screen.getByLabelText('School'), 'school-2')
    expect(await screen.findByRole('heading', { name: 'Collection Summary' })).toBeInTheDocument()
    // The academic year defaults to the chosen school's current year.
    expect(reportsApi.collectionSummary).toHaveBeenLastCalledWith({ schoolId: 'school-2', academicYear: '2025-26' })
  })

  it('drills from a class into its students with dues', async () => {
    renderWithProviders(<ReportsPage />, { route: '/reports?type=class-dues&asOf=2026-11-30', path: '/reports' })
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: 'View students →' }))

    expect(await screen.findByText('Rakesh Sharma')).toBeInTheDocument()
    expect(reportsApi.defaulters).toHaveBeenLastCalledWith({ schoolId: undefined, asOf: '2026-12-20', classId: 'cls-nur' })
    expect(screen.getByRole('tab', { name: 'Defaulter List' })).toHaveAttribute('aria-selected', 'true')
    // Only the user's own school's classes are offered.
    expect(within(screen.getByLabelText('Class')).queryByText('Other School Class')).toBeNull()
    expect(screen.getByLabelText('Class')).toHaveValue('cls-nur')
  })

  it('shows the API error instead of a report', async () => {
    vi.mocked(reportsApi.concessions).mockRejectedValue(new Error('Choose a range of at most 366 days.'))
    renderWithProviders(<ReportsPage />, { route: '/reports?type=concessions', path: '/reports' })
    expect(await screen.findByText('Report unavailable')).toBeInTheDocument()
    expect(screen.getByText('Choose a range of at most 366 days.')).toBeInTheDocument()
  })

  it('rejects an end date before the start date without calling the API', async () => {
    renderWithProviders(<ReportsPage />, { route: '/reports?type=concessions&from=2026-12-10&to=2026-12-01', path: '/reports' })
    expect(await screen.findByRole('alert')).toHaveTextContent('The end date must not be before the start date.')
    expect(reportsApi.concessions).not.toHaveBeenCalled()
  })
})
