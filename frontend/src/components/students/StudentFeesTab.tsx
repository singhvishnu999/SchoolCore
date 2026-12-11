import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { chargeRulesApi, chargeTypesApi, schoolsApi, studentsApi } from '@/api'
import ValidationSummary from '@/components/common/ValidationSummary'
import { StampBadge } from '@/components/common/StampBadge'
import { useAuth } from '@/context/AuthContext'
import { getErrorMessage } from '@/lib/errors'
import { isSuperAdmin, schoolIdForRequest, useTenantKey } from '@/lib/tenant'
import { formatCurrency, formatDate, todayIST } from '@/lib/utils'
import type { ChargeType, FeeStatus, Payment, School, Student, StudentCharge } from '@/types'

export interface StudentLedger {
  charges: StudentCharge[]
  payments: Payment[]
}

type ChargeState = 'Paid' | 'Partly paid' | 'Due' | 'Upcoming' | 'Voided'

const stateTone = { Paid: 'paid', 'Partly paid': 'partial', Due: 'pending', Upcoming: 'neutral', Voided: 'voided' } as const

/** Amount applied to each charge by the student's active (not voided) payments. */
export function paidByCharge(payments: Payment[]): Map<string, number> {
  const paid = new Map<string, number>()
  for (const payment of payments) {
    if (payment.status !== 'Active') continue
    for (const allocation of payment.allocations ?? []) {
      paid.set(allocation.studentChargeId, (paid.get(allocation.studentChargeId) ?? 0) + allocation.amountApplied)
    }
  }
  return paid
}

export function chargeState(charge: StudentCharge, paid: number, today: string): ChargeState {
  if (charge.status === 'Voided') return 'Voided'
  if (paid >= charge.amount) return 'Paid'
  if (paid > 0) return 'Partly paid'
  return charge.dueDate <= today ? 'Due' : 'Upcoming'
}

function Summary({ label, value, tone }: { label: string; value: string; tone?: string }) {
  return (
    <div className="card p-4">
      <p className="text-xs uppercase tracking-wide text-ledger-muted">{label}</p>
      <p className={`font-display text-xl font-semibold ${tone ?? 'text-ledger-ink'}`}>{value}</p>
    </div>
  )
}

