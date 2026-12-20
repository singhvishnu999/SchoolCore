import { Link } from 'react-router-dom'
import { StampBadge } from '@/components/common/StampBadge'
import { formatCurrency } from '@/lib/utils'
import type { FeeStatus, Student } from '@/types'

function Fact({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div>
      <dt className="text-xs uppercase tracking-wide text-ledger-muted">{label}</dt>
      <dd className="font-medium text-ledger-ink">{children}</dd>
    </div>
  )
}

export function StudentProfileHeader({ student, feeStatus, canEdit, onEdit }: {
  student: Student
  feeStatus?: FeeStatus
  canEdit: boolean
  onEdit: () => void
}) {
  const transport = student.transportOpted ? student.transportArea ?? 'Yes' : 'No'
  return (
    <div className="card p-5 flex flex-col gap-4 lg:flex-row lg:items-start lg:justify-between">
      <div className="space-y-3">
        <div className="flex flex-wrap items-center gap-3">
          <h2 className="font-display text-xl font-semibold text-ledger-ink">{student.name}</h2>
          <StampBadge tone={student.status === 'Active' ? 'paid' : 'neutral'}>{student.status}</StampBadge>
        </div>
        <p className="text-sm text-ledger-muted">
          Adm. No. {student.admissionNo} · {student.className}
        </p>
        <dl className="grid grid-cols-1 gap-3 text-sm sm:grid-cols-3">
          <Fact label="Father's Name">{student.fatherName || '—'}</Fact>
          <Fact label="Contact">
            {student.contactNo ? <a href={`tel:${student.contactNo}`} className="hover:underline">{student.contactNo}</a> : '—'}
          </Fact>
          <Fact label="Transport">{transport}</Fact>
        </dl>
      </div>
      <div className="flex flex-wrap items-center gap-3">
        <div className="text-right">
          <p className="text-xs uppercase tracking-wide text-ledger-muted">Due to Date</p>
          <p className={`font-display text-2xl font-semibold ${feeStatus && feeStatus.balance > 0 ? 'text-ledger-rust' : 'text-ledger-moss'}`}>
            {feeStatus ? formatCurrency(feeStatus.balance) : '—'}
          </p>
        </div>
        {/* The query string is what Collect Fee reads; the state keeps older builds of that page working. */}
        <Link to={`/collect-fee?studentId=${encodeURIComponent(student.id)}`} state={{ studentId: student.id }} className="btn-gold">
          Collect Fee
        </Link>
        {canEdit && (
          <button type="button" onClick={onEdit} className="btn-secondary">Edit Student</button>
        )}
      </div>
    </div>
  )
}
