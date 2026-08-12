import { useEffect, useState } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useForm, Controller } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { studentsApi, paymentsApi } from '@/api'
import { useAuth } from '@/context/AuthContext'
import { formatCurrency } from '@/lib/utils'
import { LoadingBlock } from '@/components/common/States'
import ValidationSummary from '@/components/common/ValidationSummary'

const schema = z.object({
  studentId: z.string().min(1, 'Select a student'),
  amountReceived: z.coerce.number().min(1, 'Enter an amount'),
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
  const preselectedId = (location.state as { studentId?: string } | null)?.studentId

  const [search, setSearch] = useState('')
  const { data: students } = useQuery({
    queryKey: ['students', { search }],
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
    queryKey: ['student', studentId],
    queryFn: () => studentsApi.get(studentId),
    enabled: !!studentId,
  })
  const { data: feeStatus } = useQuery({
    queryKey: ['student', studentId, 'fee-status'],
    queryFn: () => studentsApi.feeStatus(studentId),
    enabled: !!studentId,
  })
  const { data: selectedLedger } = useQuery({
    queryKey: ['student', studentId, 'ledger'],
    queryFn: () => studentsApi.ledger(studentId),
    enabled: !!studentId,
  })

  const allocationByChargeId = selectedLedger?.payments
    .flatMap((payment) => payment.allocations)
    .reduce((totals: Record<string, number>, allocation) => {
      totals[allocation.studentChargeId] = (totals[allocation.studentChargeId] ?? 0) + allocation.amountApplied
      return totals
    }, {} as Record<string, number>) ?? {}

  const dueCharges = selectedLedger?.charges
    .filter((charge) => charge.status === 'Active')
    .map((charge) => {
      const amountPaid = allocationByChargeId[charge.id] ?? 0
      const remaining = Math.max(0, charge.amount - amountPaid)
      return { ...charge, remaining }
    })
    .filter((charge) => charge.remaining > 0) ?? []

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
        concessionGiven: values.concessionGiven,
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

  return (
    <div className="max-w-2xl">
      <form onSubmit={handleSubmit((v) => mutation.mutate(v))} className="card p-6 space-y-5">
        <div>
          <label className="field-label">Find student</label>
          <input
            className="field-input"
            placeholder="Type name or admission number…"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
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
                <p className="text-xs uppercase tracking-wide text-ledger-muted">Total Due</p>
                <p className="font-display text-xl font-semibold text-ledger-rust">
                  {feeStatus ? formatCurrency(feeStatus.balance) : <LoadingBlock label="" />}
                </p>
              </div>
            </div>
            {dueCharges.length ? (
              <div className="mt-4 space-y-4 text-sm text-ledger-muted">
                <div>
                  <p className="font-semibold text-ledger-ink">Due charges</p>
                  <p className="text-xs">Breakdown of the selected student’s outstanding balance by fee type.</p>
                </div>
                <div className="grid gap-2">
                  {orderedDueTypes.map((type) => (
                    <div key={type} className="flex items-center justify-between gap-3">
                      <span>{type}</span>
                      <span className="font-mono">{formatCurrency(dueByType[type])}</span>
                    </div>
                  ))}
                </div>
                <div className="border-t border-ledger-line pt-3 text-sm text-ledger-ink">
                  <div className="flex items-center justify-between gap-3">
                    <span className="font-medium">Total due</span>
                    <span className="font-mono">{feeStatus ? formatCurrency(feeStatus.balance) : '-'}</span>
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
            <input type="number" step="1" className="field-input" {...register('amountReceived')} />
            {errors.amountReceived && <p className="text-xs text-ledger-rust mt-1">{errors.amountReceived.message}</p>}
          </div>
          <div>
            <label className="field-label">Concession</label>
            <input type="number" step="1" className="field-input" {...register('concessionGiven')} />
          </div>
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

        <button type="submit" disabled={isSubmitting || !studentId} className="btn-gold w-full">
          {isSubmitting ? 'Recording…' : 'Collect Fee & Generate Receipt'}
        </button>
        <p className="text-xs text-ledger-muted text-center">
          Applies FIFO against the oldest outstanding charges first — tuition, transport, exam fee, and extra charges are settled automatically in due-date order.
        </p>
      </form>
    </div>
  )
}
