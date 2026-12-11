import type { ReactNode } from 'react'
import { formatCurrency, formatDate } from '@/lib/utils'
import type { Student } from '@/types'

function Detail({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div>
      <dt className="text-xs uppercase tracking-wide text-ledger-muted">{label}</dt>
      <dd className="font-medium">{children}</dd>
    </div>
  )
}

const orDash = (value?: string | null) => (value ? value : '—')

/** Every student field (the Student Master sheet), read-only. */
export function StudentDetails({ student }: { student: Student }) {
  return (
    <dl className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
      <Detail label="Admission No.">{student.admissionNo}</Detail>
      <Detail label="Class">{student.className}</Detail>
      <Detail label="Date of birth">{student.dob ? formatDate(student.dob) : '—'}</Detail>
      <Detail label="Father's Name">{orDash(student.fatherName)}</Detail>
      <Detail label="Mother's Name">{orDash(student.motherName)}</Detail>
      <Detail label="Gender">{orDash(student.gender)}</Detail>
      <Detail label="Address">{orDash(student.address)}</Detail>
      <Detail label="Village">{orDash(student.village)}</Detail>
      <Detail label="Contact">{orDash(student.contactNo)}</Detail>
      <Detail label="Transport">{student.transportOpted ? student.transportArea ?? 'Yes' : 'No'}</Detail>
      <Detail label="Admission Date">{student.admissionDate ? formatDate(student.admissionDate) : '—'}</Detail>
      <Detail label="Status">{student.status}</Detail>
      <Detail label="Previous School">{orDash(student.previousSchool)}</Detail>
      <Detail label="TC Number">{orDash(student.tcNumber)}</Detail>
      <Detail label="Admission Fee">{student.admissionFee ? formatCurrency(student.admissionFee) : '—'}</Detail>
      <Detail label="Birth Certificate">{student.birthCertificateSubmitted ? 'Submitted' : 'Not submitted'}</Detail>
      <Detail label="Aadhaar">{student.aadhaarSubmitted ? 'Submitted' : 'Not submitted'}</Detail>
      <Detail label="Remarks">{orDash(student.remarks)}</Detail>
    </dl>
  )
}
