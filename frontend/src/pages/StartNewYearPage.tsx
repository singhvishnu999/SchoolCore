import { useMemo, useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { academicYearApi, schoolsApi } from '@/api'
import { useAuth } from '@/context/AuthContext'
import { EmptyState, ErrorState, LoadingBlock } from '@/components/common/States'
import { getErrorMessage } from '@/lib/errors'
import { isSuperAdmin, schoolIdForRequest, useTenantKey } from '@/lib/tenant'
import { cx, formatCurrency, formatDate } from '@/lib/utils'
import {
  ACTION_LABELS,
  ROLLOVER_ACTIONS,
  actionOf,
  buildRequest,
  defaultMapping,
  outcomeOf,
  summarize,
  type ClassMapping,
  type RolloverAction,
  type RolloverCounts,
  type RolloverPreview,
  type RolloverSummary,
  type StudentOverrides,
} from '@/lib/academicYearRollover'

type Step = 'classes' | 'students' | 'confirm'

const STEPS: { key: Step; label: string }[] = [
  { key: 'classes', label: '1. Class mapping' },
  { key: 'students', label: '2. Students' },
  { key: 'confirm', label: '3. Confirm' },
]

export function summaryText(counts: Pick<RolloverCounts, 'promoted' | 'detained' | 'graduated' | 'left' | 'oldDues'>): string {
  return `${counts.promoted} promoted, ${counts.detained} detained, ${counts.graduated} graduated, ${counts.left} marked left; ${formatCurrency(counts.oldDues)} old dues carried forward`
}

/**
 * Start new academic year: Admin (own school) or SuperAdmin (picks the school). Step 1 class mapping, step 2 per-student
 * overrides, step 3 summary + typed confirmation, then the result. Old dues are never removed.
 */
export function StartNewYearPage() {
  const { user } = useAuth()
  const superAdmin = isSuperAdmin(user)
  const tenantKey = useTenantKey()
  const [selectedSchoolId, setSelectedSchoolId] = useState('')
  const schoolId = schoolIdForRequest(user, selectedSchoolId)
  const ready = !superAdmin || !!selectedSchoolId

  const { data: schools } = useQuery({ queryKey: ['schools', tenantKey], queryFn: schoolsApi.list, enabled: superAdmin })
  const preview = useQuery({
    queryKey: ['academic-year-preview', schoolId ?? 'own', tenantKey],
    queryFn: () => academicYearApi.preview(schoolId),
    enabled: ready,
    staleTime: 0,
  })
  const history = useQuery({
    queryKey: ['academic-year-history', schoolId ?? 'own', tenantKey],
    queryFn: () => academicYearApi.history(schoolId),
    enabled: ready,
  })

  return (
    <div className="space-y-4">
      <div className="card p-5">
        <p className="font-display text-lg font-semibold text-ledger-ink">Start New Academic Year</p>
        <p className="text-sm text-ledger-muted mt-1">
          Promote students to their next class, mark students who left, and generate the new year&apos;s monthly charges.
          Unpaid dues from the old year are never removed: they stay on each student&apos;s ledger.
        </p>
        {superAdmin && (
          <div className="mt-4 max-w-sm">
            <label className="field-label" htmlFor="rollover-school">School</label>
            <select id="rollover-school" className="field-input" value={selectedSchoolId} onChange={(e) => setSelectedSchoolId(e.target.value)}>
              <option value="">Select school</option>
              {schools?.map((school) => (
                <option key={school.id} value={school.id}>{school.name} ({school.currentAcademicYear})</option>
              ))}
            </select>
          </div>
        )}
      </div>

      {!ready ? (
        <div className="card"><EmptyState title="Choose a school" hint="Pick the school whose academic year you want to start." /></div>
      ) : preview.isLoading ? (
        <div className="card"><LoadingBlock /></div>
      ) : preview.isError || !preview.data ? (
        <div className="card">
          <ErrorState title="Unable to prepare the new year" hint={getErrorMessage(preview.error, 'The preview could not be loaded.')} onRetry={() => preview.refetch()} />
        </div>
      ) : (
        // Keyed by school and year: a different school (or a finished rollover) starts the wizard afresh.
        <RolloverWizard key={`${preview.data.schoolId}:${preview.data.currentAcademicYear}`} preview={preview.data} schoolId={schoolId} />
      )}

      {ready && history.data && history.data.length > 0 && <RolloverHistory rows={history.data} />}
    </div>
  )
}

function RolloverWizard({ preview, schoolId }: { preview: RolloverPreview; schoolId: string | undefined }) {
  const queryClient = useQueryClient()
  const { refreshUser } = useAuth()
  const [step, setStep] = useState<Step>('classes')
  const [mapping, setMapping] = useState<ClassMapping>(() => defaultMapping(preview.classes))
  const [overrides, setOverrides] = useState<StudentOverrides>({})
  const [copyChargeRules, setCopyChargeRules] = useState(preview.targetYearChargeRules === 0 && preview.currentYearChargeRules > 0)
  const [result, setResult] = useState<RolloverSummary | null>(null)
  const counts = useMemo(() => summarize(preview.students, mapping, overrides), [preview.students, mapping, overrides])

  const run = useMutation({
    mutationFn: () => academicYearApi.run(buildRequest(preview, mapping, overrides, copyChargeRules, schoolId)),
    onSuccess: async (summary) => {
      setResult(summary)
      // Classes, statuses, charges, balances and the school's year all changed.
      await queryClient.invalidateQueries({ predicate: (query) => query.queryKey[0] !== 'academic-year-preview' })
      await refreshUser()
    },
  })

  if (result) return <RolloverResult result={result} />

  return (
    <div className="card p-5 space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <p className="text-sm text-ledger-ink">
          <span className="font-semibold">{preview.schoolName}</span>: {preview.currentAcademicYear} →{' '}
          <span className="font-semibold">{preview.targetAcademicYear}</span> (starts {formatDate(preview.newYearStartDate)})
        </p>
        <ol className="flex gap-2 text-xs" aria-label="Steps">
          {STEPS.map((s) => (
            <li key={s.key} aria-current={s.key === step ? 'step' : undefined}
              className={cx('rounded-full px-3 py-1', s.key === step ? 'bg-ledger-gold text-ledger-ink font-semibold' : 'bg-ledger-ink/5 text-ledger-muted')}>
              {s.label}
            </li>
          ))}
        </ol>
      </div>

      {preview.warnings.length > 0 && (
        <ul className="rounded-md border border-ledger-gold/40 bg-ledger-gold/10 p-3 text-sm text-ledger-ink space-y-1" aria-label="Warnings">
          {preview.warnings.map((warning) => <li key={warning}>⚠ {warning}</li>)}
        </ul>
      )}

      {step === 'classes' && (
        <ClassMappingStep preview={preview} mapping={mapping} onChange={setMapping}
          copyChargeRules={copyChargeRules} onCopyChargeRulesChange={setCopyChargeRules} onNext={() => setStep('students')} />
      )}
      {step === 'students' && (
        <StudentsStep preview={preview} mapping={mapping} overrides={overrides} onChange={setOverrides}
          onBack={() => setStep('classes')} onNext={() => setStep('confirm')} />
      )}
      {step === 'confirm' && (
        <ConfirmStep preview={preview} counts={counts} copyChargeRules={copyChargeRules} pending={run.isPending}
          error={run.isError ? getErrorMessage(run.error, 'The new academic year could not be started.') : null}
          onBack={() => setStep('students')} onConfirm={() => run.mutate()} />
      )}
    </div>
  )
}

function ClassMappingStep({ preview, mapping, onChange, copyChargeRules, onCopyChargeRulesChange, onNext }: {
  preview: RolloverPreview
  mapping: ClassMapping
  onChange: (mapping: ClassMapping) => void
  copyChargeRules: boolean
  onCopyChargeRulesChange: (value: boolean) => void
  onNext: () => void
}) {
  if (preview.classes.length === 0) {
    return <EmptyState title="No classes" hint="Add classes to this school first." />
  }

  return (
    <div className="space-y-4">
      <p className="text-sm text-ledger-muted">Where do the students of each class go in {preview.targetAcademicYear}? The last class leaves the school as Alumni.</p>
      <div className="overflow-x-auto">
        <table className="w-full table-ledger">
          <thead>
            <tr><th>Class ({preview.currentAcademicYear})</th><th className="text-right">Students</th><th>Moves to ({preview.targetAcademicYear})</th><th className="text-right">Monthly tuition there</th></tr>
          </thead>
          <tbody>
            {preview.classes.map((c) => {
              const target = preview.classes.find((t) => t.classId === mapping[c.classId])
              return (
                <tr key={c.classId}>
                  <td>{c.className}</td>
                  <td className="text-right font-mono">{c.studentCount}</td>
                  <td>
                    <select aria-label={`${c.className} moves to`} className="field-input" value={mapping[c.classId] ?? ''}
                      onChange={(e) => onChange({ ...mapping, [c.classId]: e.target.value })}>
                      {preview.classes.map((option) => (
                        <option key={option.classId} value={option.classId}>{option.classId === c.classId ? `${option.className} (stay)` : option.className}</option>
                      ))}
                      <option value="">Leaves school (Alumni)</option>
                    </select>
                  </td>
                  <td className="text-right font-mono">
                    {!target ? '—' : target.monthlyTuitionFee != null ? formatCurrency(target.monthlyTuitionFee) : <span className="text-ledger-rust">No fee structure</span>}
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
      {(preview.currentYearChargeRules > 0 || preview.targetYearChargeRules > 0) && (
        <label className="flex items-start gap-2 text-sm text-ledger-ink">
          <input type="checkbox" className="mt-1" checked={copyChargeRules} disabled={preview.targetYearChargeRules > 0}
            onChange={(e) => onCopyChargeRulesChange(e.target.checked)} />
          <span>
            Copy the {preview.currentYearChargeRules} charge rule(s) of {preview.currentAcademicYear} (exam fees, annual charges…) to {preview.targetAcademicYear}
            {preview.targetYearChargeRules > 0 && ` — ${preview.targetAcademicYear} already has ${preview.targetYearChargeRules} rule(s), which are used instead`}
          </span>
        </label>
      )}
      <div className="flex justify-end">
        <button type="button" className="btn-gold" onClick={onNext}>Next: students</button>
      </div>
    </div>
  )
}

function StudentsStep({ preview, mapping, overrides, onChange, onBack, onNext }: {
  preview: RolloverPreview
  mapping: ClassMapping
  overrides: StudentOverrides
  onChange: (overrides: StudentOverrides) => void
  onBack: () => void
  onNext: () => void
}) {
  const [classFilter, setClassFilter] = useState('')
  const [selected, setSelected] = useState<Set<string>>(new Set())
  const classNameOf = useMemo(() => new Map(preview.classes.map((c) => [c.classId, c.className])), [preview.classes])
  const visible = preview.students.filter((s) => !classFilter || s.classId === classFilter)
  const allVisibleSelected = visible.length > 0 && visible.every((s) => selected.has(s.studentId))

  function setAction(ids: string[], action: RolloverAction) {
    const next = { ...overrides }
    for (const id of ids) {
      if (action === 'Promote') delete next[id]
      else next[id] = action
    }
    onChange(next)
  }

  function toggle(id: string) {
    const next = new Set(selected)
    if (next.has(id)) next.delete(id)
    else next.add(id)
    setSelected(next)
  }

  function describe(studentId: string, classId: string) {
    const outcome = outcomeOf({ studentId, classId }, mapping, overrides)
    switch (outcome.kind) {
      case 'promoted': return `→ ${classNameOf.get(outcome.toClassId) ?? 'next class'}`
      case 'detained': return `Stays in ${classNameOf.get(classId) ?? 'class'}`
      case 'graduated': return 'Alumni'
      case 'left': return 'Left'
    }
  }

  const selectedIds = [...selected]

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-end gap-3">
        <div>
          <label className="field-label" htmlFor="rollover-class-filter">Class</label>
          <select id="rollover-class-filter" className="field-input" value={classFilter} onChange={(e) => { setClassFilter(e.target.value); setSelected(new Set()) }}>
            <option value="">All classes</option>
            {preview.classes.filter((c) => c.studentCount > 0).map((c) => <option key={c.classId} value={c.classId}>{c.className} ({c.studentCount})</option>)}
          </select>
        </div>
        <div className="flex flex-wrap gap-2">
          <button type="button" className="btn-secondary" disabled={selectedIds.length === 0} onClick={() => setAction(selectedIds, 'Detain')}>Detain selected</button>
          <button type="button" className="btn-secondary" disabled={selectedIds.length === 0} onClick={() => setAction(selectedIds, 'Leave')}>Mark selected Left</button>
          <button type="button" className="btn-secondary" disabled={selectedIds.length === 0} onClick={() => setAction(selectedIds, 'Promote')}>Reset selected</button>
        </div>
        <p className="text-sm text-ledger-muted ml-auto">{selectedIds.length} selected</p>
      </div>

      {preview.students.length === 0 ? (
        <EmptyState title="No active students" hint="Only the school's year changes; there is nobody to promote." />
      ) : (
        <div className="overflow-x-auto max-h-[60vh]">
          <table className="w-full table-ledger">
            <thead>
              <tr>
                <th><input type="checkbox" aria-label="Select all shown" checked={allVisibleSelected}
                  onChange={() => setSelected(allVisibleSelected ? new Set() : new Set(visible.map((s) => s.studentId)))} /></th>
                <th>Adm. No</th><th>Name</th><th>Class</th><th className="text-right">Old dues</th><th>Action</th><th>Result</th>
              </tr>
            </thead>
            <tbody>
              {visible.map((s) => (
                <tr key={s.studentId}>
                  <td><input type="checkbox" aria-label={`Select ${s.name}`} checked={selected.has(s.studentId)} onChange={() => toggle(s.studentId)} /></td>
                  <td className="font-mono">{s.admissionNo}</td>
                  <td>{s.name}{s.fatherName ? <span className="block text-xs text-ledger-muted">{s.fatherName}</span> : null}</td>
                  <td>{s.className}</td>
                  <td className={cx('text-right font-mono', s.outstandingBalance > 0 && 'text-ledger-rust')}>{formatCurrency(s.outstandingBalance)}</td>
                  <td>
                    <select aria-label={`Action for ${s.name}`} className="field-input" value={actionOf(s, overrides)}
                      onChange={(e) => setAction([s.studentId], e.target.value as RolloverAction)}>
                      {ROLLOVER_ACTIONS.map((action) => <option key={action} value={action}>{ACTION_LABELS[action]}</option>)}
                    </select>
                  </td>
                  <td className="text-sm">{describe(s.studentId, s.classId)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <div className="flex justify-between">
        <button type="button" className="btn-secondary" onClick={onBack}>Back</button>
        <button type="button" className="btn-gold" onClick={onNext}>Next: confirm</button>
      </div>
    </div>
  )
}

function ConfirmStep({ preview, counts, copyChargeRules, pending, error, onBack, onConfirm }: {
  preview: RolloverPreview
  counts: RolloverCounts
  copyChargeRules: boolean
  pending: boolean
  error: string | null
  onBack: () => void
  onConfirm: () => void
}) {
  const [typed, setTyped] = useState('')
  const confirmed = typed.trim() === preview.targetAcademicYear

  return (
    <div className="space-y-4">
      <div className="rounded-md bg-ledger-ink/5 p-4 space-y-2">
        <p className="font-semibold text-ledger-ink" data-testid="rollover-summary">{summaryText(counts)}</p>
        <ul className="text-sm text-ledger-muted list-disc pl-5 space-y-1">
          <li>The school moves from {preview.currentAcademicYear} to {preview.targetAcademicYear}.</li>
          <li>Promoted and detained students get the {preview.targetAcademicYear} monthly tuition (and transport) from {formatDate(preview.newYearStartDate)}.</li>
          <li>Graduated and Left students get no new charges. Old dues stay on every student&apos;s ledger and can still be collected.</li>
          {copyChargeRules && <li>{preview.currentYearChargeRules} charge rule(s) are copied to {preview.targetAcademicYear}.</li>}
          <li>This can only be done once for {preview.targetAcademicYear}.</li>
        </ul>
      </div>
      <div className="max-w-sm">
        <label className="field-label" htmlFor="rollover-confirm">Type <span className="font-mono">{preview.targetAcademicYear}</span> to confirm</label>
        <input id="rollover-confirm" className="field-input" value={typed} onChange={(e) => setTyped(e.target.value)} autoComplete="off" />
      </div>
      {error && <p role="alert" className="text-sm text-ledger-rust">{error}</p>}
      <div className="flex justify-between">
        <button type="button" className="btn-secondary" onClick={onBack} disabled={pending}>Back</button>
        <button type="button" className="btn-gold" disabled={!confirmed || pending} onClick={onConfirm}>
          {pending ? 'Starting…' : `Start ${preview.targetAcademicYear}`}
        </button>
      </div>
    </div>
  )
}

function RolloverResult({ result }: { result: RolloverSummary }) {
  return (
    <div className="card p-5 space-y-3" role="status">
      <p className="font-display text-lg font-semibold text-ledger-ink">Academic year {result.toYear} started</p>
      <p className="text-sm text-ledger-ink">
        {summaryText({ promoted: result.promotedCount, detained: result.detainedCount, graduated: result.graduatedCount, left: result.leftCount, oldDues: result.oldDuesCarriedForward })}.
      </p>
      <p className="text-sm text-ledger-muted">
        {result.chargesCreated} new charges generated{result.chargeRulesCopied > 0 ? `, ${result.chargeRulesCopied} charge rule(s) copied` : ''}.
      </p>
      <div className="flex gap-2">
        <Link to="/students" className="btn-gold">View students</Link>
        <Link to="/defaulters" className="btn-secondary">View dues</Link>
      </div>
    </div>
  )
}

function RolloverHistory({ rows }: { rows: RolloverSummary[] }) {
  return (
    <div className="card overflow-x-auto">
      <p className="px-5 pt-4 font-semibold text-ledger-ink">Previous year changes</p>
      <table className="w-full table-ledger">
        <thead>
          <tr><th>Year</th><th>Run on</th><th>By</th><th>Summary</th></tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.id}>
              <td>{r.fromYear} → {r.toYear}</td>
              <td>{formatDate(r.runAt)}</td>
              <td>{r.runBy}</td>
              <td className="text-sm">{summaryText({ promoted: r.promotedCount, detained: r.detainedCount, graduated: r.graduatedCount, left: r.leftCount, oldDues: r.oldDuesCarriedForward })}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
