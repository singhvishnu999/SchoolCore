import { useEffect, useRef, useState } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useForm, Controller } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { studentsApi, paymentsApi } from '@/api'
import { useAuth } from '@/context/AuthContext'
import { useTenantKey } from '@/lib/tenant'
import { formatCurrency, todayIST } from '@/lib/utils'
import { LoadingBlock } from '@/components/common/States'
import ValidationSummary from '@/components/common/ValidationSummary'

const schema = z.object({
  studentId: z.string().min(1, 'Select a student'),
  // Amounts are kept to paise (as by the API): a balance such as ₹1,250.50 must be payable exactly.
  amountReceived: z.coerce.number().min(0.01, 'Enter an amount'),
  concessionGiven: z.coerce.number().min(0).default(0),
  mode: z.enum(['Cash', 'UPI', 'Cheque', 'Bank Transfer']),
  remarks: z.string().optional(),
})
type FormValues = z.infer<typeof schema>

export function CollectFeePage() {
  const location = useLocation()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const { user } = useAuth()
  const tenantKey = useTenantKey()
  const preselectedId = (location.state as { studentId?: string } | null)?.studentId

  const [search, setSearch] = useState('')
  const { data: students } = useQuery({
    queryKey: ['students', { search }, tenantKey],
    queryFn: () => studentsApi.list({ search: search || undefined }),
    enabled: search.length > 0,
  })

  const {
    register,
    handleSubmit,
    control,
    watch,
    setValue,
    formState: { errors, isSubmitting },
  } = useForm<FormValues>({
    resolver: zodResolver(schema),
    defaultValues: { studentId: preselectedId ?? '', amountReceived: 0, concessionGiven: 0, mode: 'Cash' },
  })

  const studentId = watch('studentId')
  const { data: selectedStudent } = useQuery({
    queryKey: ['student', studentId, tenantKey],
    queryFn: () => studentsApi.get(studentId),
    enabled: !!studentId,
  })
  const { data: feeStatus } = useQuery({
    queryKey: ['student', studentId, 'fee-status', tenantKey],
    queryFn: () => studentsApi.feeStatus(studentId),
    enabled: !!studentId,
  })
  const { data: selectedLedger } = useQuery({
    queryKey: ['student', studentId, 'ledger', tenantKey],
    queryFn: () => studentsApi.ledger(studentId),
    enabled: !!studentId,
  })

  // Voided payments no longer settle anything (backend excludes them from fee-status and FIFO allocation).
  const allocationByChargeId = selectedLedger?.payments
    .filter((payment) => payment.status === 'Active')
    .flatMap((payment) => payment.allocations)
    .reduce((totals: Record<string, number>, allocation) => {
      totals[allocation.studentChargeId] = (totals[allocation.studentChargeId] ?? 0) + allocation.amountApplied
      return totals
    }, {} as Record<string, number>) ?? {}

  const outstandingCharges = selectedLedger?.charges
    .filter((charge) => charge.status === 'Active')
    .map((charge) => {
      const amountPaid = allocationByChargeId[charge.id] ?? 0
      const remaining = Math.max(0, charge.amount - amountPaid)
      return { ...charge, remaining }
    })
    .filter((charge) => charge.remaining > 0) ?? []

  // The whole year's charges exist up front; only those due by today (India date, same as the backend's fee-status)
  // are "due now". Advance payments are still accepted up to the total outstanding, upcoming charges included.
  const today = todayIST()
  const isDueNow = (dueDate?: string) => !dueDate || !/^\d{4}-\d{2}-\d{2}/.test(dueDate) || dueDate.slice(0, 10) <= today
  const dueCharges = outstandingCharges.filter((charge) => isDueNow(charge.dueDate))
  const totalOutstanding = outstandingCharges.reduce((sum, charge) => sum + charge.remaining, 0)
  const dueNowTotal = dueCharges.reduce((sum, charge) => sum + charge.remaining, 0)
  const upcomingTotal = totalOutstanding - dueNowTotal

  // Concessions are restricted to Admin/SuperAdmin by the backend.
  const canGiveConcession = user?.role === 'Admin' || user?.role === 'SuperAdmin'

  const amountReceived = Number(watch('amountReceived')) || 0
  const concessionGiven = canGiveConcession ? Number(watch('concessionGiven')) || 0 : 0
  // Compared in paise so floating-point sums of charge balances can't reject an exact payment.
  const exceedsOutstanding = !!selectedLedger && Math.round((amountReceived + concessionGiven) * 100) > Math.round(totalOutstanding * 100)
  const advanceAmount = Math.min(amountReceived + concessionGiven, totalOutstanding) - dueNowTotal

  const dueByType = dueCharges.reduce((totals: Record<string, number>, charge) => {
    totals[charge.chargeTypeName] = (totals[charge.chargeTypeName] ?? 0) + charge.remaining
    return totals
  }, {} as Record<string, number>)

  const chargeTypeOrder = ['Tuition', 'Transport', 'Exam Fee', 'Uniform', 'Books', 'Other']
  const orderedDueTypes = Object.keys(dueByType).sort((a, b) => {
    const aIndex = chargeTypeOrder.indexOf(a)
    const bIndex = chargeTypeOrder.indexOf(b)
    return (aIndex === -1 ? 999 : aIndex) - (bIndex === -1 ? 999 : bIndex)
  })

  useEffect(() => {
    if (preselectedId) setValue('studentId', preselectedId)
  }, [preselectedId, setValue])

  const mutation = useMutation({
    mutationFn: (values: FormValues) =>
      paymentsApi.create({
        studentId: values.studentId,
        amountReceived: values.amountReceived,
        concessionGiven: canGiveConcession ? values.concessionGiven : 0,
        mode: values.mode,
        remarks: values.remarks,
        receivedBy: user?.username ?? 'unknown',
      }),
    onSuccess: (payment) => {
      queryClient.invalidateQueries({ queryKey: ['student'] })
      queryClient.invalidateQueries({ queryKey: ['dashboard'] })
      navigate(`/receipts/${payment.id}`)
      setApiErrors(null)
    },
    onError: (err: any) => {
      if (err?.validation) {
        const arr: string[] = []
        Object.values(err.validation).forEach((v: any) => { if (Array.isArray(v)) arr.push(...v.map(String)) })
        setApiErrors(arr)
        return
      }
      if (err?.problem) {
        setApiErrors([err.problem.title ?? String(err.problem.detail) ?? 'Request failed'])
        return
      }
      if (err?.response?.data?.errors) {
        const arr: string[] = []
        Object.values(err.response.data.errors).forEach((v: any) => { if (Array.isArray(v)) arr.push(...v.map(String)) })
        setApiErrors(arr)
        return
      }
      setApiErrors([err?.message ?? 'Request failed'])
    }
  })

  const [apiErrors, setApiErrors] = useState<string[] | null>(null)
  // Synchronous guard: mutation.isPending only updates after a re-render, so a fast double click
  // (or Enter + click) could otherwise post the same payment twice.
  const submittingRef = useRef(false)

  const onSubmit = handleSubmit(async (values) => {
    if (submittingRef.current) return
    if (exceedsOutstanding) {
      // The backend rejects anything it cannot allocate; say so before posting.
      setApiErrors([`Amount${canGiveConcession ? ' plus concession' : ''} exceeds the total outstanding (${formatCurrency(totalOutstanding)}), including upcoming charges.`])
      return
    }
    submittingRef.current = true
    try {
      await mutation.mutateAsync(values)
    } catch {
      // handled in onError
    } finally {
      submittingRef.current = false
    }
  })

  return (
    <div className="max-w-2xl">
      <form onSubmit={onSubmit} className="card p-6 space-y-5">
        <div>
          <label className="field-label">Find student</label>
          <input
            className="field-input"
            placeholder="Type name or admission number…"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            // Enter here means "search", never "record the payment" for the student who is still selected.
            onKeyDown={(e) => { if (e.key === 'Enter') e.preventDefault() }}
          />
          {students && students.length > 0 && (
            <div className="mt-2 max-h-48 overflow-y-auto rounded-md border border-ledger-line divide-y divide-ledger-line">
              {students.map((s) => (
                <button
                  type="button"
                  key={s.id}
                  onClick={() => {
                    setValue('studentId', s.id)
                    setSearch('')
                  }}
                  className="w-full text-left px-3 py-2 text-sm hover:bg-ledger-paperDark"
                >
                  <span className="font-medium text-ledger-ink">{s.name}</span>
                  <span className="text-ledger-muted"> · Adm. No. {s.admissionNo} · {s.className}</span>
                </button>
              ))}
            </div>
          )}
          {errors.studentId && <p className="text-xs text-ledger-rust mt-1">{errors.studentId.message}</p>}
        </div>

        {selectedStudent && (
          <div className="rounded-md bg-ledger-paperDark px-4 py-3">
            <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-4">
              <div>
                <p className="font-medium text-ledger-ink">{selectedStudent.name}</p>
                <p className="text-xs text-ledger-muted">Adm. No. {selectedStudent.admissionNo} · {selectedStudent.className}</p>
                <p className="text-xs text-ledger-muted">Father: {selectedStudent.fatherName ?? '—'} · Mother: {selectedStudent.motherName ?? '—'}</p>
              </div>
              <div className="text-right">
                <p className="text-xs uppercase tracking-wide text-ledger-muted">Due Now</p>
                <p className="font-display text-xl font-semibold text-ledger-rust">
                  {feeStatus ? formatCurrency(feeStatus.balance) : <LoadingBlock label="" />}
                </p>
                {selectedLedger && upcomingTotal > 0 && (
                  <p className="text-xs text-ledger-muted">Total outstanding (incl. upcoming): {formatCurrency(totalOutstanding)}</p>
                )}
              </div>
            </div>
            {outstandingCharges.length ? (
              <div className="mt-4 space-y-4 text-sm text-ledger-muted">
                <div>
                  <p className="font-semibold text-ledger-ink">Due charges</p>
                  <p className="text-xs">Breakdown of what is due to date by fee type. Upcoming charges can be paid in advance.</p>
                </div>
                <div className="grid gap-2">
                  {orderedDueTypes.map((type) => (
                    <div key={type} className="flex items-center justify-between gap-3">
                      <span>{type}</span>
                      <span className="font-mono">{formatCurrency(dueByType[type])}</span>
                    </div>
                  ))}
                </div>
                <div className="border-t border-ledger-line pt-3 space-y-1 text-sm text-ledger-ink">
                  <div className="flex items-center justify-between gap-3">
                    <span className="font-medium">Due now</span>
                    <span className="font-mono">{formatCurrency(dueNowTotal)}</span>
                  </div>
                  <div className="flex items-center justify-between gap-3 text-ledger-muted">
                    <span>Upcoming (not yet due)</span>
                    <span className="font-mono">{formatCurrency(upcomingTotal)}</span>
                  </div>
                  <div className="flex items-center justify-between gap-3">
                    <span className="font-medium">Total outstanding</span>
                    <span className="font-mono">{formatCurrency(totalOutstanding)}</span>
                  </div>
                </div>
              </div>
            ) : (
              <p className="mt-3 text-sm text-ledger-muted">No outstanding charges found for this student.</p>
            )}
          </div>
        )}

        <div className="grid grid-cols-2 gap-4">
          <div>
            <label className="field-label">Amount Received</label>
            <input type="number" step="0.01" className="field-input" {...register('amountReceived')} />
            {errors.amountReceived && <p className="text-xs text-ledger-rust mt-1">{errors.amountReceived.message}</p>}
            {exceedsOutstanding ? (
              <p className="text-xs text-ledger-rust mt-1">Exceeds total outstanding of {formatCurrency(totalOutstanding)}.</p>
            ) : advanceAmount > 0 ? (
              <p className="text-xs text-ledger-muted mt-1">{formatCurrency(advanceAmount)} will be applied in advance to upcoming charges.</p>
            ) : null}
          </div>
          {canGiveConcession && (
            <div>
              <label className="field-label">Concession</label>
              <input type="number" step="0.01" className="field-input" {...register('concessionGiven')} />
            </div>
          )}
        </div>

        <div>
          <label className="field-label">Payment Mode</label>
          <Controller
            control={control}
            name="mode"
            render={({ field }) => (
              <select {...field} className="field-input">
                <option value="Cash">Cash</option>
                <option value="UPI">UPI</option>
                <option value="Cheque">Cheque</option>
                <option value="Bank Transfer">Bank Transfer</option>
              </select>
            )}
          />
        </div>

        <div>
          <label className="field-label">Remarks (optional)</label>
          <input className="field-input" {...register('remarks')} placeholder="e.g. part payment, July dues" />
        </div>

        {apiErrors && <ValidationSummary errors={apiErrors} />}

        <button type="submit" disabled={isSubmitting || mutation.isPending || !studentId} className="btn-gold w-full">
          {isSubmitting || mutation.isPending ? 'Recording…' : 'Collect Fee & Generate Receipt'}
        </button>
        <p className="text-xs text-ledger-muted text-center">
          Applies FIFO against the oldest outstanding charges first — tuition, transport, exam fee, and extra charges are settled automatically in due-date order.
        </p>
      </form>
    </div>
  )
}
