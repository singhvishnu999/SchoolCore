import { useId, useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { studentsApi } from '@/api'
import ValidationSummary from '@/components/common/ValidationSummary'
import { getErrorMessage } from '@/lib/errors'
import { todayIST } from '@/lib/utils'
import type { ClassRoom, Student, TransportFee } from '@/types'

type Status = Student['status']

/** Client-side check matching the API: a date of birth cannot be after today (IST). Null when fine. */
export function dobError(dob: string, today = todayIST()): string | null {
  return dob && dob > today ? 'Date of birth cannot be in the future.' : null
}

/**
 * Edits every student field. `classes` and `transportFees` must already be limited to the student's own school.
 * Saving refreshes the student, its ledger/fee status (a class or transport change regenerates upcoming charges), the
 * student list and the dashboards.
 */
export function StudentEditForm({ student, classes, transportFees, onDone }: {
  student: Student
  classes?: ClassRoom[]
  transportFees?: TransportFee[]
  onDone: () => void
}) {
  const ids = useId()
  const [admissionNo, setAdmissionNo] = useState(student.admissionNo)
  const [name, setName] = useState(student.name)
  const [classId, setClassId] = useState(student.classId)
  const [transportOpted, setTransportOpted] = useState(student.transportOpted)
  const [transportArea, setTransportArea] = useState(student.transportArea ?? '')
  const [admissionFee, setAdmissionFee] = useState(student.admissionFee ?? 0)
  const [previousSchool, setPreviousSchool] = useState(student.previousSchool ?? '')
  const [tcNumber, setTcNumber] = useState(student.tcNumber ?? '')
  const [birthCertificateSubmitted, setBirthCertificateSubmitted] = useState(!!student.birthCertificateSubmitted)
  const [aadhaarSubmitted, setAadhaarSubmitted] = useState(!!student.aadhaarSubmitted)
  const [remarks, setRemarks] = useState(student.remarks ?? '')
  const [dob, setDob] = useState(student.dob ?? '')
  const [fatherName, setFatherName] = useState(student.fatherName ?? '')
  const [motherName, setMotherName] = useState(student.motherName ?? '')
  const [gender, setGender] = useState<string>(student.gender ?? '')
  const [address, setAddress] = useState(student.address ?? '')
  const [village, setVillage] = useState(student.village ?? '')
  const [contactNo, setContactNo] = useState(student.contactNo ?? '')
  const [admissionDate, setAdmissionDate] = useState(student.admissionDate ?? '')
  const [status, setStatus] = useState<Status>(student.status)
  const [errors, setErrors] = useState<string[] | null>(null)
  const today = todayIST()

  const queryClient = useQueryClient()
  const mutation = useMutation({
    mutationFn: () => {
      const selectedClass = classes?.find((c) => c.id === classId)
      return studentsApi.update(student.id, {
        admissionNo,
        name,
        classId,
        className: selectedClass?.name ?? student.className ?? '',
        transportOpted,
        transportArea: transportOpted ? transportArea || undefined : undefined,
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
      })
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['student', student.id] })
      queryClient.invalidateQueries({ queryKey: ['students'] })
      queryClient.invalidateQueries({ queryKey: ['dashboard'] })
      // The change is a new audit entry: the History tab and the Audit Log page must not show cached pages.
      queryClient.invalidateQueries({ queryKey: ['audit-log'] })
      setErrors(null)
      onDone()
    },
    onError: (err: unknown) => setErrors([getErrorMessage(err, 'Failed to update student.')]),
  })

  const save = () => {
    const dateProblem = dobError(dob, today)
    if (dateProblem) {
      setErrors([dateProblem])
      return
    }
    mutation.mutate()
  }

  const id = (field: string) => `${ids}-${field}`

  return (
    <div className="grid gap-4 lg:grid-cols-[1fr_320px]">
      <div className="space-y-4">
        <div>
          <label htmlFor={id('admissionNo')} className="field-label">Admission Number</label>
          <input id={id('admissionNo')} type="number" className="field-input" value={admissionNo} onChange={(e) => setAdmissionNo(Number(e.target.value))} />
        </div>
        <div>
          <label htmlFor={id('name')} className="field-label">Student Name</label>
          <input id={id('name')} className="field-input" value={name} onChange={(e) => setName(e.target.value)} />
        </div>
        <div>
          <label htmlFor={id('class')} className="field-label">Class</label>
          <select id={id('class')} className="field-input" value={classId} onChange={(e) => setClassId(e.target.value)}>
            <option value="">Select class</option>
            {classes?.map((c) => (
              <option key={c.id} value={c.id}>{c.name}</option>
            ))}
          </select>
        </div>
        <div>
          <label htmlFor={id('dob')} className="field-label">Date of Birth</label>
          <input id={id('dob')} type="date" className="field-input" max={today} value={dob} onChange={(e) => setDob(e.target.value)} />
        </div>
        <div>
          <label htmlFor={id('father')} className="field-label">Father's Name</label>
          <input id={id('father')} className="field-input" value={fatherName} onChange={(e) => setFatherName(e.target.value)} />
        </div>
        <div>
          <label htmlFor={id('mother')} className="field-label">Mother's Name</label>
          <input id={id('mother')} className="field-input" value={motherName} onChange={(e) => setMotherName(e.target.value)} />
        </div>
        <div>
          <label htmlFor={id('gender')} className="field-label">Gender</label>
          <select id={id('gender')} className="field-input" value={gender} onChange={(e) => setGender(e.target.value)}>
            <option value="">Select gender</option>
            <option value="Male">Male</option>
            <option value="Female">Female</option>
            <option value="Other">Other</option>
          </select>
        </div>
        <div>
          <label htmlFor={id('status')} className="field-label">Status</label>
          <select id={id('status')} className="field-input" value={status} onChange={(e) => setStatus(e.target.value as Status)}>
            <option value="Active">Active</option>
            <option value="Left">Left</option>
            <option value="Alumni">Alumni</option>
          </select>
        </div>
      </div>

      <div className="space-y-4">
        <div>
          <label htmlFor={id('address')} className="field-label">Address</label>
          <input id={id('address')} className="field-input" value={address} onChange={(e) => setAddress(e.target.value)} />
        </div>
        <div>
          <label htmlFor={id('village')} className="field-label">Village</label>
          <input id={id('village')} className="field-input" value={village} onChange={(e) => setVillage(e.target.value)} />
        </div>
        <div>
          <label htmlFor={id('contact')} className="field-label">Contact No.</label>
          <input id={id('contact')} className="field-input" value={contactNo} onChange={(e) => setContactNo(e.target.value)} />
        </div>
        <div>
          <label htmlFor={id('admissionDate')} className="field-label">Admission Date</label>
          <input id={id('admissionDate')} type="date" className="field-input" value={admissionDate} onChange={(e) => setAdmissionDate(e.target.value)} />
        </div>
        <div>
          <label htmlFor={id('previousSchool')} className="field-label">Previous School</label>
          <input id={id('previousSchool')} className="field-input" value={previousSchool} onChange={(e) => setPreviousSchool(e.target.value)} />
        </div>
        <div>
          <label htmlFor={id('tc')} className="field-label">TC Number</label>
          <input id={id('tc')} className="field-input" value={tcNumber} onChange={(e) => setTcNumber(e.target.value)} />
        </div>
        <div>
          <label htmlFor={id('admissionFee')} className="field-label">Admission Fee</label>
          <input id={id('admissionFee')} type="number" className="field-input" value={admissionFee} onChange={(e) => setAdmissionFee(Number(e.target.value))} />
        </div>
        <div className="flex items-center gap-3">
          <input id={id('birthCertificate')} type="checkbox" checked={birthCertificateSubmitted} onChange={(e) => setBirthCertificateSubmitted(e.target.checked)} className="rounded border-ledger-line" />
          <label htmlFor={id('birthCertificate')} className="text-sm text-ledger-ink">Birth certificate submitted</label>
        </div>
        <div className="flex items-center gap-3">
          <input id={id('aadhaar')} type="checkbox" checked={aadhaarSubmitted} onChange={(e) => setAadhaarSubmitted(e.target.checked)} className="rounded border-ledger-line" />
          <label htmlFor={id('aadhaar')} className="text-sm text-ledger-ink">Aadhaar submitted</label>
        </div>
        <div>
          <label htmlFor={id('remarks')} className="field-label">Remarks</label>
          <textarea id={id('remarks')} className="field-input min-h-[112px]" value={remarks} onChange={(e) => setRemarks(e.target.value)} />
        </div>
        <div className="flex items-center gap-3">
          <input id={id('transport')} type="checkbox" checked={transportOpted} onChange={(e) => setTransportOpted(e.target.checked)} className="rounded border-ledger-line" />
          <label htmlFor={id('transport')} className="text-sm text-ledger-ink">Transport opted</label>
        </div>
        {transportOpted && (
          <div>
            <label htmlFor={id('transportArea')} className="field-label">Transport Area</label>
            <select id={id('transportArea')} className="field-input" value={transportArea} onChange={(e) => setTransportArea(e.target.value)}>
              <option value="">Select route</option>
              {transportFees?.map((fee) => (
                <option key={fee.id} value={fee.area}>{fee.area}</option>
              ))}
            </select>
          </div>
        )}
        <div className="flex gap-2">
          <button type="button" onClick={onDone} className="btn-secondary">Cancel</button>
          <button
            type="button"
            onClick={save}
            disabled={mutation.isPending || !name || !classId}
            className="btn-gold flex-1"
          >
            {mutation.isPending ? 'Saving…' : 'Save changes'}
          </button>
        </div>
        {errors && <ValidationSummary errors={errors} />}
      </div>
    </div>
  )
}
