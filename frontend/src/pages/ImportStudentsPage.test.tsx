import { beforeEach, describe, expect, it, vi } from 'vitest'
import { act, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { schoolsApi, studentsApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import { ImportStudentsPage } from './ImportStudentsPage'
import { anImportResult } from '@/test/fixtures'

vi.mock('@/api')
// The client-side preview is irrelevant to most tests: parsing fails fast unless a test sets the sheet's rows.
const xlsxState = vi.hoisted(() => ({ rows: null as unknown[] | null }))
vi.mock('xlsx', () => ({
  read: () => {
    if (!xlsxState.rows) throw new Error('not parsed in tests')
    return { SheetNames: ['Sheet1'], Sheets: { Sheet1: {} } }
  },
  utils: { sheet_to_json: () => xlsxState.rows },
}))

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

const file = new File(['fake'], 'students.xlsx', { type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' })
// jsdom's File has no arrayBuffer(); the preview reads the file through it.
if (!file.arrayBuffer) Object.assign(file, { arrayBuffer: async () => new ArrayBuffer(0) })

async function setup() {
  authState.current = makeAuth(makeUser('Admin'))
  renderWithProviders(<ImportStudentsPage />, { route: '/students/import' })
  const user = userEvent.setup()
  await user.upload(screen.getByLabelText('Excel file (.xlsx/.xls)'), file)
  return user
}

describe('ImportStudentsPage two-step import', () => {
  beforeEach(() => {
    xlsxState.rows = null
    vi.mocked(schoolsApi.list).mockResolvedValue([])
  })

  it('runs a dry run first and only enables Confirm when no row fails', async () => {
    vi.mocked(studentsApi.import)
      .mockResolvedValueOnce(anImportResult({ importedCount: 12, failedCount: 0, errors: [], dryRun: true }))
      .mockResolvedValueOnce(anImportResult({ importedCount: 12, failedCount: 0, errors: [] }))
    const user = await setup()

    const confirm = screen.getByRole('button', { name: 'Confirm import' })
    expect(confirm).toBeDisabled()

    await user.click(screen.getByRole('button', { name: 'Check file' }))
    expect(await screen.findByText('Check result — nothing has been saved yet')).toBeInTheDocument()
    expect(screen.getByText('Ready to import: 12')).toBeInTheDocument()
    expect(vi.mocked(studentsApi.import).mock.calls[0]).toEqual([file, undefined, { dryRun: true }])
    expect(confirm).toBeEnabled()

    await user.click(confirm)
    expect(await screen.findByText('Imported 12 students successfully.')).toBeInTheDocument()
    expect(vi.mocked(studentsApi.import).mock.calls[1]).toEqual([file, undefined])
  })

  it('keeps Confirm disabled and lists errors when the dry run has failures', async () => {
    vi.mocked(studentsApi.import).mockResolvedValueOnce({
      importedCount: 10,
      failedCount: 2,
      errors: ['Row 3: Class "Class 9" not found.', 'Row 7: Admission No is required.'],
      dryRun: true,
    })
    const user = await setup()

    await user.click(screen.getByRole('button', { name: 'Check file' }))
    expect(await screen.findByText('Rows with errors: 2')).toBeInTheDocument()
    expect(screen.getByText('Row 3: Class "Class 9" not found.')).toBeInTheDocument()
    expect(screen.getByText('Row 7: Admission No is required.')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Confirm import' })).toBeDisabled()
    expect(studentsApi.import).toHaveBeenCalledTimes(1)
  })

  it('keeps Confirm disabled when the file has no students (e.g. missing headers)', async () => {
    vi.mocked(studentsApi.import).mockResolvedValueOnce(anImportResult({ importedCount: 0, failedCount: 0, errors: ['No worksheet with required student headers was found.'], dryRun: true }))
    const user = await setup()

    await user.click(screen.getByRole('button', { name: 'Check file' }))
    expect(await screen.findByText('No worksheet with required student headers was found.')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Confirm import' })).toBeDisabled()
  })

  it('says nothing was imported (never "successfully") when the real import saves nothing', async () => {
    vi.mocked(studentsApi.import)
      .mockResolvedValueOnce(anImportResult({ importedCount: 5, failedCount: 0, errors: [], dryRun: true }))
      .mockResolvedValueOnce(anImportResult({ importedCount: 0, failedCount: 1, errors: ['Row 4: Admission No 12 already exists.'] }))
    const user = await setup()

    await user.click(screen.getByRole('button', { name: 'Check file' }))
    await user.click(await screen.findByRole('button', { name: 'Confirm import' }))

    expect(await screen.findByText('No students were imported.')).toBeInTheDocument()
    expect(screen.getByText('Row 4: Admission No 12 already exists.')).toBeInTheDocument()
    expect(screen.queryByText(/successfully/i)).not.toBeInTheDocument()
  })

  it('shows request errors from the server', async () => {
    vi.mocked(studentsApi.import).mockRejectedValueOnce({ problem: { title: 'Bad Request', status: 400, detail: 'The uploaded file could not be read.' } })
    const user = await setup()

    await user.click(screen.getByRole('button', { name: 'Check file' }))
    expect(await screen.findByText('The uploaded file could not be read.')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Confirm import' })).toBeDisabled()
  })

  it('discards the dry-run result when a different file is chosen', async () => {
    vi.mocked(studentsApi.import).mockResolvedValueOnce(anImportResult({ importedCount: 3, failedCount: 0, errors: [], dryRun: true }))
    const user = await setup()
    await user.click(screen.getByRole('button', { name: 'Check file' }))
    expect(await screen.findByRole('button', { name: 'Confirm import' })).toBeEnabled()

    await user.upload(screen.getByLabelText('Excel file (.xlsx/.xls)'), new File(['other'], 'other.xlsx'))
    expect(screen.queryByText('Check result — nothing has been saved yet')).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Confirm import' })).toBeDisabled()
  })
})

describe('ImportStudentsPage file handling', () => {
  beforeEach(() => {
    xlsxState.rows = null
    vi.mocked(schoolsApi.list).mockResolvedValue([])
  })

  it('does not crash on a sheet with no data rows (e.g. headers only)', async () => {
    xlsxState.rows = []
    await setup()
    // Give the async preview parse a chance to finish.
    await act(() => new Promise((resolve) => setTimeout(resolve, 0)))
    expect(screen.getByRole('button', { name: 'Check file' })).toBeEnabled()
    expect(screen.queryByText(/Preview/)).not.toBeInTheDocument()
  })

  it('shows a preview of the first rows', async () => {
    xlsxState.rows = [{ 'Admission No': 1, Name: 'Aarav' }]
    await setup()
    expect(await screen.findByText('Preview (first 1 rows)')).toBeInTheDocument()
    expect(screen.getByText('Aarav')).toBeInTheDocument()
  })

  it('Reset clears the chosen file, so the same file can be chosen again', async () => {
    const user = await setup()
    const input = screen.getByLabelText<HTMLInputElement>('Excel file (.xlsx/.xls)')
    expect(input.files).toHaveLength(1)

    await user.click(screen.getByRole('button', { name: 'Reset' }))

    const fresh = screen.getByLabelText<HTMLInputElement>('Excel file (.xlsx/.xls)')
    expect(fresh.files ?? []).toHaveLength(0)
    expect(screen.getByRole('button', { name: 'Check file' })).toBeDisabled()

    await user.upload(fresh, file)
    expect(screen.getByRole('button', { name: 'Check file' })).toBeEnabled()
  })
})

describe('ImportStudentsPage cache refresh', () => {
  it('a successful import refreshes the student list and the dashboards', async () => {
    xlsxState.rows = null
    vi.mocked(schoolsApi.list).mockResolvedValue([])
    vi.mocked(studentsApi.import)
      .mockResolvedValueOnce(anImportResult({ importedCount: 2, failedCount: 0, errors: [], dryRun: true }))
      .mockResolvedValueOnce(anImportResult({ importedCount: 2, failedCount: 0, errors: [] }))
    authState.current = makeAuth(makeUser('Admin'))
    const { queryClient } = renderWithProviders(<ImportStudentsPage />, { route: '/students/import' })
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const user = userEvent.setup()
    await user.upload(screen.getByLabelText('Excel file (.xlsx/.xls)'), file)

    await user.click(screen.getByRole('button', { name: 'Check file' }))
    await user.click(await screen.findByRole('button', { name: 'Confirm import' }))

    expect(await screen.findByText('Imported 2 students successfully.')).toBeInTheDocument()
    expect(invalidate).toHaveBeenCalledWith({ queryKey: ['students'] })
    expect(invalidate).toHaveBeenCalledWith({ queryKey: ['dashboard'] })
  })
})
