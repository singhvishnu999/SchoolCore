import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { feeStructuresApi, schoolsApi, studentsApi, transportFeesApi, usersApi } from '@/api'
import { RoleGuard } from '@/components/common/Guards'
import { EmptyState, ErrorState, LoadingBlock } from '@/components/common/States'
import { AdminStep } from '@/components/schoolSetup/AdminStep'
import { ClassesStep } from '@/components/schoolSetup/ClassesStep'
import { FeesStep } from '@/components/schoolSetup/FeesStep'
import { SchoolStep } from '@/components/schoolSetup/SchoolStep'
import { SummaryStep } from '@/components/schoolSetup/SummaryStep'
import { TransportStep } from '@/components/schoolSetup/TransportStep'
import { getErrorMessage } from '@/lib/errors'
import { firstIncompleteStep, isSetupStepKey, SETUP_STEPS, setupStatusFor, type SchoolSetupStatus, type SetupStepKey } from '@/lib/schoolSetup'
import { useTenantKey } from '@/lib/tenant'
import type { AppUser, ClassRoom, FeeStructure, School, TransportFee } from '@/types'

/**
 * New-school setup wizard (SuperAdmin only): /schools/new creates the school, then /schools/:id/setup?step=… walks
 * through classes, fee structure, transport, the first Admin and a summary. Every step saves through the existing APIs
 * as the user goes, so a refresh (or coming back later) resumes from what the server already has.
 */
export function SchoolSetupWizardPage() {
  return (
    <RoleGuard roles={['SuperAdmin']}>
      <SchoolSetupWizard />
    </RoleGuard>
  )
}

const asArray = <T,>(value: unknown): T[] => (Array.isArray(value) ? (value as T[]) : [])

function stepState(key: SetupStepKey, status: SchoolSetupStatus | null, classCount: number): { label: string; done: boolean } {
  if (!status) return { label: key === 'school' ? 'To do' : '', done: false }
  switch (key) {
    case 'school':
      return { label: 'Done', done: true }
    case 'classes':
      return status.classes ? { label: `Done (${classCount})`, done: true } : { label: 'To do', done: false }
    case 'fees':
      return status.fees
        ? { label: 'Done', done: true }
        : { label: status.classesWithoutFees.length < classCount ? `${classCount - status.classesWithoutFees.length} of ${classCount}` : 'To do', done: false }
    case 'transport':
      return status.transport ? { label: 'Done', done: true } : { label: 'Optional', done: false }
    case 'admin':
      return status.admin ? { label: 'Done', done: true } : { label: 'To do', done: false }
    default:
      return { label: '', done: status.complete }
  }
}

function Stepper({
  current,
  status,
  classCount,
  onSelect,
}: {
  current: SetupStepKey
  status: SchoolSetupStatus | null
  classCount: number
  onSelect?: (step: SetupStepKey) => void
}) {
  return (
    <nav aria-label="Setup steps">
      <ol className="grid grid-cols-2 gap-2 sm:grid-cols-3 lg:grid-cols-6">
        {SETUP_STEPS.map((step, index) => {
          const state = stepState(step.key, status, classCount)
          const isCurrent = step.key === current
          return (
            <li key={step.key}>
              <button
                type="button"
                aria-current={isCurrent ? 'step' : undefined}
                disabled={!onSelect}
                onClick={() => onSelect?.(step.key)}
                className={`w-full rounded border px-3 py-2 text-left text-sm transition ${
                  isCurrent ? 'border-ledger-gold bg-ledger-gold/10' : 'border-ledger-line hover:border-ledger-gold'
                } disabled:cursor-default disabled:opacity-70`}
              >
                <span className="block font-semibold text-ledger-ink">
                  {index + 1}. {step.label}
                </span>
                {state.label ? (
                  <span data-testid={`step-status-${step.key}`} className={`block text-xs ${state.done ? 'text-ledger-moss' : 'text-ledger-muted'}`}>
                    {state.label}
                  </span>
                ) : null}
              </button>
            </li>
          )
        })}
      </ol>
    </nav>
  )
}

