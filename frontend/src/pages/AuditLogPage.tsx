import { useState } from 'react'
import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { auditLogApi } from '@/api'
import { RoleGuard } from '@/components/common/Guards'
import { ErrorState, LoadingBlock, EmptyState } from '@/components/common/States'
import { Pagination } from '@/components/common/Pagination'
import { getErrorMessage } from '@/lib/errors'
import { useDebouncedValue } from '@/lib/useDebouncedValue'
import { formatDate } from '@/lib/utils'
import { useTenantKey } from '@/lib/tenant'

export const AUDIT_PAGE_SIZE = 50

function AuditLogContent() {
  const [page, setPage] = useState(1)
  const [tableInput, setTableInput] = useState('')
  const table = useDebouncedValue(tableInput.trim(), 300)
  const tenantKey = useTenantKey()

  const { data, isLoading, isError, error, refetch, isFetching } = useQuery({
    queryKey: ['audit-log', { page, table }, tenantKey],
    queryFn: () => auditLogApi.list({ page, pageSize: AUDIT_PAGE_SIZE, table: table || undefined }),
    placeholderData: keepPreviousData,
  })

  const items = data?.items ?? []
  const total = data?.total ?? 0

  return (
    <div className="space-y-4">
      <div className="flex flex-col sm:flex-row gap-3 sm:items-end">
        <div>
          <label htmlFor="audit-table" className="field-label">Table</label>
          <input
            id="audit-table"
            className="field-input sm:w-64"
            placeholder="e.g. payments (optional)"
            value={tableInput}
            onChange={(e) => {
              setTableInput(e.target.value)
              setPage(1)
            }}
          />
        </div>
      </div>

      <div className="card overflow-x-auto">
        {isLoading ? (
          <LoadingBlock />
        ) : isError ? (
          <ErrorState title="Audit log unavailable" hint={getErrorMessage(error, 'Server is unreachable. Please refresh or try again.')} onRetry={() => refetch()} />
        ) : !items.length ? (
          <EmptyState
            title={table ? 'No entries for this table' : 'No corrections logged yet'}
            hint={table ? 'Try a different table name.' : 'Voided payments and manual edits will appear here.'}
          />
        ) : (
          <>
            <table className="w-full table-ledger">
              <thead>
                <tr><th>When</th><th>Table</th><th>Field</th><th>Old → New</th><th>By</th><th>Reason</th></tr>
              </thead>
              <tbody>
                {items.map((entry) => (
                  <tr key={entry.id}>
                    <td className="whitespace-nowrap">{formatDate(entry.changedAt)}</td>
                    <td className="font-mono text-xs">{entry.tableName}</td>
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
            <Pagination page={page} pageSize={data?.pageSize ?? AUDIT_PAGE_SIZE} total={total} onPageChange={setPage} disabled={isFetching} />
          </>
        )}
      </div>
    </div>
  )
}

export function AuditLogPage() {
  return (
    <RoleGuard roles={['SuperAdmin', 'Admin']}>
      <AuditLogContent />
    </RoleGuard>
  )
}
