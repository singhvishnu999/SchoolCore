import { useQuery } from '@tanstack/react-query'
import { Bar, BarChart, CartesianGrid, Legend, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { dashboardsApi } from '@/api'
import { StatCard } from '@/components/common/StatCard'
import { SetupChecklist } from '@/components/schoolSetup/SetupChecklist'
import { ErrorState, LoadingBlock } from '@/components/common/States'
import { formatCurrency, formatMonth } from '@/lib/utils'
import { useTenantKey } from '@/lib/tenant'

export function DashboardPage() {
  const tenantKey = useTenantKey()
  const { data, isLoading, isError, error, refetch } = useQuery({ queryKey: ['dashboard', 'executive', tenantKey], queryFn: dashboardsApi.executive })

  if (isLoading) return <LoadingBlock label="Adding up the ledger…" />
  if (isError) return <ErrorState title="Dashboard unavailable" hint={error?.message ?? 'Server is unreachable. Please refresh or try again later.'} onRetry={() => refetch()} />
  if (!data) return <ErrorState title="No dashboard data" hint="No dashboard data is available right now." onRetry={() => refetch()} />

  const collectionPct = data.totalDue > 0 ? Math.round((data.totalCollected / data.totalDue) * 100) : 0

  return (
    <div className="space-y-6">
      <SetupChecklist />
      <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
        <StatCard label="Active Students" value={String(data.studentCount)} accent="ink" />
        <StatCard label="Total Due (YTD)" value={formatCurrency(data.totalDue)} sublabel="Charges due to date" accent="ink" />
        <StatCard label="Collected" value={formatCurrency(data.totalCollected)} sublabel={`${collectionPct}% of due (incl. advance)`} accent="moss" />
        <StatCard label="Outstanding (Due to Date)" value={formatCurrency(data.totalBalance)} accent="rust" />
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
        <div className="card p-5">
          <p className="font-display text-base font-semibold text-ledger-ink mb-4">Collection by Month</p>
          <ResponsiveContainer width="100%" height={260}>
            <BarChart data={data.collectionByMonth.map((d) => ({ ...d, month: formatMonth(d.month) }))}>
              <CartesianGrid strokeDasharray="3 3" stroke="#D8CFB8" vertical={false} />
              <XAxis dataKey="month" tick={{ fontSize: 12, fill: '#6B7280' }} axisLine={{ stroke: '#D8CFB8' }} />
              <YAxis tick={{ fontSize: 12, fill: '#6B7280' }} axisLine={{ stroke: '#D8CFB8' }} tickFormatter={(v) => `₹${v / 1000}k`} />
              <Tooltip formatter={(v: number) => formatCurrency(v)} contentStyle={{ borderRadius: 8, borderColor: '#D8CFB8' }} />
              <Legend wrapperStyle={{ fontSize: 12 }} />
              <Bar dataKey="due" name="Due" fill="#D8CFB8" radius={[3, 3, 0, 0]} />
              <Bar dataKey="collected" name="Collected" fill="#C89B3C" radius={[3, 3, 0, 0]} />
            </BarChart>
          </ResponsiveContainer>
        </div>

        <div className="card p-5">
          <p className="font-display text-base font-semibold text-ledger-ink mb-4">Collection by Class</p>
          <ResponsiveContainer width="100%" height={260}>
            <BarChart data={data.collectionByClass} layout="vertical" margin={{ left: 10 }}>
              <CartesianGrid strokeDasharray="3 3" stroke="#D8CFB8" horizontal={false} />
              <XAxis type="number" tick={{ fontSize: 12, fill: '#6B7280' }} tickFormatter={(v) => `₹${v / 1000}k`} axisLine={{ stroke: '#D8CFB8' }} />
              <YAxis type="category" dataKey="className" width={70} tick={{ fontSize: 12, fill: '#2B2B2B' }} axisLine={{ stroke: '#D8CFB8' }} />
              <Tooltip formatter={(v: number) => formatCurrency(v)} contentStyle={{ borderRadius: 8, borderColor: '#D8CFB8' }} />
              <Bar dataKey="due" name="Due to date" fill="#D8CFB8" radius={[0, 3, 3, 0]} />
              <Bar dataKey="collected" name="Collected" fill="#1E2A4A" radius={[0, 3, 3, 0]} />
            </BarChart>
          </ResponsiveContainer>
        </div>
      </div>
    </div>
  )
}
