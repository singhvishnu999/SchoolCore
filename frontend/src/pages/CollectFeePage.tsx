import { useCallback, useEffect, useId, useMemo, useRef, useState, type FormEvent, type KeyboardEvent } from 'react'
import { useLocation, useNavigate, useSearchParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useForm, Controller } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { studentsApi, paymentsApi } from '@/api'
import { useAuth } from '@/context/AuthContext'
import { useTenantKey } from '@/lib/tenant'
import { useDebouncedValue } from '@/lib/useDebouncedValue'
import { getAutoPrint, setAutoPrint } from '@/lib/devicePrefs'
import { cx, formatCurrency, todayIST } from '@/lib/utils'
import { isNotFoundError } from '@/lib/errors'
import { LoadingBlock } from '@/components/common/States'
import ValidationSummary from '@/components/common/ValidationSummary'
import type { Payment, Student } from '@/types'

const schema = z.object({
  studentId: z.string().min(1, 'Select a student'),
  // Amounts are kept to paise (as by the API): a balance such as ₹1,250.50 must be payable exactly.
  amountReceived: z.coerce.number().min(0.01, 'Enter an amount'),
  concessionGiven: z.coerce.number().min(0).default(0),
  mode: z.enum(['Cash', 'UPI', 'Cheque', 'Bank Transfer']),
  remarks: z.string().optional(),
})
type FormValues = z.infer<typeof schema>

const EMPTY_FORM: FormValues = { studentId: '', amountReceived: 0, concessionGiven: 0, mode: 'Cash', remarks: '' }
const SEARCH_DEBOUNCE_MS = 250

/** True when the key press is going into a text field, so a "/" shortcut must not steal it. */
function isTypingTarget(target: EventTarget | null): boolean {
  if (!(target instanceof HTMLElement)) return false
  if (target.isContentEditable) return true
  if (target instanceof HTMLTextAreaElement || target instanceof HTMLSelectElement) return true
  if (target instanceof HTMLInputElement) return !['checkbox', 'radio', 'button', 'submit', 'reset'].includes(target.type)
  return false
}

/** "Apr 2026" for a yyyy-MM-dd(-ish) due date, read as a calendar date. */
function monthYear(date?: string): string {
  if (!date || !/^\d{4}-\d{2}-\d{2}/.test(date)) return 'No due date'
  return new Date(`${date.slice(0, 10)}T00:00:00Z`).toLocaleDateString('en-IN', { month: 'short', year: 'numeric', timeZone: 'UTC' })
}

