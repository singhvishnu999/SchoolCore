import { useQuery } from '@tanstack/react-query'
import { dashboardsApi } from '@/api'
import { ErrorState, LoadingBlock, EmptyState } from '@/components/common/States'
import { formatCurrency, formatDate } from '@/lib/utils'
import { RoleGuard } from '@/components/common/Guards'
import { useTenantKey } from '@/lib/tenant'

function ConcessionsContent() {
  const tenantKey = useTenantKey()
  const { data, isLoading, isError, error, refetch } = useQuery({ queryKey: ['dashboard', 'concessions', tenantKey], queryFn: dashboardsApi.concessions })
  if (isLoading) return <LoadingBlock />
  if (isError) return <ErrorState title="Concessions unavailable" hint={error?.message ?? 'Server is unreachable. Please refresh or try again.'} onRetry={() => refetch()} />

  const total = data?.reduce((sum, c) => sum + c.amount, 0) ?? 0

  return (
    <div className="space-y-4">
      <p className="text-sm text-ledger-muted">
        <span className="font-semibold text-ledger-goldDark">{formatCurrency(total)}</span> in concessions granted this year
      </p>
      <div className="card overflow-x-auto">
        {!data?.length ? (
          <EmptyState title="No concessions recorded" />
        ) : (
          <table className="w-full table-ledger">
            <thead>
              <tr><th>Date</th><th>Student</th><th>Class</th><th>Approved By</th><th className="text-right">Amount</th></tr>
            </thead>
            <tbody>
              {data.map((c) => (
                <tr key={c.id}>
                  <td>{formatDate(c.paymentDate)}</td>
                  <td className="font-medium text-ledger-ink">{c.studentName} <span className="text-ledger-muted font-normal">#{c.admissionNo}</span></td>
                  <td>{c.className}</td>
                  <td>{c.approvedBy}</td>
                  <td className="text-right font-mono text-ledger-goldDark font-semibold">{formatCurrency(c.amount)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </div>
  )
}

export function ConcessionsPage() {
  return (
    <RoleGuard roles={['SuperAdmin', 'Admin']}>
      <ConcessionsContent />
    </RoleGuard>
  )
}
