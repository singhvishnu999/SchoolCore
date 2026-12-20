import { useMemo, useState, type ReactNode } from 'react'
import { useQuery, type UseQueryResult } from '@tanstack/react-query'
import { useSearchParams } from 'react-router-dom'
import { reportsApi, schoolsApi, studentsApi } from '@/api'
import { useAuth } from '@/context/AuthContext'
import { EmptyState, ErrorState, LoadingBlock } from '@/components/common/States'
import { TabPanel, Tabs } from '@/components/common/Tabs'
import { ReportView } from '@/components/reports/ReportView'
import { getErrorMessage } from '@/lib/errors'
import { exportReportToExcel } from '@/lib/reportExcel'
import {
  classDuesDocument,
  collectionSummaryDocument,
  concessionsDocument,
  dailyCollectionDocument,
  defaultersDocument,
  type ReportDocument,
} from '@/lib/reports'
import { isSuperAdmin, schoolIdForRequest, useTenantKey } from '@/lib/tenant'
import { todayIST } from '@/lib/utils'
import type { ClassRoom, Role } from '@/types'

export type ReportId = 'daily' | 'summary' | 'class-dues' | 'defaulters' | 'concessions'

const ALL: Role[] = ['SuperAdmin', 'Admin', 'Staff']
const ADMINS: Role[] = ['SuperAdmin', 'Admin']

/** Which roles may run each report (mirrors the API: Staff get the cash tally and the defaulter list). */
export const REPORTS: { id: ReportId; label: string; roles: Role[] }[] = [
  { id: 'daily', label: 'Daily Collection', roles: ALL },
  { id: 'summary', label: 'Collection Summary', roles: ADMINS },
  { id: 'class-dues', label: 'Class-wise Dues', roles: ADMINS },
  { id: 'defaulters', label: 'Defaulter List', roles: ALL },
  { id: 'concessions', label: 'Concessions', roles: ADMINS },
]

const ISO_DATE = /^\d{4}-\d{2}-\d{2}$/
const ACADEMIC_YEAR = /^\d{4}-(\d{2}|\d{4})$/

type Params = Record<string, string | undefined>

interface PanelProps {
  schoolId: string | undefined
  tenantKey: string
  params: URLSearchParams
  setParams: (updates: Params, reset?: boolean) => void
}

// ---------------------------------------------------------------------------------------------- shared pieces

function DateField({ id, label, value, onChange }: { id: string; label: string; value: string; onChange: (value: string) => void }) {
  return (
    <div>
      <label htmlFor={id} className="field-label">{label}</label>
      <input id={id} type="date" className="field-input" value={value} onChange={(e) => onChange(e.target.value)} />
    </div>
  )
}

function Filters({ children }: { children: ReactNode }) {
  return <div className="card flex flex-wrap items-end gap-3 p-4 print:hidden">{children}</div>
}

function rangeError(from: string, to: string): string | null {
  if (!ISO_DATE.test(from) || !ISO_DATE.test(to)) return 'Choose both dates.'
  if (to < from) return 'The end date must not be before the start date.'
  return null
}

/** Loading/error states, the Export Excel and Print / PDF buttons, and the report itself. */
function ReportOutput<T>({ query, build, invalid, rowAction }: {
  query: UseQueryResult<T>
  build: (data: T) => ReportDocument
  invalid?: string | null
  rowAction?: (data: T) => Parameters<typeof ReportView>[0]['rowAction']
}) {
  const [exporting, setExporting] = useState(false)
  const [exportError, setExportError] = useState<string | null>(null)
  const doc = useMemo(() => (query.data ? build(query.data) : null), [query.data, build])

  if (invalid) return <p role="alert" className="text-sm text-ledger-rust">{invalid}</p>
  if (query.isLoading) return <LoadingBlock label="Preparing report…" />
  if (query.isError) {
    return <ErrorState title="Report unavailable" hint={getErrorMessage(query.error, 'Server is unreachable. Please try again.')} onRetry={() => query.refetch()} />
  }
  if (!doc || !query.data) return null

  const exportExcel = async () => {
    setExporting(true)
    setExportError(null)
    try {
      await exportReportToExcel(doc)
    } catch (error) {
      setExportError(getErrorMessage(error, 'The Excel file could not be created.'))
    } finally {
      setExporting(false)
    }
  }

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center justify-end gap-2 print:hidden">
        {exportError ? <p role="alert" className="mr-auto text-sm text-ledger-rust">{exportError}</p> : null}
        <button type="button" className="btn-secondary" onClick={exportExcel} disabled={exporting}>
          {exporting ? 'Exporting…' : 'Export Excel'}
        </button>
        <button type="button" className="btn-gold" onClick={() => window.print()}>Print / PDF</button>
      </div>
      <ReportView doc={doc} rowAction={rowAction?.(query.data)} />
    </div>
  )
}

