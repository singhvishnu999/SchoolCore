import { useParams, Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { paymentsApi, schoolsApi } from '@/api'
import { useAuth } from '@/context/AuthContext'
import { LoadingBlock, EmptyState } from '@/components/common/States'
import { formatCurrency, formatDate } from '@/lib/utils'

export function ReceiptPage() {
  const { id = '' } = useParams()
  const { user } = useAuth()
  const { data: payment, isLoading } = useQuery({ queryKey: ['payment', id], queryFn: () => paymentsApi.get(id) })
  const { data: schools } = useQuery({ queryKey: ['schools'], queryFn: schoolsApi.list })
  const school = payment ? schools?.find((s: { id: string }) => s.id === payment.schoolId) : undefined
  const schoolName = school?.name || user?.schoolName || 'School Fee Receipt'

  if (isLoading) return <LoadingBlock />
  if (!payment) return <EmptyState title="Receipt not found" />

  return (
    <div className="max-w-xl mx-auto">
      <div className="flex justify-between items-center mb-4 print:hidden">
        <Link to={`/students/${payment.studentId}`} className="text-sm text-ledger-goldDark hover:underline">← Back to ledger</Link>
        <button onClick={() => window.print()} className="btn-secondary">Print Receipt</button>
      </div>

      <div className="card p-8 bg-white">
        <div className="text-center border-b border-dashed border-ledger-line pb-4 mb-4">
          <p className="font-display text-xl font-semibold text-ledger-ink">{schoolName}</p>
          {(school?.address || school?.location) && (
            <p className="text-xs text-ledger-muted">{school.address || school.location}</p>
          )}
          <p className="mt-2 text-sm font-mono tracking-wide text-ledger-goldDark">Receipt No. {payment.receiptNo}</p>
          {payment.status === 'Voided' && (
            <p className="mt-2 inline-block rounded border-2 border-ledger-rust px-3 py-0.5 text-sm font-bold uppercase tracking-widest text-ledger-rust">
              Voided — not valid
            </p>
          )}
        </div>

        <div className="grid grid-cols-2 gap-y-2 text-sm mb-4">
          <div><span className="text-ledger-muted">Student</span><p className="font-medium">{payment.studentName}</p></div>
          <div><span className="text-ledger-muted">Admission No.</span><p className="font-medium">{payment.admissionNo}</p></div>
          <div><span className="text-ledger-muted">Class</span><p className="font-medium">{payment.className}</p></div>
          <div><span className="text-ledger-muted">Date</span><p className="font-medium">{formatDate(payment.paymentDate)}</p></div>
          <div><span className="text-ledger-muted">Mode</span><p className="font-medium">{payment.mode}</p></div>
          <div><span className="text-ledger-muted">Received By</span><p className="font-medium">{payment.receivedBy}</p></div>
        </div>

        <table className="w-full text-sm mb-4">
          <thead>
            <tr className="border-b border-ledger-line text-xs uppercase tracking-wide text-ledger-muted">
              <th className="text-left py-1.5">Applied Against</th>
              <th className="text-right py-1.5">Amount</th>
            </tr>
          </thead>
          <tbody>
            {payment.allocations.map((a) => (
              <tr key={a.id} className="border-b border-ledger-line/60">
                <td className="py-1.5">{a.chargeTypeName}</td>
                <td className="py-1.5 text-right font-mono">{formatCurrency(a.amountApplied)}</td>
              </tr>
            ))}
            {payment.concessionGiven > 0 && (
              <tr className="border-b border-ledger-line/60 text-ledger-moss">
                <td className="py-1.5">Concession</td>
                <td className="py-1.5 text-right font-mono">− {formatCurrency(payment.concessionGiven)}</td>
              </tr>
            )}
          </tbody>
        </table>

        <div className="flex justify-between items-center border-t-2 border-ledger-ink pt-3">
          <span className="font-display font-semibold text-ledger-ink">Total Received</span>
          <span className="font-display text-2xl font-semibold text-ledger-ink">{formatCurrency(payment.amountReceived)}</span>
        </div>

        <p className="text-center text-xs text-ledger-muted mt-6">Computer-generated receipt. No signature required.</p>
      </div>
    </div>
  )
}
