import { useState } from 'react'
import { useParams, useSearchParams } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { studentsApi, transportFeesApi } from '@/api'
import { LoadingBlock, EmptyState, ErrorState } from '@/components/common/States'
import { TabPanel, Tabs } from '@/components/common/Tabs'
import { StudentProfileHeader } from '@/components/students/StudentProfileHeader'
import { StudentDetails } from '@/components/students/StudentDetails'
import { StudentEditForm } from '@/components/students/StudentEditForm'
import { StudentFeesTab, type StudentLedger } from '@/components/students/StudentFeesTab'
import { StudentPaymentsTab } from '@/components/students/StudentPaymentsTab'
import { StudentHistoryTab } from '@/components/students/StudentHistoryTab'
import { PROFILE_TAB_LABELS, canEditStudent, profileTabFrom, visibleProfileTabs, type ProfileTab } from '@/components/students/profileTabs'
import { getErrorMessage, isNotFoundError } from '@/lib/errors'
import { useAuth } from '@/context/AuthContext'
import { useTenantKey } from '@/lib/tenant'
import type { ClassRoom, FeeStatus, Student, TransportFee } from '@/types'

const TABS_ID = 'student-profile'

/**
 * Student profile at /students/:id: a header (who, status, balance, quick actions) and tabs Overview, Fees & Ledger,
 * Payments and History (Admin/SuperAdmin). The active tab is the `?tab=` query parameter, so links and refresh keep it.
 */
export function StudentLedgerPage() {
  const { id = '' } = useParams()
  const { user } = useAuth()
  const tenantKey = useTenantKey()
  const [searchParams, setSearchParams] = useSearchParams()
  const tab = profileTabFrom(searchParams.get('tab'), user)
  const [editing, setEditing] = useState(false)

  const selectTab = (next: ProfileTab) => {
    setSearchParams((params) => {
      const updated = new URLSearchParams(params)
      updated.set('tab', next)
      return updated
    }, { replace: true })
  }

  // A student of another school is a 404 from the API: these stop loading and the page shows "Student not found".
  const { data: student, isLoading: loadingStudent, isError: studentFailed, error: studentError, refetch: refetchStudent } = useQuery<Student>({
    queryKey: ['student', id, tenantKey],
    queryFn: () => studentsApi.get(id),
  })
  const { data: feeStatus } = useQuery<FeeStatus>({
    queryKey: ['student', id, 'fee-status', tenantKey],
    queryFn: () => studentsApi.feeStatus(id),
  })
  const { data: ledger, isLoading: loadingLedger } = useQuery<StudentLedger>({
    queryKey: ['student', id, 'ledger', tenantKey],
    queryFn: () => studentsApi.ledger(id),
  })
  const { data: classes } = useQuery<ClassRoom[]>({ queryKey: ['classes', tenantKey], queryFn: studentsApi.classes })
  const { data: transportationFees } = useQuery<TransportFee[]>({ queryKey: ['transport-fees', tenantKey], queryFn: transportFeesApi.list })

  if (loadingStudent || loadingLedger) return <LoadingBlock />
  if (studentFailed && !isNotFoundError(studentError)) {
    return <ErrorState title="Student unavailable" hint={getErrorMessage(studentError, 'Server is unreachable. Please try again.')} onRetry={() => refetchStudent()} />
  }
  if (!student) return <EmptyState title="Student not found" hint="It may have been removed, or it belongs to another school." />

  // A SuperAdmin gets every school's classes and routes: only the student's own school's are valid choices.
  const schoolClasses = classes?.filter((c) => c.schoolId === student.schoolId)
  const schoolTransportFees = transportationFees?.filter((fee) => fee.schoolId === student.schoolId)
  const canEdit = canEditStudent(user)

  return (
    <div className="space-y-6">
      <StudentProfileHeader
        student={student}
        feeStatus={feeStatus}
        canEdit={canEdit}
        onEdit={() => {
          setEditing(true)
          selectTab('overview')
        }}
      />

      <div className="space-y-4">
        <Tabs
          idPrefix={TABS_ID}
          label="Student profile"
          tabs={visibleProfileTabs(user).map((t) => ({ id: t, label: PROFILE_TAB_LABELS[t] }))}
          selected={tab}
          onSelect={selectTab}
        />

        <TabPanel idPrefix={TABS_ID} tab={tab}>
          {tab === 'overview' && (
            <div className="card p-5">
              <p className="font-display text-lg font-semibold text-ledger-ink mb-4">{editing ? 'Edit student' : 'Student details'}</p>
              {editing && canEdit ? (
                <StudentEditForm student={student} classes={schoolClasses} transportFees={schoolTransportFees} onDone={() => setEditing(false)} />
              ) : (
                <StudentDetails student={student} />
              )}
            </div>
          )}
          {tab === 'fees' && <StudentFeesTab student={student} ledger={ledger} feeStatus={feeStatus} />}
          {tab === 'payments' && <StudentPaymentsTab payments={ledger?.payments ?? []} />}
          {tab === 'history' && <StudentHistoryTab studentId={student.id} />}
        </TabPanel>
      </div>
    </div>
  )
}
