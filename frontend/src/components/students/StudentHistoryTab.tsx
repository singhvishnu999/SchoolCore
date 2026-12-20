import { useState } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { auditLogApi } from '@/api'
import { ErrorState, EmptyState, LoadingBlock } from '@/components/common/States'
import { Pagination } from '@/components/common/Pagination'
import { getErrorMessage } from '@/lib/errors'
import { useTenantKey } from '@/lib/tenant'

export const STUDENT_HISTORY_PAGE_SIZE = 20

/** Audit timestamps are UTC ISO strings: shown as date and time in India. */
function formatWhen(value: string): string {
  const d = new Date(value)
  if (Number.isNaN(d.getTime())) return value
  return d.toLocaleString('en-IN', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', timeZone: 'Asia/Kolkata' })
}

/**
 * The student's audit entries (created, field changes, charge regeneration, deleted), newest first. Admin/SuperAdmin only:
 * the caller renders this tab only for them, and the API scopes the entries to the caller's school.
 */
export function StudentHistoryTab({ studentId }: { studentId: string }) {
  const tenantKey = useTenantKey()
  const [page, setPage] = useState(1)
  const params = { page, pageSize: STUDENT_HISTORY_PAGE_SIZE, table: 'students', recordId: studentId }
  const { data, isLoading, isError, error, refetch, isFetching } = useQuery({
    queryKey: ['audit-log', 'student', params, tenantKey],
    queryFn: () => auditLogApi.list(params),
    placeholderData: keepPreviousData,
  })

  if (isLoading) return <LoadingBlock />
  if (isError) return <ErrorState title="History unavailable" hint={getErrorMessage(error, 'Server is unreachable. Please try again.')} onRetry={() => refetch()} />
  if (!data?.items.length) return <EmptyState title="No history yet" hint="Changes to this student will appear here." />

  return (
    <div className="card overflow-x-auto">
      <table className="w-full table-ledger">
        <thead>
          <tr><th>When</th><th>Field</th><th>Old → New</th><th>By</th><th>Reason</th></tr>
        </thead>
        <tbody>
          {data.items.map((entry) => (
            <tr key={entry.id}>
              <td className="whitespace-nowrap">{formatWhen(entry.changedAt)}</td>
              <td>{entry.field ?? '—'}</td>
              <td className="text-xs">
                <span className="text-ledger-muted">{entry.oldValue ?? '—'}</span> → <span className="text-ledger-ink font-medium">{entry.newValue ?? '—'}</span>
              </td>
              <td>{entry.changedBy}</td>
              <td className="text-ledger-muted">{entry.reason ?? '—'}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <Pagination page={page} pageSize={data.pageSize || STUDENT_HISTORY_PAGE_SIZE} total={data.total} onPageChange={setPage} disabled={isFetching} />
    </div>
  )
}