// ---------------------------------------------------------------------------------------------- panels

function DailyCollectionPanel({ schoolId, tenantKey, params, setParams }: PanelProps) {
  const today = todayIST()
  const from = params.get('from') ?? today
  const to = params.get('to') ?? from
  const invalid = rangeError(from, to)
  const query = useQuery({
    queryKey: ['reports', 'daily-collection', schoolId, from, to, tenantKey],
    queryFn: () => reportsApi.dailyCollection({ schoolId, from, to }),
    enabled: !invalid,
  })
  return (
    <div className="space-y-4">
      <Filters>
        <DateField id="report-from" label="From" value={from} onChange={(value) => setParams({ from: value, to: to < value ? value : to })} />
        <DateField id="report-to" label="To" value={to} onChange={(value) => setParams({ to: value })} />
        <button type="button" className="btn-secondary" onClick={() => setParams({ from: today, to: today })}>Today</button>
      </Filters>
      <ReportOutput query={query} build={dailyCollectionDocument} invalid={invalid} />
    </div>
  )
}

function CollectionSummaryPanel({ schoolId, tenantKey, params, setParams, academicYear: defaultYear }: PanelProps & { academicYear: string | undefined }) {
  const today = todayIST()
  const mode = params.get('mode') === 'range' ? 'range' : 'year'
  const academicYear = params.get('academicYear') ?? defaultYear ?? ''
  const from = params.get('from') ?? `${today.slice(0, 7)}-01`
  const to = params.get('to') ?? today
  const invalid = mode === 'year'
    ? (ACADEMIC_YEAR.test(academicYear.trim()) ? null : 'Enter an academic year like 2026-27.')
    : rangeError(from, to)
  const query = useQuery({
    queryKey: ['reports', 'collection-summary', schoolId, mode, academicYear, from, to, tenantKey],
    queryFn: () => reportsApi.collectionSummary(mode === 'year' ? { schoolId, academicYear: academicYear.trim() } : { schoolId, from, to }),
    enabled: !invalid,
  })
  return (
    <div className="space-y-4">
      <Filters>
        <div>
          <label htmlFor="summary-mode" className="field-label">Period</label>
          <select id="summary-mode" className="field-input" value={mode} onChange={(e) => setParams({ mode: e.target.value })}>
            <option value="year">Academic year</option>
            <option value="range">Date range</option>
          </select>
        </div>
        {mode === 'year' ? (
          <div>
            <label htmlFor="summary-year" className="field-label">Academic year</label>
            <input id="summary-year" className="field-input" value={academicYear} placeholder="2026-27" onChange={(e) => setParams({ academicYear: e.target.value })} />
          </div>
        ) : (
          <>
            <DateField id="report-from" label="From" value={from} onChange={(value) => setParams({ from: value })} />
            <DateField id="report-to" label="To" value={to} onChange={(value) => setParams({ to: value })} />
          </>
        )}
      </Filters>
      <ReportOutput query={query} build={collectionSummaryDocument} invalid={invalid} />
    </div>
  )
}

function ClassDuesPanel({ schoolId, tenantKey, params, setParams }: PanelProps) {
  const asOf = params.get('asOf') ?? todayIST()
  const invalid = ISO_DATE.test(asOf) ? null : 'Choose a date.'
  const query = useQuery({
    queryKey: ['reports', 'class-dues', schoolId, asOf, tenantKey],
    queryFn: () => reportsApi.classDues({ schoolId, asOf }),
    enabled: !invalid,
  })
  return (
    <div className="space-y-4">
      <Filters>
        <DateField id="report-as-of" label="Dues as of" value={asOf} onChange={(value) => setParams({ asOf: value })} />
      </Filters>
      <ReportOutput
        query={query}
        build={classDuesDocument}
        invalid={invalid}
        rowAction={(report) => ({
          section: 0,
          header: 'Students',
          render: (rowIndex) => {
            const row = report.classes[rowIndex]
            if (!row?.studentsWithDues) return null
            return (
              <button
                type="button"
                className="text-sm font-semibold text-ledger-goldDark hover:underline"
                onClick={() => setParams({ type: 'defaulters', classId: row.classId, asOf: report.asOf }, true)}
              >
                View students →
              </button>
            )
          },
        })}
      />
    </div>
  )
}

