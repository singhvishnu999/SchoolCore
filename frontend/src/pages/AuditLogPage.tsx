import { useQuery } from '@tanstack/react-query'
import { auditLogApi } from '@/api'
import { RoleGuard } from '@/components/common/Guards'
import { ErrorState, LoadingBlock, EmptyState } from '@/components/common/States'
import { formatDate } from '@/lib/utils'

function AuditLogContent() {
  const { data, isLoading, isError, error, refetch } = useQuery({ queryKey: ['audit-log'], queryFn: auditLogApi.list })
  if (isLoading) return <LoadingBlock />
  if (isError) return <ErrorState title="Audit log unavailable" hint={error?.message ?? 'Server is unreachable. Please refresh or try again.'} onRetry={() => refetch()} />

  return (
    <div className="card overflow-x-auto">
      {!data?.length ? (
        <EmptyState title="No corrections logged yet" hint="Voided payments and manual edits will appear here." />
      ) : (
        <table className="w-full table-ledger">
          <thead>
            <tr><th>When</th><th>Table</th><th>Field</th><th>Old → New</th><th>By</th><th>Reason</th></tr>
          </thead>
          <tbody>
            {data.map((entry) => (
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
      )}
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
