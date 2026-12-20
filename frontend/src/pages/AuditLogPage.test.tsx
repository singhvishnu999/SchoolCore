import { beforeEach, describe, expect, it, vi } from 'vitest'
import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { auditLogApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import type { AuditLogEntry, PagedResult } from '@/types'
import { AUDIT_PAGE_SIZE, AuditLogPage } from './AuditLogPage'
import { anAuditEntry } from '@/test/fixtures'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

function entry(n: number, tableName = 'Payments'): AuditLogEntry {
  return anAuditEntry({ id: `a${n}`, schoolId: 'school-1', tableName, recordId: `r${n}`, field: `field-${n}`, changedBy: 'admin', changedAt: '2026-12-01T10:00:00Z' })
}

/** 120 entries => 3 pages of 50. */
function pageOf(page: number, total = 120, table?: string): PagedResult<AuditLogEntry> {
  const start = (page - 1) * AUDIT_PAGE_SIZE
  const count = Math.max(0, Math.min(AUDIT_PAGE_SIZE, total - start))
  return { items: Array.from({ length: count }, (_, i) => entry(start + i + 1, table)), total, page, pageSize: AUDIT_PAGE_SIZE }
}

describe('AuditLogPage', () => {
  beforeEach(() => {
    authState.current = makeAuth(makeUser('Admin'))
    vi.mocked(auditLogApi.list).mockImplementation(async (params) => pageOf(params.page, params.table ? 3 : 120, params.table))
  })

  it('requests the first page and shows "Page 1 of 3"', async () => {
    renderWithProviders(<AuditLogPage />, { route: '/audit-log' })
    expect(await screen.findByText('field-1')).toBeInTheDocument()
    expect(screen.getByText('Page 1 of 3')).toBeInTheDocument()
    expect(screen.getByText('120 records')).toBeInTheDocument()
    expect(auditLogApi.list).toHaveBeenCalledWith({ page: 1, pageSize: AUDIT_PAGE_SIZE, table: undefined })
    expect(screen.getByRole('button', { name: 'Previous' })).toBeDisabled()
  })

  it('moves between pages with Next / Previous', async () => {
    renderWithProviders(<AuditLogPage />, { route: '/audit-log' })
    const user = userEvent.setup()
    await screen.findByText('field-1')

    await user.click(screen.getByRole('button', { name: 'Next' }))
    expect(await screen.findByText('field-51')).toBeInTheDocument()
    expect(screen.getByText('Page 2 of 3')).toBeInTheDocument()
    expect(auditLogApi.list).toHaveBeenLastCalledWith({ page: 2, pageSize: AUDIT_PAGE_SIZE, table: undefined })

    await user.click(screen.getByRole('button', { name: 'Next' }))
    expect(await screen.findByText('field-101')).toBeInTheDocument()
    expect(screen.getByText('Page 3 of 3')).toBeInTheDocument()
    await waitFor(() => expect(screen.getByRole('button', { name: 'Next' })).toBeDisabled())

    await user.click(screen.getByRole('button', { name: 'Previous' }))
    expect(await screen.findByText('field-51')).toBeInTheDocument()
  })

  it('filters by table and returns to page 1', async () => {
    renderWithProviders(<AuditLogPage />, { route: '/audit-log' })
    const user = userEvent.setup()
    await screen.findByText('field-1')
    await user.click(screen.getByRole('button', { name: 'Next' }))
    await screen.findByText('Page 2 of 3')

    await user.type(screen.getByLabelText('Table'), 'Students')

    await waitFor(() => expect(auditLogApi.list).toHaveBeenLastCalledWith({ page: 1, pageSize: AUDIT_PAGE_SIZE, table: 'Students' }))
    expect(await screen.findByText('Page 1 of 1')).toBeInTheDocument()
    // Debounced: no request per keystroke.
    expect(vi.mocked(auditLogApi.list).mock.calls.filter(([p]) => p.table && p.table !== 'Students')).toHaveLength(0)
  })

  it('shows an empty state when nothing is logged', async () => {
    vi.mocked(auditLogApi.list).mockResolvedValue({ items: [], total: 0, page: 1, pageSize: AUDIT_PAGE_SIZE })
    renderWithProviders(<AuditLogPage />, { route: '/audit-log' })
    expect(await screen.findByText('No corrections logged yet')).toBeInTheDocument()
  })

  it('suggests the table name as the API stores it (the filter is an exact, case-sensitive match)', async () => {
    renderWithProviders(<AuditLogPage />, { route: '/audit-log' })
    expect(await screen.findByLabelText('Table')).toHaveAttribute('placeholder', 'e.g. payments (optional)')
  })
})