export function CollectFeePage() {
  const location = useLocation()
  const [searchParams] = useSearchParams()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const { user } = useAuth()
  const tenantKey = useTenantKey()
  // /collect-fee?studentId=… (student profile link) or router state { studentId } (ledger "Collect Fee" button).
  const preselectedId = searchParams.get('studentId') || (location.state as { studentId?: string } | null)?.studentId || ''

  const {
    register,
    handleSubmit,
    control,
    watch,
    setValue,
    reset,
    getFieldState,
    formState: { errors, isSubmitting },
  } = useForm<FormValues>({
    resolver: zodResolver(schema),
    defaultValues: { ...EMPTY_FORM, studentId: preselectedId },
  })

  // ---------------------------------------------------------------- student search
  const searchRef = useRef<HTMLInputElement>(null)
  const amountRef = useRef<HTMLInputElement | null>(null)
  const listboxId = useId()
  const [search, setSearch] = useState('')
  const [activeIndex, setActiveIndex] = useState(0)
  const query = search.trim()
  const debouncedQuery = useDebouncedValue(query, SEARCH_DEBOUNCE_MS)
  const { data: searchData, isFetching: searchFetching } = useQuery({
    queryKey: ['students', 'search', debouncedQuery, tenantKey],
    queryFn: () => studentsApi.listPaged({ search: debouncedQuery, page: 1, pageSize: 20 }),
    enabled: debouncedQuery.length > 0,
  })
  const hasQuery = query.length > 0 && debouncedQuery.length > 0
  const results: Student[] = useMemo(() => (hasQuery ? searchData?.items ?? [] : []), [hasQuery, searchData])
  // Results match what is in the box (not an older query still on screen while typing).
  const resultsCurrent = query.length > 0 && debouncedQuery === query && !searchFetching && !!searchData
  // Enter pressed before the results for the typed text arrived: pick the first match as soon as they do.
  const [pendingEnterFor, setPendingEnterFor] = useState<string | null>(null)

  useEffect(() => setActiveIndex(0), [debouncedQuery])

  // ---------------------------------------------------------------- selected student and dues
  const studentId = watch('studentId')
  const { data: selectedStudent, error: studentError } = useQuery({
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
  // Another school's (or a deleted) student is a 404, exactly like an unknown id.
  const studentMissing = !!studentId && isNotFoundError(studentError)

  // Voided payments no longer settle anything (backend excludes them from fee-status and FIFO allocation).
  const allocationByChargeId = selectedLedger?.payments
    .filter((payment: Payment) => payment.status === 'Active')
    .flatMap((payment: Payment) => payment.allocations)
    .reduce((totals: Record<string, number>, allocation: Payment['allocations'][number]) => {
      totals[allocation.studentChargeId] = (totals[allocation.studentChargeId] ?? 0) + allocation.amountApplied
      return totals
    }, {} as Record<string, number>) ?? {}

  type OutstandingCharge = { id: string; chargeTypeName: string; amount: number; dueDate?: string; description?: string; status: string; remaining: number }
  const outstandingCharges: OutstandingCharge[] = selectedLedger?.charges
    .filter((charge: OutstandingCharge) => charge.status === 'Active')
    .map((charge: OutstandingCharge) => {
      const amountPaid = allocationByChargeId[charge.id] ?? 0
      const remaining = Math.max(0, charge.amount - amountPaid)
      return { ...charge, remaining }
    })
    .filter((charge: OutstandingCharge) => charge.remaining > 0) ?? []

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

  const dueByType = dueCharges.reduce((groups: Record<string, OutstandingCharge[]>, charge) => {
    ;(groups[charge.chargeTypeName] ??= []).push(charge)
    return groups
  }, {} as Record<string, OutstandingCharge[]>)

  const chargeTypeOrder = ['Tuition', 'Transport', 'Exam Fee', 'Uniform', 'Books', 'Other']
  const orderedDueTypes = Object.keys(dueByType).sort((a, b) => {
    const aIndex = chargeTypeOrder.indexOf(a)
    const bIndex = chargeTypeOrder.indexOf(b)
    return (aIndex === -1 ? 999 : aIndex) - (bIndex === -1 ? 999 : bIndex)
  })

  // ---------------------------------------------------------------- confirmation, saving and the result
  const [apiErrors, setApiErrors] = useState<string[] | null>(null)
  /** Values shown in the confirmation step; exactly these are posted. */
  const [pending, setPending] = useState<FormValues | null>(null)
  const [result, setResult] = useState<{ payment: Payment; studentName: string } | null>(null)
  const [autoPrint, setAutoPrintState] = useState(getAutoPrint)
  const confirmRef = useRef<HTMLButtonElement>(null)
  const printRef = useRef<HTMLButtonElement>(null)
  // Synchronous guard: mutation.isPending only updates after a re-render, so a fast double click
  // (or Enter + click) could otherwise post the same payment twice.
  const submittingRef = useRef(false)

  // Amount pre-filled with what is due now, once per selected student, unless the cashier already typed one.
  const prefilledFor = useRef<string | null>(null)
  useEffect(() => {
    if (!feeStatus || !studentId || prefilledFor.current === studentId || feeStatus.studentId !== studentId) return
    prefilledFor.current = studentId
    if (getFieldState('amountReceived').isDirty) return
    if (feeStatus.balance > 0) {
      setValue('amountReceived', feeStatus.balance)
      // If the cashier is already in the field, select the pre-filled due so typing replaces it.
      window.setTimeout(() => {
        if (amountRef.current && document.activeElement === amountRef.current) amountRef.current.select()
      }, 0)
    }
  }, [feeStatus, studentId, getFieldState, setValue])

  const focusAmount = useCallback(() => {
    amountRef.current?.focus()
    amountRef.current?.select()
  }, [])

  const selectStudent = useCallback((id: string, moveToAmount: boolean) => {
    reset({ ...EMPTY_FORM, studentId: id })
    prefilledFor.current = null
    setPending(null)
    setResult(null)
    setApiErrors(null)
    setSearch('')
    setPendingEnterFor(null)
    if (moveToAmount) {
      // The amount field is already on screen; its text is selected so typing replaces the pre-filled due.
      window.setTimeout(focusAmount, 0)
    }
  }, [reset, focusAmount])

  // A different ?studentId= / router state while the page stays mounted.
  const lastPreselected = useRef(preselectedId)
  useEffect(() => {
    if (preselectedId && preselectedId !== lastPreselected.current) selectStudent(preselectedId, true)
    lastPreselected.current = preselectedId
  }, [preselectedId, selectStudent])

  const focusSearch = useCallback(() => {
    searchRef.current?.focus()
    searchRef.current?.select()
  }, [])

  // "/" (when not typing in a field) or F2 (anywhere) jumps to the student search.
  useEffect(() => {
    const onKeyDown = (event: globalThis.KeyboardEvent) => {
      if (event.ctrlKey || event.metaKey || event.altKey) return
      if (event.key === 'F2' || (event.key === '/' && !isTypingTarget(event.target))) {
        event.preventDefault()
        focusSearch()
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [focusSearch])

  // Enter pressed early: select the first match once the results for that text are in.
  useEffect(() => {
    if (pendingEnterFor === null) return
    if (pendingEnterFor !== query) {
      setPendingEnterFor(null)
      return
    }
    if (resultsCurrent) {
      setPendingEnterFor(null)
      if (results[0]) selectStudent(results[0].id, true)
    }
  }, [pendingEnterFor, query, resultsCurrent, results, selectStudent])

  const onSearchKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    switch (event.key) {
      case 'ArrowDown':
        event.preventDefault()
        if (results.length) setActiveIndex((index) => Math.min(results.length - 1, index + 1))
        break
      case 'ArrowUp':
        event.preventDefault()
        if (results.length) setActiveIndex((index) => Math.max(0, index - 1))
        break
      case 'Enter':
        // Enter here means "pick this student", never "record the payment" for the student who is still selected.
        event.preventDefault()
        if (!query) break
        if (resultsCurrent) {
          const chosen = results[activeIndex] ?? results[0]
          if (chosen) selectStudent(chosen.id, true)
        } else {
          setPendingEnterFor(query)
        }
        break
      case 'Escape':
        if (search) {
          event.preventDefault()
          setSearch('')
          setPendingEnterFor(null)
        }
        break
    }
  }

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
    onSuccess: (payment: Payment) => {
      queryClient.invalidateQueries({ queryKey: ['student'] })
      queryClient.invalidateQueries({ queryKey: ['students'] })
      queryClient.invalidateQueries({ queryKey: ['dashboard'] })
      setApiErrors(null)
      setPending(null)
      if (autoPrint) {
        navigate(`/receipts/${payment.id}?print=1`)
        return
      }
      setResult({ payment, studentName: selectedStudent?.name ?? payment.studentName })
    },
    onError: (err: any) => {
      setPending(null)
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
    },
  })

  useEffect(() => {
    if (pending) confirmRef.current?.focus()
  }, [pending])
  useEffect(() => {
    if (result) printRef.current?.focus()
  }, [result])

  const review = handleSubmit((values) => {
    if (exceedsOutstanding) {
      // The backend rejects anything it cannot allocate; say so before posting.
      setApiErrors([`Amount${canGiveConcession ? ' plus concession' : ''} exceeds the total outstanding (${formatCurrency(totalOutstanding)}), including upcoming charges.`])
      return
    }
    setApiErrors(null)
    setPending(values)
  })

  const confirm = async () => {
    if (!pending || submittingRef.current) return
    submittingRef.current = true
    try {
      await mutation.mutateAsync(pending)
    } catch {
      // handled in onError
    } finally {
      submittingRef.current = false
    }
  }

  const onSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (submittingRef.current || mutation.isPending) return
    if (pending) void confirm()
    else void review(event)
  }

  const cancelConfirmation = () => {
    if (submittingRef.current) return
    setPending(null)
    window.setTimeout(focusAmount, 0)
  }

  const nextStudent = () => {
    reset(EMPTY_FORM)
    prefilledFor.current = null
    setPending(null)
    setResult(null)
    setApiErrors(null)
    setSearch('')
    // Drop ?studentId= / router state so the previous student is not selected again.
    if (preselectedId) navigate('/collect-fee', { replace: true, state: null })
    window.setTimeout(focusSearch, 0)
  }

  const toggleAutoPrint = (enabled: boolean) => {
    setAutoPrintState(enabled)
    setAutoPrint(enabled)
  }

  // Only the POST itself: the review step's validation (isSubmitting) must not disable the Confirm button it reveals.
  const saving = mutation.isPending
  const amountField = register('amountReceived')
  const showResults = query.length > 0 && results.length > 0
  const activeOptionId = showResults ? `${listboxId}-option-${activeIndex}` : undefined

  return (
    <div className="max-w-5xl space-y-5">
      {/* Search sits outside the payment form: Enter here can never submit a payment. */}
      <div className="card p-4 sm:p-5">
        <label htmlFor="collect-fee-student-search" className="field-label">Find student</label>
        <div className="relative">
          <input
            id="collect-fee-student-search"
            ref={searchRef}
            className="field-input"
            placeholder="Type name or admission number…"
            autoComplete="off"
            autoFocus={!preselectedId}
            role="combobox"
            aria-autocomplete="list"
            aria-expanded={showResults}
            aria-controls={listboxId}
            aria-activedescendant={activeOptionId}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            onKeyDown={onSearchKeyDown}
          />
          {showResults && (
            <ul
              id={listboxId}
              role="listbox"
              aria-label="Matching students"
              className="absolute z-20 mt-1 max-h-72 w-full overflow-y-auto rounded-md border border-ledger-line bg-white shadow-lg divide-y divide-ledger-line"
            >
              {results.map((s, index) => (
                <li
                  key={s.id}
                  id={`${listboxId}-option-${index}`}
                  role="option"
                  aria-selected={index === activeIndex}
                  // mousedown (not click) so the input keeps focus and the choice is not lost on blur.
                  onMouseDown={(e) => {
                    e.preventDefault()
                    selectStudent(s.id, true)
                  }}
                  onMouseEnter={() => setActiveIndex(index)}
                  className={cx('cursor-pointer px-3 py-2 text-sm', index === activeIndex ? 'bg-ledger-gold/20' : 'hover:bg-ledger-paperDark')}
                >
                  <span className="font-medium text-ledger-ink">{s.name}</span>
                  <span className="text-ledger-muted"> · Adm. No. {s.admissionNo} · {s.className}</span>
                  {s.fatherName && <span className="text-ledger-muted"> · Father: {s.fatherName}</span>}
                  {s.status && s.status !== 'Active' && (
                    <span className="ml-2 rounded bg-ledger-rust/10 px-1.5 py-0.5 text-xs text-ledger-rust">{s.status}</span>
                  )}
                </li>
              ))}
            </ul>
          )}
        </div>
        {query.length > 0 && resultsCurrent && results.length === 0 && (
          <p className="mt-1 text-xs text-ledger-muted">No student matches “{query}”.</p>
        )}
        <p className="mt-1.5 text-xs text-ledger-muted">
          <kbd className="font-mono">/</kbd> or <kbd className="font-mono">F2</kbd> to search · <kbd className="font-mono">↑</kbd>
          <kbd className="font-mono">↓</kbd> to choose · <kbd className="font-mono">Enter</kbd> to select · <kbd className="font-mono">Esc</kbd> to clear
        </p>
        {errors.studentId && <p className="text-xs text-ledger-rust mt-1">{errors.studentId.message}</p>}
      </div>

      <div className="grid gap-5 lg:grid-cols-[minmax(0,1fr)_minmax(0,24rem)]">
        <section aria-label="Student and dues">
          {!studentId ? (
            <div className="card p-6 text-sm text-ledger-muted">Search for a student by name or admission number to see their dues.</div>
          ) : studentMissing ? (
            <div className="card p-6 text-sm text-ledger-rust">Student not found. They may have been removed, or belong to another school.</div>
          ) : !selectedStudent ? (
            <div className="card"><LoadingBlock label="Loading student…" /></div>
          ) : (
            <div className="card p-5">
              <div className="flex flex-col sm:flex-row sm:items-start sm:justify-between gap-4">
                <div>
                  <p className="font-display text-lg font-semibold text-ledger-ink">{selectedStudent.name}</p>
                  <p className="text-xs text-ledger-muted">Adm. No. {selectedStudent.admissionNo} · {selectedStudent.className}</p>
                  <p className="text-xs text-ledger-muted">Father: {selectedStudent.fatherName ?? '—'} · Mother: {selectedStudent.motherName ?? '—'}</p>
                  {selectedStudent.contactNo && <p className="text-xs text-ledger-muted">Contact: {selectedStudent.contactNo}</p>}
                  {selectedStudent.status && selectedStudent.status !== 'Active' && (
                    <p className="mt-1 inline-block rounded bg-ledger-rust/10 px-1.5 py-0.5 text-xs text-ledger-rust">Status: {selectedStudent.status}</p>
                  )}
                </div>
                <div className="sm:text-right">
                  <p className="text-xs uppercase tracking-wide text-ledger-muted">Due Now</p>
                  <p className="font-display text-2xl font-semibold text-ledger-rust">
                    {feeStatus ? formatCurrency(feeStatus.balance) : <LoadingBlock label="" />}
                  </p>
                  {selectedLedger && upcomingTotal > 0 && (
                    <p className="text-xs text-ledger-muted">Total outstanding (incl. upcoming): {formatCurrency(totalOutstanding)}</p>
                  )}
                </div>
              </div>
              {!selectedLedger ? (
                <LoadingBlock label="Loading dues…" />
              ) : outstandingCharges.length ? (
                <div className="mt-4 space-y-4 text-sm text-ledger-muted">
                  <div>
                    <p className="font-semibold text-ledger-ink">Due charges</p>
                    <p className="text-xs">What is due to date, by fee type. Upcoming charges can be paid in advance.</p>
                  </div>
                  <div className="grid gap-2">
                    {orderedDueTypes.map((type) => (
                      <div key={type}>
                        <div className="flex items-center justify-between gap-3 text-ledger-ink">
                          <span>{type}</span>
                          <span className="font-mono">{formatCurrency(dueByType[type].reduce((sum, c) => sum + c.remaining, 0))}</span>
                        </div>
                        <ul className="mt-0.5 space-y-0.5 pl-3 text-xs">
                          {dueByType[type].map((charge) => (
                            <li key={charge.id} className="flex items-center justify-between gap-3">
                              <span>{monthYear(charge.dueDate)}</span>
                              <span className="font-mono">{formatCurrency(charge.remaining)}</span>
                            </li>
                          ))}
                        </ul>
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
        </section>

        <section aria-label="Payment">
          {result ? (
            <div className="card p-6 space-y-4" role="status" aria-live="polite">
              <div>
                <p className="text-xs uppercase tracking-wide text-ledger-moss">Payment recorded</p>
                <p className="mt-1 font-display text-2xl font-semibold text-ledger-ink">{formatCurrency(result.payment.amountReceived)}</p>
                <p className="text-sm text-ledger-muted">from {result.studentName} · {result.payment.mode}</p>
                <p className="mt-2 text-sm">Receipt No. <span className="font-mono font-semibold text-ledger-goldDark">{result.payment.receiptNo}</span></p>
              </div>
              <div className="flex flex-wrap gap-2">
                <button type="button" ref={printRef} className="btn-gold" onClick={() => navigate(`/receipts/${result.payment.id}?print=1`)}>
                  Print receipt
                </button>
                <button type="button" className="btn-secondary" onClick={nextStudent}>Next student</button>
                <button type="button" className="btn-secondary" onClick={() => navigate(`/receipts/${result.payment.id}`)}>View receipt</button>
              </div>
            </div>
          ) : (
            <form onSubmit={onSubmit} className="card p-5 space-y-4" noValidate>
              <fieldset disabled={!!pending || saving} className="space-y-4">
                <div className={cx('grid gap-4', canGiveConcession ? 'grid-cols-2' : 'grid-cols-1')}>
                  <div>
                    <label htmlFor="collect-fee-amount" className="field-label">Amount Received</label>
                    <input
                      id="collect-fee-amount"
                      type="number"
                      step="0.01"
                      min="0"
                      inputMode="decimal"
                      className="field-input font-mono text-lg"
                      autoFocus={!!preselectedId}
                      {...amountField}
                      ref={(el) => {
                        amountField.ref(el)
                        amountRef.current = el
                      }}
                    />
                    {errors.amountReceived && <p className="text-xs text-ledger-rust mt-1">{errors.amountReceived.message}</p>}
                    {exceedsOutstanding ? (
                      <p className="text-xs text-ledger-rust mt-1">Exceeds total outstanding of {formatCurrency(totalOutstanding)}.</p>
                    ) : advanceAmount > 0 ? (
                      <p className="text-xs text-ledger-muted mt-1">{formatCurrency(advanceAmount)} will be applied in advance to upcoming charges.</p>
                    ) : null}
                  </div>
                  {canGiveConcession && (
                    <div>
                      <label htmlFor="collect-fee-concession" className="field-label">Concession</label>
                      <input id="collect-fee-concession" type="number" step="0.01" min="0" className="field-input font-mono" {...register('concessionGiven')} />
                    </div>
                  )}
                </div>

                <div>
                  <label htmlFor="collect-fee-mode" className="field-label">Payment Mode</label>
                  <Controller
                    control={control}
                    name="mode"
                    render={({ field }) => (
                      <select {...field} id="collect-fee-mode" className="field-input">
                        <option value="Cash">Cash</option>
                        <option value="UPI">UPI</option>
                        <option value="Cheque">Cheque</option>
                        <option value="Bank Transfer">Bank Transfer</option>
                      </select>
                    )}
                  />
                </div>

                <div>
                  <label htmlFor="collect-fee-remarks" className="field-label">Remarks (optional)</label>
                  <input id="collect-fee-remarks" className="field-input" {...register('remarks')} placeholder="e.g. part payment, July dues, cheque no." />
                </div>
              </fieldset>

              {apiErrors && <ValidationSummary errors={apiErrors} />}

              {pending ? (
                <div
                  role="group"
                  aria-label="Confirm payment"
                  className="rounded-md border-2 border-ledger-gold bg-ledger-gold/10 p-4 space-y-3"
                  onKeyDown={(e) => {
                    if (e.key === 'Escape') {
                      e.preventDefault()
                      cancelConfirmation()
                    }
                  }}
                >
                  <p className="text-sm text-ledger-ink">
                    Collect <strong className="font-mono">{formatCurrency(pending.amountReceived)}</strong> by <strong>{pending.mode}</strong>
                    {' '}from <strong>{selectedStudent?.name ?? 'this student'}</strong>
                    {selectedStudent ? <> (Adm. No. {selectedStudent.admissionNo})</> : null}?
                  </p>
                  {canGiveConcession && Number(pending.concessionGiven) > 0 && (
                    <p className="text-sm text-ledger-ink">Concession: <strong className="font-mono">{formatCurrency(Number(pending.concessionGiven))}</strong></p>
                  )}
                  {pending.remarks && <p className="text-xs text-ledger-muted">Remarks: {pending.remarks}</p>}
                  <div className="flex gap-2">
                    <button
                      type="submit"
                      ref={confirmRef}
                      disabled={saving}
                      className="btn-gold flex-1"
                      // A held-down Enter (key repeat) from the previous step must not confirm by itself.
                      onKeyDown={(e) => { if (e.key === 'Enter' && e.repeat) e.preventDefault() }}
                    >
                      {saving ? 'Saving…' : 'Confirm & Save'}
                    </button>
                    <button type="button" className="btn-secondary" onClick={cancelConfirmation} disabled={saving}>Back (Esc)</button>
                  </div>
                </div>
              ) : (
                <button type="submit" disabled={isSubmitting || saving || !studentId || studentMissing} className="btn-gold w-full">
                  Collect Fee &amp; Generate Receipt
                </button>
              )}

              <label className="flex items-center gap-2 text-xs text-ledger-muted">
                <input type="checkbox" checked={autoPrint} onChange={(e) => toggleAutoPrint(e.target.checked)} />
                Print the receipt automatically after saving (this computer)
              </label>
              <p className="text-xs text-ledger-muted">
                Applied to the oldest outstanding charges first — tuition, transport, exam fee and extra charges are settled automatically in due-date order.
              </p>
            </form>
          )}
        </section>
      </div>
    </div>
  )
}
