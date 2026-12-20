import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { useAuth } from '@/context/AuthContext'
import { feeStructuresApi, schoolsApi, studentsApi, usersApi } from '@/api'
import { RoleGuard } from '@/components/common/Guards'
import { LoadingBlock, EmptyState } from '@/components/common/States'
import { useConfirm } from '@/components/common/ConfirmDialog'
import { getErrorMessage } from '@/lib/errors'
import { isSuperAdmin, schoolIdForRequest, useTenantKey } from '@/lib/tenant'
import { setupStatusFor } from '@/lib/schoolSetup'
import type { AppUser, FeeStructure, School } from '@/types'

/**
 * SuperAdmin: every school (add / edit / delete) and the classes of any school.
 * Admin ("My School"): only their own school's details and classes; no school list, picker, add or delete.
 * Staff: no access (route guard + the guard below).
 */
export function SchoolsPage() {
  return (
    <RoleGuard roles={['SuperAdmin', 'Admin']}>
      <SchoolsContent />
    </RoleGuard>
  )
}

function SchoolsContent() {
  const { user, refreshUser } = useAuth()
  const superAdmin = isSuperAdmin(user)
  const queryClient = useQueryClient()
  const tenantKey = useTenantKey()
  const [editingId, setEditingId] = useState<string | null>(null)
  const [name, setName] = useState('')
  const [address, setAddress] = useState('')
  const [directorName, setDirectorName] = useState('')
  const [directorPhone, setDirectorPhone] = useState('')
  const [principalName, setPrincipalName] = useState('')
  const [principalPhone, setPrincipalPhone] = useState('')
  const [location, setLocation] = useState('')
  const [email, setEmail] = useState('')
  const [academicYearStartMonth, setAcademicYearStartMonth] = useState(4)
  const [currentAcademicYear, setCurrentAcademicYear] = useState('')
  const [status, setStatus] = useState<'Active' | 'Suspended'>('Active')
  const [receiptPrefix, setReceiptPrefix] = useState('')

  const { data: allSchools, isLoading } = useQuery({ queryKey: ['schools', tenantKey], queryFn: schoolsApi.list })
  // The API returns only the Admin's own school; never render another one even if it didn't.
  const schools = superAdmin ? allSchools : allSchools?.filter((school) => !!user?.schoolId && school.id === user.schoolId)
  const { data: classes } = useQuery({ queryKey: ['classes', tenantKey], queryFn: studentsApi.classes })
  // SuperAdmin: which schools still need setting up (no classes, a class without fee structure, or no Admin).
  const { data: feeStructures } = useQuery({ queryKey: ['fee-structures', tenantKey], queryFn: feeStructuresApi.list, enabled: superAdmin })
  const { data: users } = useQuery({ queryKey: ['users', tenantKey], queryFn: usersApi.list, enabled: superAdmin })
  const setupStatusKnown = superAdmin && Array.isArray(classes) && Array.isArray(feeStructures) && Array.isArray(users)
  const setupIncomplete = (schoolId: string) =>
    setupStatusKnown && !setupStatusFor(schoolId, { classes, feeStructures: feeStructures as FeeStructure[], users: users as AppUser[] }).complete
  const confirm = useConfirm()

  const formState = useMemo(
    () => ({
      name,
      address,
      directorName,
      directorPhone,
      principalName,
      principalPhone,
      location,
      email,
      academicYearStartMonth,
      currentAcademicYear,
      status,
    }),
    [name, address, directorName, directorPhone, principalName, principalPhone, location, email, academicYearStartMonth, currentAcademicYear, status]
  )

  const resetForm = () => {
    setEditingId(null)
    setName('')
    setAddress('')
    setDirectorName('')
    setDirectorPhone('')
    setPrincipalName('')
    setPrincipalPhone('')
    setLocation('')
    setEmail('')
    setAcademicYearStartMonth(4)
    setCurrentAcademicYear('')
    setStatus('Active')
    setReceiptPrefix('')
  }

  const createMutation = useMutation({
    mutationFn: () => schoolsApi.create({
      name,
      address: address || undefined,
      directorName: directorName || undefined,
      directorPhone: directorPhone || undefined,
      principalName: principalName || undefined,
      principalPhone: principalPhone || undefined,
      location: location || undefined,
      email: email || undefined,
      academicYearStartMonth,
      currentAcademicYear,
      status,
      // Blank: the server uses the school's initials.
      receiptPrefix: receiptPrefix.trim() || undefined,
    }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['schools'] })
      resetForm()
      setSchoolMessage('School added successfully.')
    },
    onError: (err: unknown) => setSchoolMessage(getErrorMessage(err, 'Failed to add school.')),
  })

  const updateMutation = useMutation({
    mutationFn: () =>
      schoolsApi.update(editingId!, {
        name,
        address: address || undefined,
        directorName: directorName || undefined,
        directorPhone: directorPhone || undefined,
        principalName: principalName || undefined,
        principalPhone: principalPhone || undefined,
        location: location || undefined,
        email: email || undefined,
        academicYearStartMonth,
        currentAcademicYear,
        status,
        // Only a SuperAdmin changes the receipt prefix; an Admin's update leaves it out (unchanged).
        receiptPrefix: superAdmin ? receiptPrefix.trim() || undefined : undefined,
      }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['schools'] })
      resetForm()
      setSchoolMessage('School updated successfully.')
      // The signed-in user's school name / academic year (sidebar) come from /auth/me.
      void refreshUser()
    },
    onError: (err: unknown) => setSchoolMessage(getErrorMessage(err, 'Failed to update school.')),
  })

  const startEdit = (school: School) => {
    setEditingId(school.id)
    setName(school.name)
    setAddress(school.address ?? '')
    setDirectorName(school.directorName ?? '')
    setDirectorPhone(school.directorPhone ?? '')
    setPrincipalName(school.principalName ?? '')
    setPrincipalPhone(school.principalPhone ?? '')
    setLocation(school.location ?? '')
    setEmail(school.email ?? '')
    setAcademicYearStartMonth(school.academicYearStartMonth)
    setCurrentAcademicYear(school.currentAcademicYear)
    // Free text for the API; this form only offers Active / Suspended.
    setStatus(school.status === 'Suspended' ? 'Suspended' : 'Active')
    setReceiptPrefix(school.receiptPrefix ?? '')
  }

  const [className, setClassName] = useState('')
  const [classSortOrder, setClassSortOrder] = useState(1)
  const [selectedSchoolForClasses, setSelectedSchoolForClasses] = useState('')
  // An Admin's classes always belong to their own school.
  const classSchoolId = superAdmin ? selectedSchoolForClasses : user?.schoolId ?? ''
  const [schoolMessage, setSchoolMessage] = useState<string | null>(null)
  const [editingClassId, setEditingClassId] = useState<string | null>(null)
  const [classMessage, setClassMessage] = useState<string | null>(null)

  const resetClassForm = () => {
    setEditingClassId(null)
    setClassName('')
    setClassSortOrder(1)
    setClassMessage(null)
  }

  const createClassMutation = useMutation({
    mutationFn: () => studentsApi.createClass({
      name: className,
      sortOrder: classSortOrder,
      schoolId: schoolIdForRequest(user, selectedSchoolForClasses),
    }),
    onSuccess: () => {
      resetClassForm()
      setClassMessage('Class added successfully.')
      queryClient.invalidateQueries({ queryKey: ['classes'] })
    },
    onError: (err: unknown) => {
      setClassMessage(getErrorMessage(err, 'Failed to add class.'))
    },
  })

  const updateClassMutation = useMutation({
    mutationFn: () => studentsApi.updateClass(editingClassId!, { name: className, sortOrder: classSortOrder }),
    onSuccess: () => {
      resetClassForm()
      setClassMessage('Class updated successfully.')
      queryClient.invalidateQueries({ queryKey: ['classes'] })
    },
    onError: (err: unknown) => {
      setClassMessage(getErrorMessage(err, 'Failed to update class.'))
    },
  })

  const deleteClassMutation = useMutation({
    mutationFn: (id: string) => studentsApi.deleteClass(id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['classes'] })
      setClassMessage('Class deleted successfully.')
    },
    onError: (err: unknown) => {
      setClassMessage(getErrorMessage(err, 'Failed to delete class. It may be in use by students or fees.'))
    },
  })

  const deleteSchoolMutation = useMutation({
    mutationFn: (id: string) => schoolsApi.delete(id),
    onSuccess: () => {
      // The school's students, charges, payments, users, fees and rules are gone too: refresh every cached list.
      queryClient.invalidateQueries()
      setSchoolMessage('School deleted successfully.')
    },
    onError: (err: unknown) => {
      // 409 when the school already has payments.
      setSchoolMessage(getErrorMessage(err, 'Failed to delete school.'))
    },
  })

  const onSubmit = (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (!name.trim()) return

    const existingSchool = schools?.find(
      (s) => s.name.trim().toLowerCase() === name.trim().toLowerCase() && s.id !== editingId
    )

    if (existingSchool) {
      setSchoolMessage('A school with this name already exists.')
      return
    }

    if (editingId) {
      if (!superAdmin && editingId !== user?.schoolId) return
      updateMutation.mutate()
    } else {
      if (!superAdmin) return
      createMutation.mutate()
    }
  }

  const handleClassSubmit = async () => {
    if (!className || !classSchoolId) return

    const existingClass = classes?.find(
      (c) =>
        c.schoolId === classSchoolId &&
        c.name.trim().toLowerCase() === className.trim().toLowerCase() &&
        c.id !== editingClassId
    )

    if (existingClass) {
      setClassMessage('A class with this name already exists for the selected school.')
      return
    }

    if (editingClassId) {
      updateClassMutation.mutate()
    } else {
      createClassMutation.mutate()
    }
  }

  const startEditClass = (classroom: { id: string; name: string; sortOrder: number }) => {
    setEditingClassId(classroom.id)
    setClassName(classroom.name)
    setClassSortOrder(classroom.sortOrder)
    setClassMessage(null)
  }

  const handleDeleteClass = async (classroomId: string) => {
    const ok = await confirm('Are you sure you want to delete this class? This cannot be undone.')
    if (!ok) return
    deleteClassMutation.mutate(classroomId)
  }

  const handleDeleteSchool = async (schoolId: string) => {
    const ok = await confirm('Are you sure you want to permanently delete this school and all related records?')
    if (!ok) return
    deleteSchoolMutation.mutate(schoolId)
  }

  const isSaving = createMutation.isPending || updateMutation.isPending
  const isClassSaving = createClassMutation.isPending || updateClassMutation.isPending || deleteClassMutation.isPending

  const selectedSchoolClasses = classes?.filter((c) => c.schoolId === classSchoolId)
  // SuperAdmin always has the form (add or edit); an Admin only while editing their own school.
  const showSchoolForm = superAdmin || !!editingId

  return (
    <div className="space-y-4">
      <div className="card p-5">
        <div className="flex flex-wrap items-start gap-3">
          <div className="flex-1 min-w-0">
            <p className="font-display text-lg font-semibold text-ledger-ink">{superAdmin ? 'Schools' : 'My School'}</p>
            <p className="text-sm text-ledger-muted mt-1">
              {superAdmin ? 'Configure school profiles, academic years, and active status.' : "View and update your school's profile, academic year, and classes."}
            </p>
          </div>
          {superAdmin ? (
            <Link to="/schools/new" className="btn-gold">
              Set up new school
            </Link>
          ) : null}
        </div>
        {schoolMessage ? <p role="status" className="mt-2 text-sm text-ledger-muted">{schoolMessage}</p> : null}
      </div>

      <div className={showSchoolForm ? 'card p-5 grid grid-cols-1 lg:grid-cols-[420px_1fr] gap-6' : 'card p-5'}>
        {showSchoolForm && (
        <form className="space-y-4" onSubmit={onSubmit}>
          <div>
            <label className="field-label">School Name</label>
            <input className="field-input" value={name} onChange={(e) => setName(e.target.value)} placeholder="e.g. Rohtas Public School" />
          </div>
          <div>
            <label className="field-label">Address</label>
            <input className="field-input" value={address} onChange={(e) => setAddress(e.target.value)} placeholder="Optional address" />
          </div>
          <div>
            <label className="field-label">Director Name</label>
            <input className="field-input" value={directorName} onChange={(e) => setDirectorName(e.target.value)} placeholder="Optional" />
          </div>
          <div>
            <label className="field-label">Director Phone</label>
            <input className="field-input" value={directorPhone} onChange={(e) => setDirectorPhone(e.target.value)} placeholder="Optional" />
          </div>
          <div>
            <label className="field-label">Principal Name</label>
            <input className="field-input" value={principalName} onChange={(e) => setPrincipalName(e.target.value)} placeholder="Optional" />
          </div>
          <div>
            <label className="field-label">Principal Phone</label>
            <input className="field-input" value={principalPhone} onChange={(e) => setPrincipalPhone(e.target.value)} placeholder="Optional" />
          </div>
          <div>
            <label className="field-label">Location</label>
            <input className="field-input" value={location} onChange={(e) => setLocation(e.target.value)} placeholder="Optional" />
          </div>
          <div>
            <label className="field-label">Email</label>
            <input className="field-input" value={email} onChange={(e) => setEmail(e.target.value)} placeholder="Optional" />
          </div>
          <div>
            <label className="field-label">Academic Year Start Month</label>
            <input type="number" min={1} max={12} className="field-input" value={academicYearStartMonth} onChange={(e) => setAcademicYearStartMonth(Number(e.target.value))} />
          </div>
          <div>
            <label className="field-label">Current Academic Year</label>
            <input className="field-input" value={currentAcademicYear} onChange={(e) => setCurrentAcademicYear(e.target.value)} placeholder="e.g. 2024-25" />
          </div>
          {superAdmin ? (
            <div>
              <label className="field-label">Status</label>
              <select value={status} onChange={(e) => setStatus(e.target.value as 'Active' | 'Suspended')} className="field-input">
                <option value="Active">Active</option>
                <option value="Suspended">Suspended</option>
              </select>
            </div>
          ) : (
            <div>
              {/* Only a SuperAdmin suspends or re-activates a school; the Admin's update sends it unchanged. */}
              <span className="field-label">Status</span>
              <p className="text-sm text-ledger-ink">{status}</p>
            </div>
          )}
          {superAdmin ? (
            <div>
              <label htmlFor="school-receipt-prefix" className="field-label">Receipt Prefix</label>
              <input
                id="school-receipt-prefix"
                className="field-input"
                value={receiptPrefix}
                maxLength={6}
                onChange={(e) => setReceiptPrefix(e.target.value.toUpperCase())}
                placeholder={editingId ? 'e.g. RPS' : 'Blank: initials of the name'}
              />
              <p className="mt-1 text-xs text-ledger-muted">2–6 letters or digits, unique per school. Receipts are numbered {receiptPrefix.trim() || 'PREFIX'}-00001, -00002, …</p>
            </div>
          ) : (
            <div>
              {/* Receipt numbering is set by a SuperAdmin; the Admin's update leaves it unchanged. */}
              <span className="field-label">Receipt Prefix</span>
              <p className="text-sm text-ledger-ink" data-testid="receipt-prefix-readonly">{receiptPrefix || '—'}</p>
            </div>
          )}
          <div className="flex items-center gap-3">
            <button type="submit" disabled={!name || isSaving || (!editingId && !superAdmin)} className="btn-gold">
              {isSaving ? 'Saving…' : editingId ? 'Update School' : 'Add School'}
            </button>
            {editingId && (
              <button type="button" className="btn-secondary" onClick={resetForm}>
                Cancel
              </button>
            )}
          </div>
        </form>
        )}

        <div className="card overflow-x-auto">
          {isLoading ? (
            <LoadingBlock />
          ) : !schools?.length ? (
            <EmptyState title="No schools" hint={superAdmin ? 'Add a school to configure the system.' : 'Your school could not be loaded.'} />
          ) : (
            <table className="w-full table-ledger">
              <thead>
                <tr>
                  <th>School</th>
                  <th>Director</th>
                  <th>Principal</th>
                  <th>Start Month</th>
                  <th>Academic Year</th>
                  <th>Receipt Prefix</th>
                  <th>Status</th>
                  <th></th>
                </tr>
              </thead>
              <tbody>
                {schools.map((school) => {
                  const canEdit = superAdmin || user?.schoolId === school.id
                  return (
                    <tr key={school.id}>
                      <td>{school.name}</td>
                      <td>{school.directorName ?? '—'}</td>
                      <td>{school.principalName ?? '—'}</td>
                      <td>{school.academicYearStartMonth}</td>
                      <td>{school.currentAcademicYear}</td>
                      <td>{school.receiptPrefix ?? '—'}</td>
                      <td>{school.status}</td>
                      <td className="text-right">
                        <div className="flex justify-end gap-3">
                          {superAdmin && setupIncomplete(school.id) ? (
                            <Link to={`/schools/${school.id}/setup`} className="text-sm font-semibold text-ledger-goldDark hover:underline" aria-label={`Continue setup of ${school.name}`}>
                              Continue setup
                            </Link>
                          ) : null}
                          {canEdit ? (
                            <button type="button" className="text-sm font-semibold text-ledger-goldDark hover:underline" onClick={() => startEdit(school)}>
                              Edit
                            </button>
                          ) : null}
                          {superAdmin ? (
                            <button type="button" className="text-sm font-semibold text-ledger-rust hover:underline" onClick={() => handleDeleteSchool(school.id)}>
                              Delete
                            </button>
                          ) : null}
                        </div>
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          )}
        </div>
      </div>

      <div className="card p-5 grid grid-cols-1 lg:grid-cols-[420px_1fr] gap-6">
        <div className="space-y-4">
          <div>
            <p className="font-display text-lg font-semibold text-ledger-ink">School Classes</p>
            <p className="text-sm text-ledger-muted mt-1">
              {superAdmin ? 'Add classes under a specific school and manage class configuration per school.' : 'Add and manage the classes of your school.'}
            </p>
          </div>
          {superAdmin && (
            <div>
              <label htmlFor="classes-school" className="field-label">School</label>
              <select id="classes-school" value={selectedSchoolForClasses} onChange={(e) => setSelectedSchoolForClasses(e.target.value)} className="field-input">
                <option value="">Select a school</option>
                {schools?.map((school) => (
                  <option key={school.id} value={school.id}>
                    {school.name}
                  </option>
                ))}
              </select>
            </div>
          )}
          <div>
            <label className="field-label">Class Name</label>
            <input className="field-input" value={className} onChange={(e) => setClassName(e.target.value)} placeholder="e.g. Class 1" />
          </div>
          <div>
            <label className="field-label">Sort Order</label>
            <input type="number" min={1} className="field-input" value={classSortOrder} onChange={(e) => setClassSortOrder(Number(e.target.value))} />
          </div>
          <div className="flex items-center gap-3">
            <button type="button" disabled={!className || !classSchoolId || isClassSaving} className="btn-gold" onClick={handleClassSubmit}>
              {isClassSaving ? 'Saving…' : editingClassId ? 'Update Class' : 'Add Class'}
            </button>
            {editingClassId ? (
              <button type="button" className="btn-secondary" onClick={resetClassForm}>
                Cancel
              </button>
            ) : null}
          </div>
          {classMessage ? <p className="text-sm text-ledger-muted">{classMessage}</p> : null}
        </div>

        <div className="card overflow-x-auto">
          {classes ? (
            selectedSchoolClasses?.length ? (
              <table className="w-full table-ledger">
                <thead>
                  <tr>
                    <th>Class Name</th>
                    <th>Sort Order</th>
                    <th></th>
                  </tr>
                </thead>
                <tbody>
                  {selectedSchoolClasses.map((classroom) => (
                    <tr key={classroom.id}>
                      <td>{classroom.name}</td>
                      <td>{classroom.sortOrder}</td>
                      <td className="text-right">
                        <div className="flex justify-end gap-3">
                          <button type="button" className="text-sm font-semibold text-ledger-goldDark hover:underline" onClick={() => startEditClass(classroom)}>
                            Edit
                          </button>
                          <button type="button" className="text-sm font-semibold text-ledger-rust hover:underline" onClick={() => handleDeleteClass(classroom.id)}>
                            Delete
                          </button>
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            ) : (
              <EmptyState title="No classes" hint={superAdmin ? 'Add a class for the selected school.' : 'Add a class for your school.'} />
            )
          ) : (
            <LoadingBlock />
          )}
        </div>
      </div>
    </div>
  )
}
