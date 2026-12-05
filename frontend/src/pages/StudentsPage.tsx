import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/context/AuthContext'
import { useConfirm } from '@/components/common/ConfirmDialog'
import ValidationSummary from '@/components/common/ValidationSummary'
import { Link } from 'react-router-dom'
import { studentsApi, transportFeesApi, feeStructuresApi, schoolsApi } from '@/api'
import { ErrorState, LoadingBlock, EmptyState } from '@/components/common/States'
import { StampBadge } from '@/components/common/StampBadge'

export function StudentsPage() {
  const { user } = useAuth()
  const [search, setSearch] = useState('')
  const [classId, setClassId] = useState('')
  const [showCreate, setShowCreate] = useState(false)
  const [admissionNo, setAdmissionNo] = useState(0)
  const [name, setName] = useState('')
  const [selectedClassId, setSelectedClassId] = useState('')
  const [transportOpted, setTransportOpted] = useState(false)
  const [transportArea, setTransportArea] = useState('')
  const [admissionFee, setAdmissionFee] = useState(0)
  const [previousSchool, setPreviousSchool] = useState('')
  const [tcNumber, setTcNumber] = useState('')
  const [birthCertificateSubmitted, setBirthCertificateSubmitted] = useState(false)
  const [aadhaarSubmitted, setAadhaarSubmitted] = useState(false)
  const [remarks, setRemarks] = useState('')
  const [dob, setDob] = useState('')
  const [fatherName, setFatherName] = useState('')
  const [motherName, setMotherName] = useState('')
  const [gender, setGender] = useState('')
  const [address, setAddress] = useState('')
  const [village, setVillage] = useState('')
  const [contactNo, setContactNo] = useState('')
  const [admissionDate, setAdmissionDate] = useState('')
  const [status, setStatus] = useState('Active')
  const [schoolId, setSchoolId] = useState(user?.schoolId ?? '')

  const queryClient = useQueryClient()
  const confirm = useConfirm()
  const { data: classes } = useQuery({ queryKey: ['classes'], queryFn: studentsApi.classes })
  const { data: transportationFees } = useQuery({ queryKey: ['transport-fees'], queryFn: transportFeesApi.list })
  const { data: feeStructures } = useQuery({ queryKey: ['fee-structures'], queryFn: feeStructuresApi.list })
  const { data: schools } = useQuery({ queryKey: ['schools'], queryFn: schoolsApi.list })
  const filteredClasses = user?.role === 'SuperAdmin'
    ? classes?.filter((c) => !schoolId || c.schoolId === schoolId)
    : classes?.filter((c) => c.schoolId === user?.schoolId)
  const { data: students, isLoading, isError, error, refetch } = useQuery({
    queryKey: ['students', { search, classId, schoolId }],
    queryFn: () => studentsApi.list({ search: search || undefined, classId: classId || undefined, schoolId: user?.role === 'SuperAdmin' ? schoolId || undefined : undefined }),
  })

  // GET /students ignores the schoolId query param (it scopes only by the caller's claim), so a
  // SuperAdmin's school filter must be applied client-side.
  const visibleStudents = user?.role === 'SuperAdmin' && schoolId
    ? students?.filter((s: { schoolId: string }) => s.schoolId === schoolId)
    : students

  const selectedTransport = transportationFees?.find((f) => f.area === transportArea)
  const selectedFeeStructure = feeStructures?.find((f) => f.classId === selectedClassId)

  const createMutation = useMutation({
    mutationFn: () => {
      const selectedClass = classes?.find((c) => c.id === selectedClassId)
      return studentsApi.create({
        admissionNo,
        name,
        classId: selectedClassId,
        className: selectedClass?.name ?? '',
        transportOpted,
        transportArea: transportOpted ? transportArea : undefined,
        admissionFee: admissionFee || undefined,
        previousSchool: previousSchool || undefined,
        tcNumber: tcNumber || undefined,
        birthCertificateSubmitted,
        aadhaarSubmitted,
        remarks: remarks || undefined,
        dob: dob || undefined,
        fatherName: fatherName || undefined,
        motherName: motherName || undefined,
        gender: gender || undefined,
        address: address || undefined,
        village: village || undefined,
        contactNo: contactNo || undefined,
        admissionDate: admissionDate || undefined,
        status,
        schoolId: user?.role === 'Admin' ? undefined : schoolId || undefined,
      })
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['students'] })
      setAdmissionNo(0)
      setName('')
      setSelectedClassId('')
      setTransportOpted(false)
      setTransportArea('')
      setAdmissionFee(0)
      setPreviousSchool('')
      setTcNumber('')
      setBirthCertificateSubmitted(false)
      setAadhaarSubmitted(false)
      setRemarks('')
      setDob('')
      setFatherName('')
      setMotherName('')
      setGender('')
      setAddress('')
      setVillage('')
      setContactNo('')
      setAdmissionDate('')
      setStatus('Active')
      setShowCreate(false)
    },
    onError: (err: any) => {
      const parse = (e: any) => {
        if (!e) return ['Request failed']
        if (e.validation) {
          const arr: string[] = []
          Object.values(e.validation).forEach((v: any) => { if (Array.isArray(v)) arr.push(...v.map(String)) })
          return arr
        }
        if (e.problem) return [e.problem.title ?? String(e.problem.detail) ?? 'Request failed']
        if (e.response?.data?.errors) {
          const arr: string[] = []
          Object.values(e.response.data.errors).forEach((v: any) => { if (Array.isArray(v)) arr.push(...v.map(String)) })
          return arr
        }
        return [e.message ?? 'Request failed']
      }
      setApiErrors(parse(err))
    }
  })

  const [apiErrors, setApiErrors] = useState<string[] | null>(null)
  const [message, setMessage] = useState<string | null>(null)

  const deleteStudentMutation = useMutation({
    mutationFn: (id: string) => studentsApi.delete(id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['students'] })
      setMessage('Student deleted successfully.')
    },
    onError: () => {
      setApiErrors(['Failed to delete student.'])
    },
  })

  const handleDeleteStudent = async (id: string) => {
    const ok = await confirm('Permanently delete this student? This action cannot be undone.')
    if (!ok) return
    deleteStudentMutation.mutate(id)
  }

  return (
    <div className="space-y-4">
      <div className="flex flex-col gap-3 sm:flex-row sm:items-end justify-between">
        <div>
          <p className="text-sm text-ledger-muted">Search the student directory by name, class, or admission number.</p>
        </div>
        <div className="flex items-center gap-3">
          <button onClick={() => setShowCreate((value) => !value)} className="btn-primary">
            {showCreate ? 'Cancel' : '+ Add Student'}
          </button>
          <Link to="/students/import" className="btn-secondary">Import</Link>
        </div>
      </div>

      {showCreate && (
        <div className="card p-5 grid gap-4 lg:grid-cols-[1fr_340px]">
          <div className="space-y-4">
            <div>
              <label className="field-label">Admission Number</label>
              <input
                type="number"
                className="field-input"
                value={admissionNo}
                onChange={(e) => setAdmissionNo(Number(e.target.value))}
              />
            </div>
            <div>
              <label className="field-label">Student Name</label>
              <input className="field-input" value={name} onChange={(e) => setName(e.target.value)} />
            </div>
            {user?.role === 'SuperAdmin' && (
              <div>
                <label className="field-label">School</label>
                <select
                  className="field-input"
                  value={schoolId}
                  onChange={(e) => {
                    setSchoolId(e.target.value)
                    setSelectedClassId('')
                  }}
                >
                  <option value="">All schools</option>
                  {schools?.map((school) => (
                    <option key={school.id} value={school.id}>{school.name}</option>
                  ))}
                </select>
              </div>
            )}
            <div>
              <label className="field-label">Class</label>
              <select className="field-input" value={selectedClassId} onChange={(e) => setSelectedClassId(e.target.value)}>
                <option value="">Select class</option>
                {filteredClasses?.map((c) => (
                  <option key={c.id} value={c.id}>{c.name}</option>
                ))}
              </select>
            </div>
            <div>
              <label className="field-label">Date of Birth</label>
              <input type="date" className="field-input" value={dob} onChange={(e) => setDob(e.target.value)} />
            </div>
            <div>
              <label className="field-label">Father's Name</label>
              <input className="field-input" value={fatherName} onChange={(e) => setFatherName(e.target.value)} />
            </div>
            <div>
              <label className="field-label">Mother's Name</label>
              <input className="field-input" value={motherName} onChange={(e) => setMotherName(e.target.value)} />
            </div>
            <div>
              <label className="field-label">Gender</label>
              <select className="field-input" value={gender} onChange={(e) => setGender(e.target.value)}>
                <option value="">Select gender</option>
                <option value="Male">Male</option>
                <option value="Female">Female</option>
                <option value="Other">Other</option>
              </select>
            </div>
            <div>
              <label className="field-label">Address</label>
              <input className="field-input" value={address} onChange={(e) => setAddress(e.target.value)} />
            </div>
            <div>
              <label className="field-label">Contact No.</label>
              <input className="field-input" value={contactNo} onChange={(e) => setContactNo(e.target.value)} />
            </div>
            <div>
              <label className="field-label">Village</label>
              <input className="field-input" value={village} onChange={(e) => setVillage(e.target.value)} />
            </div>
            <div>
              <label className="field-label">Admission Date</label>
              <input type="date" className="field-input" value={admissionDate} onChange={(e) => setAdmissionDate(e.target.value)} />
            </div>
          </div>

          <div className="space-y-4">
            <div>
              <label className="field-label">Previous School</label>
              <input className="field-input" value={previousSchool} onChange={(e) => setPreviousSchool(e.target.value)} />
            </div>
            <div>
              <label className="field-label">TC Number</label>
              <input className="field-input" value={tcNumber} onChange={(e) => setTcNumber(e.target.value)} />
            </div>
            <div>
              <label className="field-label">Admission Fee</label>
              <input
                type="number"
                className="field-input"
                value={admissionFee}
                onChange={(e) => setAdmissionFee(Number(e.target.value))}
              />
            </div>
            <div className="flex items-center gap-3">
              <input
                id="birthCertificateSubmitted"
                type="checkbox"
                checked={birthCertificateSubmitted}
                onChange={(e) => setBirthCertificateSubmitted(e.target.checked)}
                className="rounded border-ledger-line"
              />
              <label htmlFor="birthCertificateSubmitted" className="text-sm text-ledger-ink">Birth certificate submitted</label>
            </div>
            <div className="flex items-center gap-3">
              <input
                id="aadhaarSubmitted"
                type="checkbox"
                checked={aadhaarSubmitted}
                onChange={(e) => setAadhaarSubmitted(e.target.checked)}
                className="rounded border-ledger-line"
              />
              <label htmlFor="aadhaarSubmitted" className="text-sm text-ledger-ink">Aadhaar submitted</label>
            </div>
            <div>
              <label className="field-label">Remarks</label>
              <textarea className="field-input min-h-[112px]" value={remarks} onChange={(e) => setRemarks(e.target.value)} />
            </div>
            <div className="flex items-center gap-3">
              <input
                id="transportOpted"
                type="checkbox"
                checked={transportOpted}
                onChange={(e) => setTransportOpted(e.target.checked)}
                className="rounded border-ledger-line"
              />
              <label htmlFor="transportOpted" className="text-sm text-ledger-ink">Transport opted</label>
            </div>
            {transportOpted && (
              <div>
                <label className="field-label">Transport Area</label>
                <select className="field-input" value={transportArea} onChange={(e) => setTransportArea(e.target.value)}>
                  <option value="">Select route</option>
                  {transportationFees?.map((fee) => (
                    <option key={fee.id} value={fee.area}>{fee.area}</option>
                  ))}
                </select>
                {selectedTransport && (
                  <p className="text-xs text-ledger-muted mt-2">Monthly route fee: {selectedTransport.monthlyFee.toLocaleString()}</p>
                )}
              </div>
            )}
            {selectedClassId && !selectedFeeStructure && (
              <p className="text-sm text-ledger-rust">No fee structure configured for this class. Tuition charges won't generate until a fee structure exists.</p>
            )}
            {apiErrors && <ValidationSummary errors={apiErrors} />}
            <button
              type="button"
              onClick={() => createMutation.mutate()}
              disabled={!name || !selectedClassId || admissionNo <= 0 || createMutation.isPending}
              className="btn-gold w-full"
            >
              {createMutation.isPending ? 'Saving…' : 'Create Student'}
            </button>
          </div>
        </div>
      )}

      {message && (
        <div className="rounded bg-emerald-100 border border-emerald-200 p-3 text-emerald-900">
          {message}
        </div>
      )}
      <div className="flex flex-col sm:flex-row gap-3">
        <input
          className="field-input sm:max-w-xs"
          placeholder="Search by name or admission no."
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
        {user?.role === 'SuperAdmin' && (
          <select
            className="field-input sm:max-w-[180px]"
            value={schoolId}
            onChange={(e) => {
              setSchoolId(e.target.value)
              setClassId('')
            }}
          >
            <option value="">All schools</option>
            {schools?.map((school) => (
              <option key={school.id} value={school.id}>{school.name}</option>
            ))}
          </select>
        )}
        <select className="field-input sm:max-w-[180px]" value={classId} onChange={(e) => setClassId(e.target.value)}>
          <option value="">All classes</option>
          {filteredClasses?.map((c) => (
            <option key={c.id} value={c.id}>{c.name}</option>
          ))}
        </select>
      </div>

      <div className="card overflow-x-auto">
        {isLoading ? (
          <LoadingBlock />
        ) : isError ? (
          <ErrorState title="Students unavailable" hint={error?.message ?? 'Server is unreachable. Please refresh or try again.'} onRetry={() => refetch()} />
        ) : !visibleStudents?.length ? (
          <EmptyState title="No students found" hint="Try a different search or class filter." />
        ) : (
          <table className="w-full table-ledger">
            <thead>
              <tr>
                <th>Adm. No.</th>
                <th>Name</th>
                <th>Class</th>
                <th>Village</th>
                <th>Transport</th>
                <th>Status</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              {visibleStudents.map((s) => (
                <tr key={s.id}>
                  <td className="font-mono text-ledger-muted">{s.admissionNo}</td>
                  <td className="font-medium text-ledger-ink">{s.name}</td>
                  <td>{s.className}</td>
                  <td>{s.village ?? '—'}</td>
                  <td>{s.transportOpted ? <StampBadge tone="neutral">Yes</StampBadge> : <span className="text-ledger-muted">No</span>}</td>
                  <td><StampBadge tone={s.status === 'Active' ? 'paid' : 'neutral'}>{s.status}</StampBadge></td>
                  <td className="text-right space-y-1">
                    <Link to={`/students/${s.id}`} className="text-sm font-semibold text-ledger-goldDark hover:underline">
                      View ledger →
                    </Link>
                    {(user?.role === 'Admin' || user?.role === 'SuperAdmin') && (
                      <button
                        type="button"
                        disabled={deleteStudentMutation.isPending}
                        onClick={() => handleDeleteStudent(s.id)}
                        className="text-sm font-semibold text-ledger-rust hover:underline"
                      >
                        Delete
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </div>
  )
}
