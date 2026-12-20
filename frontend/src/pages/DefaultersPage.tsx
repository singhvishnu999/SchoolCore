import { useCallback, useEffect, useMemo, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { dashboardsApi, schoolsApi, studentsApi } from '@/api'
import { ErrorState, LoadingBlock, EmptyState } from '@/components/common/States'
import { ReminderLetters, type ReminderLetter } from '@/components/reminders/ReminderLetters'
import { ReminderTemplateEditor } from '@/components/reminders/ReminderTemplateEditor'
import { useAuth } from '@/context/AuthContext'
import { formatCurrency, todayIST } from '@/lib/utils'
import {
  buildWhatsAppLink,
  fillReminderTemplate,
  getReminderTemplate,
  normalizeIndianMobile,
  reminderValues,
  type ReminderSchool,
} from '@/lib/reminders'
import type { DefaulterRow, School } from '@/types'
import { useTenantKey } from '@/lib/tenant'

const INVALID_NUMBER_HINT = 'No valid 10-digit Indian mobile number (starting 6-9) on record. Update the contact number to send on WhatsApp.'

export function DefaultersPage() {
  const tenantKey = useTenantKey()
  const queryClient = useQueryClient()
  const { user } = useAuth()
  const canEditTemplate = user?.role === 'Admin' || user?.role === 'SuperAdmin'
  const { data, isLoading, isError, error, refetch } = useQuery<DefaulterRow[]>({ queryKey: ['dashboard', 'defaulters', tenantKey], queryFn: dashboardsApi.defaulters })
  // School name/phone for the message and the letterhead (every role may read its own school; a SuperAdmin gets all).
  const { data: schools } = useQuery<School[]>({ queryKey: ['schools', tenantKey], queryFn: schoolsApi.list })
  const [classFilter, setClassFilter] = useState('')
  const [selected, setSelected] = useState<Set<string>>(() => new Set())
  const [copiedId, setCopiedId] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const [editingTemplate, setEditingTemplate] = useState(false)
  const [templateVersion, setTemplateVersion] = useState(0)
  const [paper, setPaper] = useState<'A4' | 'A5'>('A5')
  const [printing, setPrinting] = useState<ReminderLetter[] | null>(null)
  const asOf = todayIST()

  const classNames = useMemo(() => Array.from(new Set(data?.map((d) => d.className) ?? [])) as string[], [data])
  const filtered = useMemo(
    () => (classFilter ? data?.filter((d) => d.className === classFilter) : data),
    [data, classFilter],
  )
  const totalOutstanding = useMemo(() => filtered?.reduce((sum, d) => sum + d.balance, 0) ?? 0, [filtered])

  const schoolById = useMemo(() => new Map<string, ReminderSchool>((schools ?? []).map((s) => [s.id, s])), [schools])
  const schoolOf = useCallback(
    (schoolId: string): ReminderSchool | undefined =>
      schoolById.get(schoolId) ?? (user?.schoolId === schoolId && user.schoolName ? { id: schoolId, name: user.schoolName } : undefined),
    [schoolById, user],
  )

  // Re-read the stored templates whenever the Admin saves a new one (templateVersion changes).
  const templateOf = useMemo(() => {
    void templateVersion
    return (schoolId: string) => getReminderTemplate(schoolId)
  }, [templateVersion])
  const messageFor = useCallback(
    (row: DefaulterRow) => fillReminderTemplate(templateOf(row.schoolId), reminderValues(row, schoolOf(row.schoolId), asOf)),
    [templateOf, schoolOf, asOf],
  )

  const record = useCallback((studentId: string, channel: 'WhatsApp' | 'Letter') =>
    studentsApi.recordReminder(studentId, channel).then(
      () => queryClient.invalidateQueries({ queryKey: ['audit-log'] }),
      () => setNotice('The reminder was sent, but it could not be recorded in the student history.'),
    ), [queryClient])

  const copy = async (row: DefaulterRow) => {
    try {
      await navigator.clipboard.writeText(messageFor(row))
      setCopiedId(row.studentId)
      window.setTimeout(() => setCopiedId((id) => (id === row.studentId ? null : id)), 2000)
    } catch {
      setNotice('Could not copy: your browser blocked the clipboard.')
    }
  }

  // Selection is kept to students still in the current view.
  const visibleIds = useMemo(() => new Set(filtered?.map((d) => d.studentId) ?? []), [filtered])
  const selectedRows = useMemo(() => filtered?.filter((d) => selected.has(d.studentId)) ?? [], [filtered, selected])
  const allSelected = !!filtered?.length && filtered.every((d) => selected.has(d.studentId))
  const toggle = (id: string) => setSelected((current) => {
    const next = new Set(current)
    if (next.has(id)) next.delete(id)
    else next.add(id)
    return next
  })
  const toggleAll = () => setSelected(allSelected ? new Set() : new Set(visibleIds))

  const printLetters = () => {
    if (!selectedRows.length) return
    setPrinting(selectedRows.map((row) => ({
      studentId: row.studentId,
      admissionNo: row.admissionNo,
      studentName: row.name,
      className: row.className,
      fatherName: row.fatherName,
      school: schoolOf(row.schoolId),
      message: messageFor(row),
    })))
  }

  // Print once the letters are in the DOM, then remove them and record one "Letter" reminder per student.
  useEffect(() => {
    if (!printing) return
    const timer = window.setTimeout(() => {
      window.print()
      const printed = printing
      setPrinting(null)
      void Promise.all(printed.map((letter) => record(letter.studentId, 'Letter')))
    }, 50)
    return () => window.clearTimeout(timer)
  }, [printing, record])

  if (isLoading) return <LoadingBlock />
  if (isError) return <ErrorState title="Defaulters unavailable" hint={error?.message ?? 'Server is unreachable. Please refresh or try again.'} onRetry={() => refetch()} />

  const templateSchools = (schools ?? []).filter((s) => data?.some((d) => d.schoolId === s.id) || s.id === user?.schoolId)
  const editorSchools = templateSchools.length ? templateSchools : (user?.schoolId ? [{ id: user.schoolId, name: user.schoolName ?? 'My school' }] : [])
  const sampleRow = (schoolId: string) => data?.find((d) => d.schoolId === schoolId)
  const sample = (schoolId: string) => reminderValues(
    sampleRow(schoolId) ?? { name: 'Aarav Kumar', className: 'Class 5', balance: 2500, fatherName: 'Raj Kumar' },
    schoolOf(schoolId) ?? editorSchools.find((s) => s.id === schoolId),
    asOf,
  )

  return (
    <div className="space-y-4">
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3">
        <select className="field-input sm:max-w-[200px]" value={classFilter} onChange={(e) => setClassFilter(e.target.value)} aria-label="Class">
          <option value="">All classes</option>
          {classNames.map((c) => <option key={c} value={c}>{c}</option>)}
        </select>
        <p className="text-sm text-ledger-muted">
          <span className="font-semibold text-ledger-rust">{filtered?.length ?? 0}</span> students ·{' '}
          <span className="font-semibold text-ledger-rust">{formatCurrency(totalOutstanding)}</span> due to date
        </p>
      </div>

      {!!filtered?.length && (
        <div className="flex flex-wrap items-center gap-2 text-sm">
          <button type="button" className="btn-gold" onClick={printLetters} disabled={!selectedRows.length}>
            Print reminder letters{selectedRows.length ? ` (${selectedRows.length})` : ''}
          </button>
          <label className="flex items-center gap-1 text-ledger-muted">
            Paper
            <select className="field-input w-auto py-1" value={paper} onChange={(e) => setPaper(e.target.value as 'A4' | 'A5')} aria-label="Paper size">
              <option value="A5">A5</option>
              <option value="A4">A4</option>
            </select>
          </label>
          {canEditTemplate && editorSchools.length > 0 && (
            <button type="button" className="btn-secondary" onClick={() => setEditingTemplate(true)}>Edit reminder message</button>
          )}
        </div>
      )}

      {notice && (
        <p role="status" className="rounded-md border border-ledger-line bg-ledger-paper px-3 py-2 text-sm text-ledger-rust">
          {notice} <button type="button" className="ml-2 underline" onClick={() => setNotice(null)}>Dismiss</button>
        </p>
      )}

      <div className="card overflow-x-auto">
        {!filtered?.length ? (
          <EmptyState title="No defaulters in this view" hint="Everyone in this class is paid up." />
        ) : (
          <table className="w-full table-ledger">
            <thead>
              <tr>
                <th className="w-8"><input type="checkbox" checked={allSelected} onChange={toggleAll} aria-label="Select all students" /></th>
                <th>Adm. No.</th><th>Name</th><th>Class</th><th>Contact</th><th className="text-right">Due to Date</th><th>Reminder</th><th></th>
              </tr>
            </thead>
            <tbody>
              {filtered.map((d) => {
                const mobile = normalizeIndianMobile(d.contactNo)
                return (
                  <tr key={d.studentId}>
                    <td><input type="checkbox" checked={selected.has(d.studentId)} onChange={() => toggle(d.studentId)} aria-label={`Select ${d.name}`} /></td>
                    <td className="font-mono text-ledger-muted">{d.admissionNo}</td>
                    <td className="font-medium text-ledger-ink">{d.name}</td>
                    <td>{d.className}</td>
                    <td>{d.contactNo ?? '—'}</td>
                    <td className="text-right font-mono text-ledger-rust font-semibold">{formatCurrency(d.balance)}</td>
                    <td className="whitespace-nowrap">
                      {mobile ? (
                        <a
                          href={buildWhatsAppLink(mobile, messageFor(d))}
                          target="_blank"
                          rel="noopener noreferrer"
                          onClick={() => void record(d.studentId, 'WhatsApp')}
                          className="text-sm font-semibold text-emerald-700 hover:underline"
                          aria-label={`WhatsApp reminder to ${d.name}`}
                        >
                          WhatsApp reminder
                        </a>
                      ) : (
                        <span className="cursor-not-allowed text-sm text-ledger-muted opacity-60" title={INVALID_NUMBER_HINT} aria-disabled="true" aria-label={`WhatsApp reminder to ${d.name} (unavailable: no valid mobile number)`}>
                          WhatsApp reminder
                        </span>
                      )}
                      <button type="button" onClick={() => void copy(d)} className="ml-3 text-sm text-ledger-goldDark hover:underline" aria-label={`Copy reminder message for ${d.name}`}>
                        {copiedId === d.studentId ? 'Copied ✓' : 'Copy message'}
                      </button>
                    </td>
                    <td className="text-right">
                      <Link to={`/students/${d.studentId}`} className="text-sm font-semibold text-ledger-goldDark hover:underline">
                        View →
                      </Link>
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        )}
      </div>

      {editingTemplate && (
        <ReminderTemplateEditor
          schools={editorSchools}
          initialSchoolId={editorSchools.find((s) => s.id === (filtered?.[0]?.schoolId ?? user?.schoolId))?.id ?? editorSchools[0].id}
          sample={sample}
          onClose={() => setEditingTemplate(false)}
          onSaved={() => setTemplateVersion((v) => v + 1)}
        />
      )}
      {printing && <ReminderLetters letters={printing} asOf={asOf} paper={paper} />}
    </div>
  )
}
