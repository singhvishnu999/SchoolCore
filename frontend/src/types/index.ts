// Domain types mirror Rohtas_ERP_Database_Design_Document.md 1:1
// so the frontend and the eventual .NET DTOs stay in sync.

export type Role = 'SuperAdmin' | 'Admin' | 'Staff'

export interface School {
  id: string
  name: string
  address?: string
  directorName?: string
  directorPhone?: string
  principalName?: string
  principalPhone?: string
  location?: string
  email?: string
  academicYearStartMonth: number
  currentAcademicYear: string
  status: 'Active' | 'Suspended'
  /** Receipt numbers are "{receiptPrefix}-00001"...; 2-6 of A-Z/0-9, unique per school, set by a SuperAdmin. */
  receiptPrefix: string
}

export interface AuthUser {
  id: string
  username: string
  role: Role
  schoolId: string | null
  schoolName?: string
  /** Current academic year of the user's school (e.g. "2026-27"); null for SuperAdmin / no school. */
  currentAcademicYear?: string | null
  remarks?: string
}

/** Shape of every paged list endpoint: { items, total, page, pageSize }. */
export interface PagedResult<T> {
  items: T[]
  total: number
  page: number
  pageSize: number
}

/** POST /students/import result (dry run or real). */
export interface StudentImportResult {
  importedCount: number
  failedCount: number
  errors: string[]
  dryRun?: boolean
}

export interface ClassRoom {
  id: string
  schoolId: string
  name: string
  sortOrder: number
}

export interface Student {
  id: string
  schoolId: string
  admissionNo: number
  name: string
  classId: string
  className: string
  dob?: string
  fatherName?: string
  motherName?: string
  gender?: 'Male' | 'Female' | 'Other'
  address?: string
  village?: string
  contactNo?: string
  transportOpted: boolean
  transportArea?: string
  admissionFee?: number
  previousSchool?: string
  tcNumber?: string
  birthCertificateSubmitted?: boolean
  aadhaarSubmitted?: boolean
  remarks?: string
  admissionDate?: string
  status: 'Active' | 'Left' | 'Alumni'
}

export interface TransportFee {
  id: string
  schoolId: string
  area: string
  monthlyFee: number
  notes?: string
}

export interface FeeStructure {
  id: string
  schoolId: string
  classId: string
  className: string
  monthlyTuitionFee: number
  notes?: string
}

export interface FeeStatus {
  studentId: string
  academicYear: string
  totalDue: number
  totalPaid: number
  balance: number
}

export type ChargeTypeName = 'Tuition' | 'Transport' | 'Exam Fee' | 'Uniform' | 'Books' | 'Other'

export interface ChargeType {
  id: string
  name: ChargeTypeName
  isRecurringMonthly: boolean
}

export interface ChargeRule {
  id: string
  schoolId: string
  classId: string | null
  className: string
  chargeTypeId: string
  chargeTypeName: ChargeTypeName
  monthIndex: number
  amount: number
  mandatory: boolean
  remarks?: string
  academicYear: string
}

export interface StudentCharge {
  id: string
  schoolId: string
  studentId: string
  chargeTypeId: string
  chargeTypeName: ChargeTypeName
  date?: string
  description?: string
  remarks?: string
  amount: number
  dueDate: string
  academicYear: string
  status: 'Active' | 'Voided'
}

export type PaymentMode = 'Cash' | 'UPI' | 'Cheque' | 'Bank Transfer'

export interface PaymentAllocation {
  id: string
  studentChargeId: string
  chargeTypeName: ChargeTypeName
  amountApplied: number
}

export interface Payment {
  id: string
  schoolId: string
  studentId: string
  studentName: string
  admissionNo: number
  className: string
  receiptNo: string
  paymentDate: string
  amountReceived: number
  concessionGiven: number
  mode: PaymentMode
  receivedBy: string
  remarks?: string
  status: 'Active' | 'Voided'
  allocations: PaymentAllocation[]
}

/** GET /payments/{id}/receipt: what a printed receipt shows. */
export interface Receipt {
  payment: Payment
  /** Always the payment's own school. */
  school: { id: string; name: string; address?: string | null; location?: string | null; phone?: string | null; email?: string | null }
  fatherName?: string | null
  /** The payment's allocations with the charge each one settled. */
  items: { studentChargeId: string; chargeTypeName: string; description?: string | null; dueDate?: string | null; amountApplied: number }[]
  /** Due-to-date balance as on `balanceAsOf` (today); null when the student no longer exists. */
  balanceDue: number | null
  balanceAsOf: string
}

export interface AuditLogEntry {
  id: string
  schoolId: string
  tableName: string
  recordId: string
  field?: string
  oldValue?: string
  newValue?: string
  changedBy: string
  changedAt: string
  reason?: string
}

export interface AppUser {
  id: string
  schoolId: string | null
  username: string
  role: Role
  active: boolean
  lastLogin?: string
  remarks?: string
}

/** Body of PUT /api/users/{id}. schoolId must be null for SuperAdmin and set for Admin/Staff. */
export interface UpdateUserInput {
  role: Role
  schoolId: string | null
  remarks: string | null
}

export interface ExecutiveDashboardData {
  totalDue: number
  totalCollected: number
  totalBalance: number
  studentCount: number
  collectionByMonth: { month: string; collected: number; due: number }[]
  collectionByClass: { className: string; collected: number; due: number }[]
}

export interface DefaulterRow {
  studentId: string
  admissionNo: number
  name: string
  className: string
  contactNo?: string
  balance: number
}

export interface ConcessionRow {
  id: string
  studentName: string
  admissionNo: number
  className: string
  paymentDate: string
  amount: number
  reason?: string
  approvedBy: string
}
