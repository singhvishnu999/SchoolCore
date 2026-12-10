import { useParams, Link } from 'react-router-dom'
import { useState, useEffect } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { studentsApi, chargeRulesApi, chargeTypesApi, schoolsApi, transportFeesApi } from '@/api'
import { LoadingBlock, EmptyState, ErrorState } from '@/components/common/States'
import ValidationSummary from '@/components/common/ValidationSummary'
import { formatCurrency, formatDate } from '@/lib/utils'
import { getErrorMessage, isNotFoundError } from '@/lib/errors'
import { useAuth } from '@/context/AuthContext'
import { isSuperAdmin, schoolIdForRequest, useTenantKey } from '@/lib/tenant'

export function StudentLedgerPage() {
  const { id = '' } = useParams()
  const { user } = useAuth()
  const superAdmin = isSuperAdmin(user)
  const tenantKey = useTenantKey()

  // A student of another school is a 404 from the API: these stop loading and the page shows "Student not found".
  const { data: student, isLoading: loadingStudent, isError: studentFailed, error: studentError, refetch: refetchStudent } = useQuery({
    queryKey: ['student', id, tenantKey],
    queryFn: () => studentsApi.get(id),
  })
  const { data: feeStatus } = useQuery({
    queryKey: ['student', id, 'fee-status', tenantKey],
    queryFn: () => studentsApi.feeStatus(id),
  })
  const { data: ledger, isLoading: loadingLedger } = useQuery({
    queryKey: ['student', id, 'ledger', tenantKey],
    queryFn: () => studentsApi.ledger(id),
  })
  const { data: classes } = useQuery({ queryKey: ['classes', tenantKey], queryFn: studentsApi.classes })
  const { data: transportationFees } = useQuery({ queryKey: ['transport-fees', tenantKey], queryFn: transportFeesApi.list })

  // A SuperAdmin gets every school's classes and routes: only the student's own school's are valid choices.
  const filteredClasses = student ? classes?.filter((c) => c.schoolId === student.schoolId) : classes
  const studentTransportFees = student ? transportationFees?.filter((fee) => fee.schoolId === student.schoolId) : transportationFees
  // Charge rules are Admin/SuperAdmin only (the API answers 403 to Staff).
  const canCreateRule = user?.role === 'Admin' || superAdmin

  const [editMode, setEditMode] = useState(false)
  const [editAdmissionNo, setEditAdmissionNo] = useState(0)
  const [editName, setEditName] = useState('')
  const [editClassId, setEditClassId] = useState('')
  const [editTransportOpted, setEditTransportOpted] = useState(false)
  const [editTransportArea, setEditTransportArea] = useState('')
  const [editAdmissionFee, setEditAdmissionFee] = useState(0)
  const [editPreviousSchool, setEditPreviousSchool] = useState('')
  const [editTcNumber, setEditTcNumber] = useState('')
  const [editBirthCertificateSubmitted, setEditBirthCertificateSubmitted] = useState(false)
  const [editAadhaarSubmitted, setEditAadhaarSubmitted] = useState(false)
  const [editRemarks, setEditRemarks] = useState('')
  const [editDob, setEditDob] = useState('')
  const [editFatherName, setEditFatherName] = useState('')
  const [editMotherName, setEditMotherName] = useState('')
  const [editGender, setEditGender] = useState('')
  const [editAddress, setEditAddress] = useState('')
  const [editVillage, setEditVillage] = useState('')
  const [editContactNo, setEditContactNo] = useState('')
  const [editAdmissionDate, setEditAdmissionDate] = useState('')
  const [editStatus, setEditStatus] = useState<'Active' | 'Left' | 'Alumni'>('Active')
  const [studentErrors, setStudentErrors] = useState<string[] | null>(null)

  useEffect(() => {
    if (!editMode && student) {
      setEditAdmissionNo(student.admissionNo)
      setEditName(student.name)
      setEditClassId(student.classId)
      setEditTransportOpted(student.transportOpted)
      setEditTransportArea(student.transportArea ?? '')
      setEditAdmissionFee(student.admissionFee ?? 0)
      setEditPreviousSchool(student.previousSchool ?? '')
      setEditTcNumber(student.tcNumber ?? '')
      setEditBirthCertificateSubmitted(student.birthCertificateSubmitted)
      setEditAadhaarSubmitted(student.aadhaarSubmitted)
      setEditRemarks(student.remarks ?? '')
      setEditDob(student.dob ?? '')
      setEditFatherName(student.fatherName ?? '')
      setEditMotherName(student.motherName ?? '')
      setEditGender(student.gender ?? '')
      setEditAddress(student.address ?? '')
      setEditVillage(student.village ?? '')
      setEditContactNo(student.contactNo ?? '')
      setEditAdmissionDate(student.admissionDate ?? '')
      setEditStatus(student.status)
    }
  }, [student, editMode])

  const queryClient = useQueryClient()
  const [showAddCharge, setShowAddCharge] = useState(false)
  const [chargeTypeId, setChargeTypeId] = useState('')
  const [date, setDate] = useState('')
  const [description, setDescription] = useState('')
  const [chargeRemarks, setChargeRemarks] = useState('')
  const [amount, setAmount] = useState(0)
  const [dueDate, setDueDate] = useState('')
  const [makeClassRule, setMakeClassRule] = useState(false)
  const [chargeApiErrors, setChargeApiErrors] = useState<string[] | null>(null)
  const [ruleMonthIndex, setRuleMonthIndex] = useState(1)
  const [ruleAcademicYear, setRuleAcademicYear] = useState('')
  const { data: chargeTypes } = useQuery({ queryKey: ['charge-types', tenantKey], queryFn: chargeTypesApi.list })
  // Only a SuperAdmin needs the school list (to find the student's school); others use their own school's year.
  const { data: schools } = useQuery({ queryKey: ['schools', tenantKey], queryFn: schoolsApi.list, enabled: superAdmin })
  const schoolAcademicYear = superAdmin
    ? schools?.find((school) => school.id === student?.schoolId)?.currentAcademicYear
    : user?.currentAcademicYear ?? undefined

  useEffect(() => {
    if (!schoolAcademicYear) return
    setRuleAcademicYear(schoolAcademicYear)
  }, [schoolAcademicYear])

  const addChargeMutation = useMutation({
    mutationFn: () => {
      const selected = chargeTypes?.find((t) => t.id === chargeTypeId)
      return studentsApi.addCharge(id, { chargeTypeId: chargeTypeId, chargeTypeName: selected?.name ?? 'Other', date, description, remarks: chargeRemarks, amount, dueDate, academicYear: ruleAcademicYear || schoolAcademicYear || '' })
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['student', id, 'ledger'] })
      queryClient.invalidateQueries({ queryKey: ['student', id, 'fee-status'] })
      queryClient.invalidateQueries({ queryKey: ['dashboard'] })
      setShowAddCharge(false)
      setChargeTypeId('')
      setDescription('')
      setChargeRemarks('')
      setAmount(0)
      setDueDate('')
      setChargeApiErrors(null)
    },
    onError: (err: unknown) => {
      setChargeApiErrors([getErrorMessage(err, 'Failed to add charge.')])
    }
  })

  const updateStudentMutation = useMutation({
    mutationFn: () => {
      const selectedClass = classes?.find((c) => c.id === editClassId)
      return studentsApi.update(id, {
        admissionNo: editAdmissionNo,
        name: editName,
        classId: editClassId,
        className: selectedClass?.name ?? student?.className ?? '',
        transportOpted: editTransportOpted,
        transportArea: editTransportOpted ? editTransportArea || undefined : undefined,
        admissionFee: editAdmissionFee || undefined,
        previousSchool: editPreviousSchool || undefined,
        tcNumber: editTcNumber || undefined,
        birthCertificateSubmitted: editBirthCertificateSubmitted,
        aadhaarSubmitted: editAadhaarSubmitted,
        remarks: editRemarks || undefined,
        dob: editDob || undefined,
        fatherName: editFatherName || undefined,
        motherName: editMotherName || undefined,
        gender: editGender || undefined,
        address: editAddress || undefined,
        village: editVillage || undefined,
        contactNo: editContactNo || undefined,
        admissionDate: editAdmissionDate || undefined,
        status: editStatus,
      })
    },
    onSuccess: () => {
      // Also the ledger and fee status (a class / transport change regenerates upcoming charges), the student list and
      // the dashboards (status, class and balances).
      queryClient.invalidateQueries({ queryKey: ['student', id] })
      queryClient.invalidateQueries({ queryKey: ['students'] })
      queryClient.invalidateQueries({ queryKey: ['dashboard'] })
      setEditMode(false)
      setStudentErrors(null)
    },
    onError: (err: unknown) => {
      setStudentErrors([getErrorMessage(err, 'Failed to update student.')])
    }
  })

  const [ruleError, setRuleError] = useState<string | null>(null)
  const createRuleMutation = useMutation({
    mutationFn: (payload: any) => chargeRulesApi.create(payload),
    onMutate: () => setRuleError(null),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['charge-rules'] }),
    onError: (err: unknown) => setRuleError(`Class-wide charge rule was not created: ${getErrorMessage(err, 'request failed.')}`),
  })

  if (loadingStudent || loadingLedger) return <LoadingBlock />
  if (studentFailed && !isNotFoundError(studentError)) {
    return <ErrorState title="Student unavailable" hint={getErrorMessage(studentError, 'Server is unreachable. Please try again.')} onRetry={() => refetchStudent()} />
  }
  if (!student) return <EmptyState title="Student not found" hint="It may have been removed, or it belongs to another school." />

  return (
    <div className="space-y-6">
      <div className="card p-5 flex flex-col sm:flex-row sm:items-center sm:justify-between gap-4">
        <div>
          <p className="font-display text-xl font-semibold text-ledger-ink">{student.name}</p>
          <p className="text-sm text-ledger-muted mt-0.5">
            Adm. No. {student.admissionNo} · {student.className} · {student.village ?? '—'}
          </p>
        </div>
        <div className="flex gap-3">
          <div className="text-right">
            <p className="text-xs uppercase tracking-wide text-ledger-muted">Due to Date</p>
            <p className={`font-display text-2xl font-semibold ${feeStatus && feeStatus.balance > 0 ? 'text-ledger-rust' : 'text-ledger-moss'}`}>
              {feeStatus ? formatCurrency(feeStatus.balance) : '—'}
            </p>
          </div>
          <Link to="/collect-fee" state={{ studentId: student.id }} className="btn-gold self-center">
            Collect Fee
          </Link>
          <button onClick={() => setShowAddCharge((v) => !v)} className="btn-primary self-center">{showAddCharge ? 'Cancel' : '+ Add Charge'}</button>
        </div>
      </div>

      <div className="card p-5">
        <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3 mb-4">
          <div>
            <p className="font-display text-lg font-semibold text-ledger-ink">Student details</p>
            <p className="text-sm text-ledger-muted">Use edit to update any student fields from the Student Master sheet.</p>
          </div>
          <div className="flex gap-2">
            {editMode ? (
              <button onClick={() => { setEditMode(false); setStudentErrors(null) }} className="btn-secondary">Cancel</button>
            ) : null}
            <button onClick={() => { setEditMode((value) => !value); setStudentErrors(null) }} className="btn-primary">
              {editMode ? 'Close' : 'Edit Student'}
            </button>
          </div>
        </div>
        {editMode ? (
          <div className="grid gap-4 lg:grid-cols-[1fr_320px]">
            <div className="space-y-4">
              <div>
                <label className="field-label">Admission Number</label>
                <input type="number" className="field-input" value={editAdmissionNo} onChange={(e) => setEditAdmissionNo(Number(e.target.value))} />
              </div>
              <div>
                <label className="field-label">Student Name</label>
                <input className="field-input" value={editName} onChange={(e) => setEditName(e.target.value)} />
              </div>
              <div>
                <label className="field-label">Class</label>
                <select className="field-input" value={editClassId} onChange={(e) => setEditClassId(e.target.value)}>
                  <option value="">Select class</option>
                  {filteredClasses?.map((c) => (
                    <option key={c.id} value={c.id}>{c.name}</option>
                  ))}
                </select>
              </div>
              <div>
                <label className="field-label">Date of Birth</label>
                <input type="date" className="field-input" value={editDob} onChange={(e) => setEditDob(e.target.value)} />
              </div>
              <div>
                <label className="field-label">Father's Name</label>
                <input className="field-input" value={editFatherName} onChange={(e) => setEditFatherName(e.target.value)} />
              </div>
              <div>
                <label className="field-label">Mother's Name</label>
                <input className="field-input" value={editMotherName} onChange={(e) => setEditMotherName(e.target.value)} />
              </div>
              <div>
                <label className="field-label">Gender</label>
                <select className="field-input" value={editGender} onChange={(e) => setEditGender(e.target.value)}>
                  <option value="">Select gender</option>
                  <option value="Male">Male</option>
                  <option value="Female">Female</option>
                  <option value="Other">Other</option>
                </select>
              </div>
              <div>
                <label className="field-label">Status</label>
                <select className="field-input" value={editStatus} onChange={(e) => setEditStatus(e.target.value as 'Active' | 'Left' | 'Alumni')}>
                  <option value="Active">Active</option>
                  <option value="Left">Left</option>
                  <option value="Alumni">Alumni</option>
                </select>
              </div>
            </div>

            <div className="space-y-4">
              <div>
                <label className="field-label">Address</label>
                <input className="field-input" value={editAddress} onChange={(e) => setEditAddress(e.target.value)} />
              </div>
              <div>
                <label className="field-label">Village</label>
                <input className="field-input" value={editVillage} onChange={(e) => setEditVillage(e.target.value)} />
              </div>
              <div>
                <label className="field-label">Contact No.</label>
                <input className="field-input" value={editContactNo} onChange={(e) => setEditContactNo(e.target.value)} />
              </div>
              <div>
                <label className="field-label">Admission Date</label>
                <input type="date" className="field-input" value={editAdmissionDate} onChange={(e) => setEditAdmissionDate(e.target.value)} />
              </div>
              <div>
                <label className="field-label">Previous School</label>
                <input className="field-input" value={editPreviousSchool} onChange={(e) => setEditPreviousSchool(e.target.value)} />
              </div>
              <div>
                <label className="field-label">TC Number</label>
                <input className="field-input" value={editTcNumber} onChange={(e) => setEditTcNumber(e.target.value)} />
              </div>
              <div>
                <label className="field-label">Admission Fee</label>
                <input type="number" className="field-input" value={editAdmissionFee} onChange={(e) => setEditAdmissionFee(Number(e.target.value))} />
              </div>
              <div className="flex items-center gap-3">
                <input id="editBirthCertificateSubmitted" type="checkbox" checked={editBirthCertificateSubmitted} onChange={(e) => setEditBirthCertificateSubmitted(e.target.checked)} className="rounded border-ledger-line" />
                <label htmlFor="editBirthCertificateSubmitted" className="text-sm text-ledger-ink">Birth certificate submitted</label>
              </div>
              <div className="flex items-center gap-3">
                <input id="editAadhaarSubmitted" type="checkbox" checked={editAadhaarSubmitted} onChange={(e) => setEditAadhaarSubmitted(e.target.checked)} className="rounded border-ledger-line" />
                <label htmlFor="editAadhaarSubmitted" className="text-sm text-ledger-ink">Aadhaar submitted</label>
              </div>
              <div>
                <label className="field-label">Remarks</label>
                <textarea className="field-input min-h-[112px]" value={editRemarks} onChange={(e) => setEditRemarks(e.target.value)} />
              </div>
              <div className="flex items-center gap-3">
                <input id="editTransportOpted" type="checkbox" checked={editTransportOpted} onChange={(e) => setEditTransportOpted(e.target.checked)} className="rounded border-ledger-line" />
                <label htmlFor="editTransportOpted" className="text-sm text-ledger-ink">Transport opted</label>
              </div>
              {editTransportOpted && (
                <div>
                  <label className="field-label">Transport Area</label>
                  <select className="field-input" value={editTransportArea} onChange={(e) => setEditTransportArea(e.target.value)}>
                    <option value="">Select route</option>
                    {studentTransportFees?.map((fee) => (
                      <option key={fee.id} value={fee.area}>{fee.area}</option>
                    ))}
                  </select>
                </div>
              )}
              <button
                type="button"
                onClick={() => updateStudentMutation.mutate()}
                disabled={updateStudentMutation.isPending || !editName || !editClassId}
                className="btn-gold w-full"
              >
                {updateStudentMutation.isPending ? 'Saving…' : 'Save changes'}
              </button>
              {studentErrors && <ValidationSummary errors={studentErrors} />}
            </div>
          </div>
        ) : (
          <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Admission No.</p>
              <p className="font-medium">{student.admissionNo}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Class</p>
              <p className="font-medium">{student.className}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Date of birth</p>
              <p className="font-medium">{student.dob ?? '—'}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Father's Name</p>
              <p className="font-medium">{student.fatherName ?? '—'}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Mother's Name</p>
              <p className="font-medium">{student.motherName ?? '—'}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Gender</p>
              <p className="font-medium">{student.gender ?? '—'}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Address</p>
              <p className="font-medium">{student.address ?? '—'}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Village</p>
              <p className="font-medium">{student.village ?? '—'}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Contact</p>
              <p className="font-medium">{student.contactNo ?? '—'}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Transport</p>
              <p className="font-medium">{student.transportOpted ? student.transportArea ?? 'Yes' : 'No'}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Admission Date</p>
              <p className="font-medium">{student.admissionDate ?? '—'}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Status</p>
              <p className="font-medium">{student.status}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Previous School</p>
              <p className="font-medium">{student.previousSchool ?? '—'}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">TC Number</p>
              <p className="font-medium">{student.tcNumber ?? '—'}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Admission Fee</p>
              <p className="font-medium">{student.admissionFee ? formatCurrency(student.admissionFee) : '—'}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Birth Certificate</p>
              <p className="font-medium">{student.birthCertificateSubmitted ? 'Submitted' : 'Not submitted'}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Aadhaar</p>
              <p className="font-medium">{student.aadhaarSubmitted ? 'Submitted' : 'Not submitted'}</p>
            </div>
            <div>
              <p className="text-xs uppercase tracking-wide text-ledger-muted">Remarks</p>
              <p className="font-medium">{student.remarks ?? '—'}</p>
            </div>
          </div>
        )}
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
        <div className="card overflow-x-auto">
                <p className="font-display font-semibold text-ledger-ink px-4 pt-4">Charges</p>
                {showAddCharge && (
                  <div className="p-4 border-b">
                    {/* Validation summary */}
                    {chargeApiErrors && <ValidationSummary errors={chargeApiErrors} />}
                    {ruleError && <ValidationSummary errors={[ruleError]} />}
                    <div className="grid grid-cols-1 md:grid-cols-3 gap-3">
                      <select className="field-input" value={chargeTypeId} onChange={(e) => setChargeTypeId(e.target.value)}>
                        <option value="">Select charge type…</option>
                        {chargeTypes?.map((t) => (
                          <option key={t.id} value={t.id}>{t.name}</option>
                        ))}
                      </select>
                      <input className="field-input" placeholder="Date" type="date" value={date} onChange={(e) => setDate(e.target.value)} />
                    <input className="field-input" placeholder="Amount" type="number" value={amount} onChange={(e) => setAmount(Number(e.target.value))} />
                      <input className="field-input" placeholder="Due date" type="date" value={dueDate} onChange={(e) => setDueDate(e.target.value)} />
                      <input className="field-input md:col-span-2" placeholder="Description" value={description} onChange={(e) => setDescription(e.target.value)} />
                      <input className="field-input md:col-span-2" placeholder="Remarks" value={chargeRemarks} onChange={(e) => setChargeRemarks(e.target.value)} />
                      {canCreateRule && <div className="flex items-center gap-2">
                        <input id="makeClassRule" type="checkbox" checked={makeClassRule} onChange={(e) => setMakeClassRule(e.target.checked)} className="rounded border-ledger-line" />
                        <label htmlFor="makeClassRule" className="text-sm">Also create class-wide charge rule</label>
                      </div>}
                      {canCreateRule && makeClassRule && (
                        <>
                          <input className="field-input" type="number" min={1} max={12} value={ruleMonthIndex} onChange={(e) => setRuleMonthIndex(Number(e.target.value))} />
                          <input className="field-input" value={ruleAcademicYear} onChange={(e) => setRuleAcademicYear(e.target.value)} />
                        </>
                      )}
                    </div>
                  <div className="mt-3 flex gap-2">
                    <button disabled={addChargeMutation.isPending || !chargeTypeId || amount <= 0 || !dueDate} onClick={() => {
                      addChargeMutation.mutate()
                      if (canCreateRule && makeClassRule && student) {
                        const selected = chargeTypes?.find((t) => t.id === chargeTypeId)
                        createRuleMutation.mutate({ schoolId: schoolIdForRequest(user, student.schoolId), classId: student.classId, className: student.className, chargeTypeId: chargeTypeId, chargeTypeName: selected?.name ?? 'Other', monthIndex: ruleMonthIndex, amount, mandatory: true, remarks: description, academicYear: ruleAcademicYear })
                      }
                    }} className="btn-gold">{addChargeMutation.isPending ? 'Saving…' : 'Add Charge'}</button>
                  </div>
                  </div>
                )}
                <table className="w-full table-ledger mt-2">
            <thead>
              <tr><th>Date</th><th>Due Date</th><th>Type</th><th>Remarks</th><th className="text-right">Amount</th></tr>
            </thead>
            <tbody>
              {ledger?.charges.map((c) => (
                <tr key={c.id} className={c.status === 'Voided' ? 'opacity-50' : ''}>
                  <td>{c.date ? formatDate(c.date) : '—'}</td>
                  <td>{formatDate(c.dueDate)}</td>
                  <td>{c.chargeTypeName}<span className="block text-xs text-ledger-muted">{c.description}</span></td>
                  <td>{c.remarks ?? '—'}</td>
                  <td className="text-right font-mono">{formatCurrency(c.amount)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        <div className="card overflow-x-auto">
          <p className="font-display font-semibold text-ledger-ink px-4 pt-4">Payments</p>
          <table className="w-full table-ledger mt-2">
            <thead>
              <tr><th>Date</th><th>Receipt</th><th>Mode</th><th className="text-right">Amount</th></tr>
            </thead>
            <tbody>
              {ledger?.payments.map((p) => (
                <tr key={p.id} className={p.status === 'Voided' ? 'opacity-50' : ''}>
                  <td>{formatDate(p.paymentDate)}</td>
                  <td>
                    <Link to={`/receipts/${p.id}`} className="font-mono text-ledger-goldDark hover:underline">{p.receiptNo}</Link>
                  </td>
                  <td>{p.mode}</td>
                  <td className="text-right font-mono">{formatCurrency(p.amountReceived)}</td>
                </tr>
              ))}
              {!ledger?.payments.length && (
                <tr><td colSpan={4} className="text-center text-ledger-muted py-6">No payments yet</td></tr>
              )}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  )
}
