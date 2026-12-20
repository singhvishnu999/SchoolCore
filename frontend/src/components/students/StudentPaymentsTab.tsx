import { Link } from 'react-router-dom'
import { StampBadge } from '@/components/common/StampBadge'
import { formatCurrency, formatDate } from '@/lib/utils'
import type { Payment } from '@/types'

/** Every payment of the student, newest first as the API returns them; receipts open the printable receipt. */
export function StudentPaymentsTab({ payments }: { payments: Payment[] }) {
  const active = payments.filter((p) => p.status === 'Active')
  const totalReceived = active.reduce((sum, p) => sum + p.amountReceived, 0)
  const totalConcession = active.reduce((sum, p) => sum + (p.concessionGiven ?? 0), 0)

  return (
    <div className="card overflow-x-auto">
      <div className="flex flex-wrap items-baseline justify-between gap-3 px-4 pt-4">
        <p className="font-display font-semibold text-ledger-ink">Payments</p>
        {active.length > 0 && (
          <p className="text-sm text-ledger-muted">
            Received {formatCurrency(totalReceived)}{totalConcession > 0 ? ` · concessions ${formatCurrency(totalConcession)}` : ''}
          </p>
        )}
      </div>
      <table className="w-full table-ledger mt-2">
        <thead>
          <tr><th>Date</th><th>Receipt</th><th>Mode</th><th>Received by</th><th>Status</th><th className="text-right">Concession</th><th className="text-right">Amount</th></tr>
        </thead>
        <tbody>
          {payments.map((p) => {
            const voided = p.status === 'Voided'
            return (
              <tr key={p.id} className={voided ? 'opacity-60' : ''}>
                <td>{formatDate(p.paymentDate)}</td>
                <td>
                  <Link to={`/receipts/${p.id}`} className="font-mono text-ledger-goldDark hover:underline">{p.receiptNo}</Link>
                </td>
                <td>{p.mode}</td>
                <td>{p.receivedBy}</td>
                <td>{voided ? <StampBadge tone="voided">Voided</StampBadge> : <StampBadge tone="paid">Active</StampBadge>}</td>
                <td className="text-right font-mono">{p.concessionGiven ? formatCurrency(p.concessionGiven) : '—'}</td>
                <td className={`text-right font-mono ${voided ? 'line-through' : ''}`}>{formatCurrency(p.amountReceived)}</td>
              </tr>
            )
          })}
          {!payments.length && (
            <tr><td colSpan={7} className="text-center text-ledger-muted py-6">No payments yet</td></tr>
          )}
        </tbody>
      </table>
    </div>
  )
}