function SchoolSetupWizard() {
  const { id } = useParams<{ id: string }>()
  const navigate = useNavigate()
  const [searchParams, setSearchParams] = useSearchParams()
  const queryClient = useQueryClient()
  const tenantKey = useTenantKey()
  const resuming = !!id

  const schoolsQuery = useQuery({ queryKey: ['schools', tenantKey], queryFn: schoolsApi.list })
  const classesQuery = useQuery({ queryKey: ['classes', tenantKey], queryFn: studentsApi.classes, enabled: resuming })
  const feesQuery = useQuery({ queryKey: ['fee-structures', tenantKey], queryFn: feeStructuresApi.list, enabled: resuming })
  const transportQuery = useQuery({ queryKey: ['transport-fees', tenantKey], queryFn: transportFeesApi.list, enabled: resuming })
  const usersQuery = useQuery({ queryKey: ['users', tenantKey], queryFn: usersApi.list, enabled: resuming })

  const allSchools = asArray<School>(schoolsQuery.data)
  const queries = resuming ? [schoolsQuery, classesQuery, feesQuery, transportQuery, usersQuery] : [schoolsQuery]
  const failed = queries.find((q) => q.isError)
  const loading = queries.some((q) => q.isPending)

  /** Waits until the given lists are refetched, so the next step starts from what the server has. */
  const refresh = (...keys: string[]) => Promise.all(keys.map((key) => queryClient.invalidateQueries({ queryKey: [key] })))

  const header = (title: string) => (
    <div className="card p-5 flex flex-wrap items-center gap-3">
      <div className="flex-1 min-w-0">
        <h1 className="font-display text-lg font-semibold text-ledger-ink">{title}</h1>
        <p className="mt-1 text-sm text-ledger-muted">Each step is saved as you go. You can leave and continue later from the Schools page.</p>
      </div>
      <Link to="/schools" className="text-sm font-semibold text-ledger-goldDark hover:underline">
        Back to schools
      </Link>
    </div>
  )

  if (failed) {
    return <ErrorState title="Unable to load the school setup" hint={getErrorMessage(failed.error, 'Please try again.')} onRetry={() => queries.forEach((q) => void q.refetch())} />
  }
  if (loading) return <LoadingBlock />

  if (!resuming) {
    return (
      <div className="space-y-4">
        {header('Set up a new school')}
        <div className="card p-5 space-y-5">
          <Stepper current="school" status={null} classCount={0} />
          <SchoolStep
            allSchools={allSchools}
            onSaved={async (saved) => {
              await refresh('schools')
              navigate(`/schools/${saved.id}/setup?step=classes`, { replace: true })
            }}
          />
        </div>
      </div>
    )
  }

  const school = allSchools.find((s) => s.id === id)
  if (!school) {
    return (
      <div className="card">
        <EmptyState title="School not found" hint="It may have been deleted. Go back to the Schools page." />
      </div>
    )
  }

  const classes = asArray<ClassRoom>(classesQuery.data).filter((c) => c.schoolId === school.id)
  const feeStructures = asArray<FeeStructure>(feesQuery.data).filter((f) => f.schoolId === school.id)
  const transportFees = asArray<TransportFee>(transportQuery.data).filter((t) => t.schoolId === school.id)
  const users = asArray<AppUser>(usersQuery.data)
  const status = setupStatusFor(school.id, { classes, feeStructures, transportFees, users })

  const stepParam = searchParams.get('step')
  const current: SetupStepKey = isSetupStepKey(stepParam) ? stepParam : firstIncompleteStep(status)
  const goTo = (step: SetupStepKey) => setSearchParams({ step })
  const index = SETUP_STEPS.findIndex((s) => s.key === current)
  const back = () => goTo(SETUP_STEPS[Math.max(0, index - 1)].key)
  const next = () => goTo(SETUP_STEPS[Math.min(SETUP_STEPS.length - 1, index + 1)].key)

  return (
    <div className="space-y-4">
      {header(`Setting up ${school.name}`)}
      <div className="card p-5 space-y-5">
        <Stepper current={current} status={status} classCount={classes.length} onSelect={goTo} />
        {current === 'school' ? (
          <SchoolStep
            school={school}
            allSchools={allSchools}
            onSaved={async () => {
              await refresh('schools')
              next()
            }}
          />
        ) : current === 'classes' ? (
          <ClassesStep
            schoolId={school.id}
            classes={classes}
            onBack={back}
            onSaved={async () => {
              await refresh('classes')
              next()
            }}
          />
        ) : current === 'fees' ? (
          <FeesStep
            schoolId={school.id}
            classes={classes}
            feeStructures={feeStructures}
            onBack={back}
            onSaved={async () => {
              await refresh('fee-structures')
              next()
            }}
          />
        ) : current === 'transport' ? (
          <TransportStep
            schoolId={school.id}
            transportFees={transportFees}
            onBack={back}
            onSkip={next}
            onSaved={async () => {
              await refresh('transport-fees')
              next()
            }}
          />
        ) : current === 'admin' ? (
          <AdminStep
            schoolId={school.id}
            schoolName={school.name}
            admins={status.admins}
            onBack={back}
            onSkip={next}
            onSaved={async () => {
              await refresh('users')
              next()
            }}
          />
        ) : (
          <SummaryStep school={school} classes={classes} feeStructures={feeStructures} transportFees={transportFees} status={status} onBack={back} />
        )}
      </div>
    </div>
  )
}