/** Fee summary, the student's charges (with what was paid on each) and adding a charge. */
export function StudentFeesTab({ student, ledger, feeStatus }: { student: Student; ledger?: StudentLedger; feeStatus?: FeeStatus }) {
  const { user } = useAuth()
  const superAdmin = isSuperAdmin(user)
  const tenantKey = useTenantKey()
  const queryClient = useQueryClient()
  // Charge rules are Admin/SuperAdmin only (the API answers 403 to Staff).
  const canCreateRule = user?.role === 'Admin' || superAdmin

  const [showAddCharge, setShowAddCharge] = useState(false)
  const [chargeTypeId, setChargeTypeId] = useState('')
  const [date, setDate] = useState('')
  const [description, setDescription] = useState('')
  const [chargeRemarks, setChargeRemarks] = useState('')
  const [amount, setAmount] = useState(0)
  const [dueDate, setDueDate] = useState('')
  const [makeClassRule, setMakeClassRule] = useState(false)
  const [chargeApiErrors, setChargeApiErrors] = useState<string[] | null>(null)
  const [ruleMonthIndex, setRuleMonthIndex] = useState(1)
  const [ruleAcademicYear, setRuleAcademicYear] = useState('')
  const [ruleError, setRuleError] = useState<string | null>(null)

  const { data: chargeTypes } = useQuery<ChargeType[]>({ queryKey: ['charge-types', tenantKey], queryFn: chargeTypesApi.list })
  // Only a SuperAdmin needs the school list (to find the student's school); others use their own school's year.
  const { data: schools } = useQuery<School[]>({ queryKey: ['schools', tenantKey], queryFn: schoolsApi.list, enabled: superAdmin })
  const schoolAcademicYear = superAdmin
    ? schools?.find((school) => school.id === student.schoolId)?.currentAcademicYear
    : user?.currentAcademicYear ?? undefined

  useEffect(() => {
    if (!schoolAcademicYear) return
    setRuleAcademicYear(schoolAcademicYear)
  }, [schoolAcademicYear])

  const addChargeMutation = useMutation({
    mutationFn: () => {
      const selected = chargeTypes?.find((t) => t.id === chargeTypeId)
      return studentsApi.addCharge(student.id, { chargeTypeId, chargeTypeName: selected?.name ?? 'Other', date, description, remarks: chargeRemarks, amount, dueDate, academicYear: ruleAcademicYear || schoolAcademicYear || '' })
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['student', student.id, 'ledger'] })
      queryClient.invalidateQueries({ queryKey: ['student', student.id, 'fee-status'] })
      queryClient.invalidateQueries({ queryKey: ['dashboard'] })
      setShowAddCharge(false)
      setChargeTypeId('')
      setDescription('')
      setChargeRemarks('')
      setAmount(0)
      setDueDate('')
      setChargeApiErrors(null)
    },
    onError: (err: unknown) => setChargeApiErrors([getErrorMessage(err, 'Failed to add charge.')]),
  })

  const createRuleMutation = useMutation({
    mutationFn: (payload: Parameters<typeof chargeRulesApi.create>[0]) => chargeRulesApi.create(payload),
    onMutate: () => setRuleError(null),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['charge-rules'] }),
    onError: (err: unknown) => setRuleError(`Class-wide charge rule was not created: ${getErrorMessage(err, 'request failed.')}`),
  })

  const addCharge = () => {
    addChargeMutation.mutate()
    if (canCreateRule && makeClassRule) {
      const selected = chargeTypes?.find((t) => t.id === chargeTypeId)
      createRuleMutation.mutate({ schoolId: schoolIdForRequest(user, student.schoolId), classId: student.classId, className: student.className, chargeTypeId, chargeTypeName: selected?.name ?? 'Other', monthIndex: ruleMonthIndex, amount, mandatory: true, remarks: description, academicYear: ruleAcademicYear })
    }
  }

  const today = todayIST()
  const paid = paidByCharge(ledger?.payments ?? [])
  const charges = ledger?.charges ?? []
  const upcoming = charges
    .filter((c) => c.status === 'Active' && c.dueDate > today)
    .reduce((sum, c) => sum + Math.max(0, c.amount - (paid.get(c.id) ?? 0)), 0)

  return (
    <div className="space-y-4">
      <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
        <Summary label="Charged to date" value={feeStatus ? formatCurrency(feeStatus.totalDue) : '—'} />
        <Summary label="Paid to date" value={feeStatus ? formatCurrency(feeStatus.totalPaid) : '—'} tone="text-ledger-moss" />
        <Summary label="Balance" value={feeStatus ? formatCurrency(feeStatus.balance) : '—'} tone={feeStatus && feeStatus.balance > 0 ? 'text-ledger-rust' : 'text-ledger-moss'} />
        <Summary label="Upcoming (not yet due)" value={formatCurrency(upcoming)} />
      </div>

      <div className="card overflow-x-auto">
        <div className="flex items-center justify-between gap-3 px-4 pt-4">
          <p className="font-display font-semibold text-ledger-ink">
            Charges{feeStatus?.academicYear ? <span className="ml-2 text-sm font-normal text-ledger-muted">Academic year {feeStatus.academicYear}</span> : null}
          </p>
          <button type="button" onClick={() => setShowAddCharge((v) => !v)} className="btn-primary">{showAddCharge ? 'Cancel' : '+ Add Charge'}</button>
        </div>
        {showAddCharge && (
          <div className="p-4 border-b">
            {chargeApiErrors && <ValidationSummary errors={chargeApiErrors} />}
            {ruleError && <ValidationSummary errors={[ruleError]} />}
            <div className="grid grid-cols-1 md:grid-cols-3 gap-3">
              <select aria-label="Charge type" className="field-input" value={chargeTypeId} onChange={(e) => setChargeTypeId(e.target.value)}>
                <option value="">Select charge type…</option>
                {chargeTypes?.map((t) => (
                  <option key={t.id} value={t.id}>{t.name}</option>
                ))}
              </select>
              <input className="field-input" aria-label="Date" placeholder="Date" type="date" value={date} onChange={(e) => setDate(e.target.value)} />
              <input className="field-input" aria-label="Amount" placeholder="Amount" type="number" value={amount} onChange={(e) => setAmount(Number(e.target.value))} />
              <input className="field-input" aria-label="Due date" placeholder="Due date" type="date" value={dueDate} onChange={(e) => setDueDate(e.target.value)} />
              <input className="field-input md:col-span-2" aria-label="Description" placeholder="Description" value={description} onChange={(e) => setDescription(e.target.value)} />
              <input className="field-input md:col-span-2" aria-label="Remarks" placeholder="Remarks" value={chargeRemarks} onChange={(e) => setChargeRemarks(e.target.value)} />
              {canCreateRule && (
                <div className="flex items-center gap-2">
                  <input id="makeClassRule" type="checkbox" checked={makeClassRule} onChange={(e) => setMakeClassRule(e.target.checked)} className="rounded border-ledger-line" />
                  <label htmlFor="makeClassRule" className="text-sm">Also create class-wide charge rule</label>
                </div>
              )}
              {canCreateRule && makeClassRule && (
                <>
                  <input className="field-input" aria-label="Rule month (1-12)" type="number" min={1} max={12} value={ruleMonthIndex} onChange={(e) => setRuleMonthIndex(Number(e.target.value))} />
                  <input className="field-input" aria-label="Rule academic year" value={ruleAcademicYear} onChange={(e) => setRuleAcademicYear(e.target.value)} />
                </>
              )}
            </div>
            <div className="mt-3 flex gap-2">
              <button type="button" disabled={addChargeMutation.isPending || !chargeTypeId || amount <= 0 || !dueDate} onClick={addCharge} className="btn-gold">
                {addChargeMutation.isPending ? 'Saving…' : 'Add Charge'}
              </button>
            </div>
          </div>
        )}
        <table className="w-full table-ledger mt-2">
          <thead>
            <tr><th>Date</th><th>Due Date</th><th>Type</th><th>Remarks</th><th>Status</th><th className="text-right">Amount</th><th className="text-right">Paid</th></tr>
          </thead>
          <tbody>
            {charges.map((c) => {
              const applied = paid.get(c.id) ?? 0
              const state = chargeState(c, applied, today)
              return (
                <tr key={c.id} className={c.status === 'Voided' ? 'opacity-50' : ''}>
                  <td>{c.date ? formatDate(c.date) : '—'}</td>
                  <td>{formatDate(c.dueDate)}</td>
                  <td>{c.chargeTypeName}<span className="block text-xs text-ledger-muted">{c.description}</span></td>
                  <td>{c.remarks ?? '—'}</td>
                  <td><StampBadge tone={stateTone[state]}>{state}</StampBadge></td>
                  <td className="text-right font-mono">{formatCurrency(c.amount)}</td>
                  <td className="text-right font-mono">{applied > 0 ? formatCurrency(applied) : '—'}</td>
                </tr>
              )
            })}
            {!charges.length && (
              <tr><td colSpan={7} className="text-center text-ledger-muted py-6">No charges yet</td></tr>
            )}
          </tbody>
        </table>
      </div>
    </div>
  )
}

