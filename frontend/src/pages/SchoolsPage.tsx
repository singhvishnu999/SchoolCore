import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/context/AuthContext'
import { schoolsApi, studentsApi } from '@/api'
import { RoleGuard } from '@/components/common/Guards'
import { LoadingBlock, EmptyState } from '@/components/common/States'
import { useConfirm } from '@/components/common/ConfirmDialog'

export function SchoolsPage() {
  const { user } = useAuth()
  const queryClient = useQueryClient()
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

  const { data: schools, isLoading } = useQuery({ queryKey: ['schools'], queryFn: schoolsApi.list })
  const { data: classes } = useQuery({ queryKey: ['classes'], queryFn: studentsApi.classes })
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
    }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['schools'] })
      resetForm()
    },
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
      }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['schools'] })
      resetForm()
    },
  })

  const startEdit = (school: { id: string; name: string; address?: string; directorName?: string; directorPhone?: string; principalName?: string; principalPhone?: string; location?: string; email?: string; academicYearStartMonth: number; currentAcademicYear: string; status: 'Active' | 'Suspended' }) => {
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
    setStatus(school.status)
  }

  const [className, setClassName] = useState('')
  const [classSortOrder, setClassSortOrder] = useState(0)
  const [selectedSchoolForClasses, setSelectedSchoolForClasses] = useState(user?.schoolId ?? '')
  const [schoolMessage, setSchoolMessage] = useState<string | null>(null)
  const [editingClassId, setEditingClassId] = useState<string | null>(null)
  const [classMessage, setClassMessage] = useState<string | null>(null)

  const resetClassForm = () => {
    setEditingClassId(null)
    setClassName('')
    setClassSortOrder(0)
    setClassMessage(null)
  }

  const createClassMutation = useMutation({
    mutationFn: () => studentsApi.createClass({
      name: className,
      sortOrder: classSortOrder,
      schoolId: selectedSchoolForClasses || undefined,
    }),
    onSuccess: () => {
      resetClassForm()
      setClassMessage('Class added successfully.')
      queryClient.invalidateQueries({ queryKey: ['classes'] })
    },
    onError: () => {
      setClassMessage('Failed to add class.')
    },
  })

  const updateClassMutation = useMutation({
    mutationFn: () => studentsApi.updateClass(editingClassId!, { name: className, sortOrder: classSortOrder }),
    onSuccess: () => {
      resetClassForm()
      setClassMessage('Class updated successfully.')
      queryClient.invalidateQueries({ queryKey: ['classes'] })
    },
    onError: () => {
      setClassMessage('Failed to update class.')
    },
  })

  const deleteClassMutation = useMutation({
    mutationFn: (id: string) => studentsApi.deleteClass(id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['classes'] })
      setClassMessage('Class deleted successfully.')
    },
    onError: () => {
      setClassMessage('Failed to delete class. It may be in use by students or fees.')
    },
  })

  const deleteSchoolMutation = useMutation({
    mutationFn: (id: string) => schoolsApi.delete(id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['schools'] })
      queryClient.invalidateQueries({ queryKey: ['classes'] })
      setSchoolMessage('School deleted successfully.')
    },
    onError: () => {
      setSchoolMessage('Failed to delete school.')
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
      updateMutation.mutate()
    } else {
      if (user?.role !== 'SuperAdmin') return
      createMutation.mutate()
    }
  }

  const handleClassSubmit = async () => {
    if (!className || !selectedSchoolForClasses) return

    const existingClass = classes?.find(
      (c) =>
        c.schoolId === selectedSchoolForClasses &&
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

  const selectedSchoolClasses = classes?.filter((c) => c.schoolId === selectedSchoolForClasses)

  return (
    <RoleGuard roles={['SuperAdmin', 'Admin']}>
      <div className="space-y-4">
        <div className="card p-5">
          <p className="font-display text-lg font-semibold text-ledger-ink">Schools</p>
          <p className="text-sm text-ledger-muted mt-1">Configure school profiles, academic years, and active status.</p>
          {schoolMessage ? <p className="mt-2 text-sm text-ledger-muted">{schoolMessage}</p> : null}
        </div>

        <div className="card p-5 grid grid-cols-1 lg:grid-cols-[420px_1fr] gap-6">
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
            <div>
              <label className="field-label">Status</label>
              <select value={status} onChange={(e) => setStatus(e.target.value as 'Active' | 'Suspended')} className="field-input">
                <option value="Active">Active</option>
                <option value="Suspended">Suspended</option>
              </select>
            </div>
            <div className="flex items-center gap-3">
              <button type="submit" disabled={!name || isSaving || (!editingId && user?.role !== 'SuperAdmin')} className="btn-gold">
                {isSaving ? 'Saving…' : editingId ? 'Update School' : 'Add School'}
              </button>
              {editingId && (
                <button type="button" className="btn-secondary" onClick={resetForm}>
                  Cancel
                </button>
              )}
            </div>
          </form>

          <div className="card overflow-x-auto">
            {isLoading ? (
              <LoadingBlock />
            ) : !schools?.length ? (
              <EmptyState title="No schools" hint="Add a school to configure the system." />
            ) : (
              <table className="w-full table-ledger">
                <thead>
                  <tr>
                    <th>School</th>
                    <th>Director</th>
                    <th>Principal</th>
                    <th>Start Month</th>
                    <th>Academic Year</th>
                    <th>Status</th>
                    <th></th>
                  </tr>
                </thead>
                <tbody>
                  {schools.map((school) => {
                    const canEdit = user?.role === 'SuperAdmin' || user?.schoolId === school.id
                    return (
                      <tr key={school.id}>
                        <td>{school.name}</td>
                        <td>{school.directorName ?? '—'}</td>
                        <td>{school.principalName ?? '—'}</td>
                        <td>{school.academicYearStartMonth}</td>
                        <td>{school.currentAcademicYear}</td>
                        <td>{school.status}</td>
                        <td className="text-right">
                          <div className="flex justify-end gap-3">
                            {canEdit ? (
                              <button type="button" className="text-sm font-semibold text-ledger-goldDark hover:underline" onClick={() => startEdit(school)}>
                                Edit
                              </button>
                            ) : (
                              <span className="text-sm text-ledger-muted">No access</span>
                            )}
                            {user?.role === 'SuperAdmin' ? (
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
              <p className="text-sm text-ledger-muted mt-1">Add classes under a specific school and manage class configuration per school.</p>
            </div>
            <div>
              <label className="field-label">School</label>
              <select value={selectedSchoolForClasses} onChange={(e) => setSelectedSchoolForClasses(e.target.value)} className="field-input">
                <option value="">Select a school</option>
                {schools?.map((school) => (
                  <option key={school.id} value={school.id}>
                    {school.name}
                  </option>
                ))}
              </select>
            </div>
            <div>
              <label className="field-label">Class Name</label>
              <input className="field-input" value={className} onChange={(e) => setClassName(e.target.value)} placeholder="e.g. Class 1" />
            </div>
            <div>
              <label className="field-label">Sort Order</label>
              <input type="number" min={0} className="field-input" value={classSortOrder} onChange={(e) => setClassSortOrder(Number(e.target.value))} />
            </div>
            <div className="flex items-center gap-3">
              <button type="button" disabled={!className || !selectedSchoolForClasses || isClassSaving} className="btn-gold" onClick={handleClassSubmit}>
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
                <EmptyState title="No classes" hint="Add a class for the selected school." />
              )
            ) : (
              <LoadingBlock />
            )}
          </div>
        </div>
      </div>
    </RoleGuard>
  )
}
