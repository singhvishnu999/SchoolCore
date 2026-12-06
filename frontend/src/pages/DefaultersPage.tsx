import { useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { dashboardsApi } from '@/api'
import { ErrorState, LoadingBlock, EmptyState } from '@/components/common/States'
import { formatCurrency } from '@/lib/utils'
import type { DefaulterRow } from '@/types'
import { useTenantKey } from '@/lib/tenant'

export function DefaultersPage() {
  const tenantKey = useTenantKey()
  const { data, isLoading, isError, error, refetch } = useQuery<DefaulterRow[]>({ queryKey: ['dashboard', 'defaulters', tenantKey], queryFn: dashboardsApi.defaulters })
  const [classFilter, setClassFilter] = useState('')

  const classNames = useMemo(() => Array.from(new Set(data?.map((d) => d.className) ?? [])) as string[], [data])
  const filtered = useMemo(
    () => (classFilter ? data?.filter((d) => d.className === classFilter) : data),
    [data, classFilter],
  )
  const totalOutstanding = useMemo(() => filtered?.reduce((sum, d) => sum + d.balance, 0) ?? 0, [filtered])

  if (isLoading) return <LoadingBlock />
  if (isError) return <ErrorState title="Defaulters unavailable" hint={error?.message ?? 'Server is unreachable. Please refresh or try again.'} onRetry={() => refetch()} />

  return (
    <div className="space-y-4">
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3">
        <select className="field-input sm:max-w-[200px]" value={classFilter} onChange={(e) => setClassFilter(e.target.value)}>
          <option value="">All classes</option>
          {classNames.map((c) => <option key={c} value={c}>{c}</option>)}
        </select>
        <p className="text-sm text-ledger-muted">
          <span className="font-semibold text-ledger-rust">{filtered?.length ?? 0}</span> students ·{' '}
          <span className="font-semibold text-ledger-rust">{formatCurrency(totalOutstanding)}</span> due to date
        </p>
      </div>

      <div className="card overflow-x-auto">
        {!filtered?.length ? (
          <EmptyState title="No defaulters in this view" hint="Everyone in this class is paid up." />
        ) : (
          <table className="w-full table-ledger">
            <thead>
              <tr><th>Adm. No.</th><th>Name</th><th>Class</th><th>Contact</th><th className="text-right">Due to Date</th><th></th></tr>
            </thead>
            <tbody>
              {filtered.map((d) => (
                <tr key={d.studentId}>
                  <td className="font-mono text-ledger-muted">{d.admissionNo}</td>
                  <td className="font-medium text-ledger-ink">{d.name}</td>
                  <td>{d.className}</td>
                  <td>{d.contactNo ?? '—'}</td>
                  <td className="text-right font-mono text-ledger-rust font-semibold">{formatCurrency(d.balance)}</td>
                  <td className="text-right">
                    <Link to={`/students/${d.studentId}`} className="text-sm font-semibold text-ledger-goldDark hover:underline">
                      View →
                    </Link>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </div>
  )
}