function DefaultersPanel({ schoolId, tenantKey, params, setParams, classes }: PanelProps & { classes: ClassRoom[] }) {
  const asOf = params.get('asOf') ?? todayIST()
  const classId = params.get('classId') ?? ''
  const invalid = ISO_DATE.test(asOf) ? null : 'Choose a date.'
  const query = useQuery({
    queryKey: ['reports', 'defaulters', schoolId, asOf, classId, tenantKey],
    queryFn: () => reportsApi.defaulters({ schoolId, asOf, classId: classId || undefined }),
    enabled: !invalid,
  })
  return (
    <div className="space-y-4">
      <Filters>
        <DateField id="report-as-of" label="Dues as of" value={asOf} onChange={(value) => setParams({ asOf: value })} />
        <div>
          <label htmlFor="report-class" className="field-label">Class</label>
          <select id="report-class" className="field-input" value={classId} onChange={(e) => setParams({ classId: e.target.value })}>
            <option value="">All classes</option>
            {classes.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
          </select>
        </div>
      </Filters>
      <ReportOutput query={query} build={defaultersDocument} invalid={invalid} />
    </div>
  )
}

function ConcessionsPanel({ schoolId, tenantKey, params, setParams }: PanelProps) {
  const today = todayIST()
  const from = params.get('from') ?? `${today.slice(0, 7)}-01`
  const to = params.get('to') ?? today
  const invalid = rangeError(from, to)
  const query = useQuery({
    queryKey: ['reports', 'concessions', schoolId, from, to, tenantKey],
    queryFn: () => reportsApi.concessions({ schoolId, from, to }),
    enabled: !invalid,
  })
  return (
    <div className="space-y-4">
      <Filters>
        <DateField id="report-from" label="From" value={from} onChange={(value) => setParams({ from: value })} />
        <DateField id="report-to" label="To" value={to} onChange={(value) => setParams({ to: value })} />
      </Filters>
      <ReportOutput query={query} build={concessionsDocument} invalid={invalid} />
    </div>
  )
}

// ---------------------------------------------------------------------------------------------- page

export function ReportsPage() {
  const { user } = useAuth()
  const tenantKey = useTenantKey()
  const superAdmin = isSuperAdmin(user)
  const [searchParams, setSearchParams] = useSearchParams()
  // Only a SuperAdmin picks a school; everyone else always reports on their own school.
  const [pickedSchoolId, setPickedSchoolId] = useState('')

  const available = REPORTS.filter((report) => user && report.roles.includes(user.role))
  const selected = available.find((report) => report.id === searchParams.get('type'))?.id ?? available[0]?.id

  const { data: schools } = useQuery({ queryKey: ['schools', tenantKey], queryFn: schoolsApi.list, enabled: superAdmin })
  const { data: allClasses } = useQuery({ queryKey: ['classes', tenantKey], queryFn: studentsApi.classes })
  const schoolId = schoolIdForRequest(user, pickedSchoolId)
  const ownSchoolId = superAdmin ? pickedSchoolId : user?.schoolId
  const academicYear = superAdmin ? schools?.find((s) => s.id === pickedSchoolId)?.currentAcademicYear : user?.currentAcademicYear ?? undefined
  const classes = useMemo(
    () => (allClasses ?? []).filter((c) => c.schoolId === ownSchoolId).sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name)),
    [allClasses, ownSchoolId],
  )

  const setParams = (updates: Params, reset = false) => {
    setSearchParams((current) => {
      const next = reset ? new URLSearchParams() : new URLSearchParams(current)
      if (reset && !updates.type && selected) next.set('type', selected)
      for (const [key, value] of Object.entries(updates)) {
        if (value) next.set(key, value)
        else next.delete(key)
      }
      return next
    }, { replace: true })
  }

  if (!selected) return <EmptyState title="No reports available" />

  const panelProps: PanelProps = { schoolId, tenantKey, params: searchParams, setParams }
  const needsSchool = superAdmin && !pickedSchoolId

  return (
    <div className="space-y-4">
      <div className="space-y-3 print:hidden">
        <Tabs
          idPrefix="reports"
          label="Reports"
          tabs={available.map((report) => ({ id: report.id, label: report.label }))}
          selected={selected}
          onSelect={(id) => setParams({ type: id }, true)}
        />
        {superAdmin ? (
          <div className="max-w-xs">
            <label htmlFor="report-school" className="field-label">School</label>
            <select id="report-school" className="field-input" value={pickedSchoolId} onChange={(e) => {
              setPickedSchoolId(e.target.value)
              setParams({ classId: undefined })
            }}>
              <option value="">Choose a school…</option>
              {schools?.map((school) => <option key={school.id} value={school.id}>{school.name}</option>)}
            </select>
          </div>
        ) : null}
      </div>
      <TabPanel idPrefix="reports" tab={selected}>
        {needsSchool ? (
          <EmptyState title="Choose a school" hint="Reports cover one school at a time." />
        ) : selected === 'daily' ? (
          <DailyCollectionPanel {...panelProps} />
        ) : selected === 'summary' ? (
          <CollectionSummaryPanel {...panelProps} academicYear={academicYear} />
        ) : selected === 'class-dues' ? (
          <ClassDuesPanel {...panelProps} />
        ) : selected === 'defaulters' ? (
          <DefaultersPanel {...panelProps} classes={classes} />
        ) : (
          <ConcessionsPanel {...panelProps} />
        )}
      </TabPanel>
    </div>
  )
}
