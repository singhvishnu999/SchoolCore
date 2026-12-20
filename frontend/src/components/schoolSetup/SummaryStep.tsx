import { Link } from 'react-router-dom'
import { formatCurrency } from '@/lib/utils'
import type { SchoolSetupStatus } from '@/lib/schoolSetup'
import type { ClassRoom, FeeStructure, School, TransportFee } from '@/types'
import { StepHeader } from './fields'

function Item({ done, optional, title, children }: { done: boolean; optional?: boolean; title: string; children: React.ReactNode }) {
  const badge = done ? 'Done' : optional ? 'Skipped' : 'Not done'
  return (
    <li className="flex gap-3 border-b border-ledger-line py-3 last:border-b-0">
      <span
        className={`mt-0.5 inline-block w-20 shrink-0 rounded px-2 py-0.5 text-center text-xs font-semibold ${
          done ? 'bg-ledger-moss/15 text-ledger-moss' : optional ? 'bg-ledger-line/60 text-ledger-muted' : 'bg-ledger-rust/10 text-ledger-rust'
        }`}
      >
        {badge}
      </span>
      <div className="min-w-0 text-sm">
        <p className="font-semibold text-ledger-ink">{title}</p>
        <div className="text-ledger-muted">{children}</div>
      </div>
    </li>
  )
}

/** Step 6: what exists now, what was skipped, and where to go next. */
export function SummaryStep({
  school,
  classes,
  feeStructures,
  transportFees,
  status,
  onBack,
}: {
  school: School
  classes: ClassRoom[]
  feeStructures: FeeStructure[]
  transportFees: TransportFee[]
  status: SchoolSetupStatus
  onBack: () => void
}) {
  const sortedClasses = [...classes].sort((a, b) => a.sortOrder - b.sortOrder)

  return (
    <div className="space-y-5">
      <StepHeader title={status.complete ? 'Setup complete' : 'Setup not finished yet'}>
        {status.complete
          ? `${school.name} is ready: its Admin can sign in and start adding students.`
          : 'The steps marked "Not done" are still missing. You can finish them now or come back later with "Continue setup" on the Schools page.'}
      </StepHeader>

      <ul aria-label="Setup summary">
        <Item done title="School">
          {school.name} · academic year {school.currentAcademicYear} · receipts {school.receiptPrefix}-00001 · {school.status}
        </Item>
        <Item done={status.classes} title={`Classes (${classes.length})`}>
          {sortedClasses.length ? sortedClasses.map((c) => c.name).join(', ') : 'No classes yet.'}
        </Item>
        <Item done={status.fees} title={`Fee structure (${feeStructures.length} of ${classes.length} classes)`}>
          {status.classesWithoutFees.length
            ? `No monthly tuition yet for: ${status.classesWithoutFees.map((c) => c.name).join(', ')}.`
            : feeStructures.length
              ? 'Monthly tuition is set for every class.'
              : 'No classes yet.'}
        </Item>
        <Item done={status.transport} optional title={`Transport (${transportFees.length} areas)`}>
          {transportFees.length
            ? transportFees.map((t) => `${t.area} ${formatCurrency(t.monthlyFee)}`).join(', ')
            : 'Skipped: no transport areas. Add them later if the school runs transport.'}
        </Item>
        <Item done={status.admin} title="Admin">
          {status.admins.length ? status.admins.map((a) => a.username).join(', ') : 'No Admin yet: nobody from the school can sign in.'}
        </Item>
      </ul>

      <div>
        <p className="font-semibold text-sm text-ledger-ink">Next</p>
        <ul className="mt-2 flex flex-wrap gap-x-5 gap-y-2 text-sm font-semibold text-ledger-goldDark">
          <li><Link className="hover:underline" to="/students/import">Import students</Link></li>
          <li><Link className="hover:underline" to="/fee-structures">Fee Structures</Link></li>
          <li><Link className="hover:underline" to="/transport-fees">Transport Fees</Link></li>
          <li><Link className="hover:underline" to="/charge-rules">Charge Rules (exam fees, books…)</Link></li>
          <li><Link className="hover:underline" to="/users">Users</Link></li>
          <li><Link className="hover:underline" to="/schools">All schools</Link></li>
        </ul>
      </div>

      <div className="flex items-center gap-3 border-t border-ledger-line pt-4">
        <button type="button" className="btn-secondary" onClick={onBack}>
          Back
        </button>
      </div>
    </div>
  )
}
