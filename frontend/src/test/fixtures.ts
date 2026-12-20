// Complete API objects for tests: every field the API sends (nullable ones null), overridable per test. Built on the
// generated types, so a backend DTO change shows up here instead of silently diverging from what the pages receive.

import type {
  AppUser,
  AuditLogEntry,
  AuthUser,
  ChargeRule,
  ClassRoom,
  FeeStructure,
  Payment,
  PaymentAllocation,
  School,
  Student,
  StudentCharge,
  StudentImportResult,
  TransportFee,
} from '@/types'

export function aSchool(overrides: Partial<School> = {}): School {
  return {
    id: 'school-1',
    name: 'Green Valley Academy',
    address: null,
    directorName: null,
    directorPhone: null,
    principalName: null,
    principalPhone: null,
    location: null,
    email: null,
    academicYearStartMonth: 4,
    currentAcademicYear: '2026-27',
    status: 'Active',
    receiptPrefix: 'GVA',
    ...overrides,
  }
}

export function anAuthUser(overrides: Partial<AuthUser> = {}): AuthUser {
  return {
    id: 'user-1',
    username: 'admin.user',
    role: 'Admin',
    schoolId: 'school-1',
    schoolName: 'Green Valley Academy',
    currentAcademicYear: '2026-27',
    ...overrides,
  }
}

export function aUser(overrides: Partial<AppUser> = {}): AppUser {
  return {
    id: 'user-1',
    schoolId: 'school-1',
    username: 'staff.user',
    role: 'Staff',
    active: true,
    lastLogin: null,
    remarks: null,
    ...overrides,
  }
}

export function aClass(overrides: Partial<ClassRoom> = {}): ClassRoom {
  return { id: 'class-1', schoolId: 'school-1', name: 'Class 1', sortOrder: 1, ...overrides }
}

export function aStudent(overrides: Partial<Student> = {}): Student {
  return {
    id: 'student-1',
    schoolId: 'school-1',
    admissionNo: 1,
    name: 'Student One',
    classId: 'class-1',
    className: 'Class 1',
    dob: null,
    fatherName: null,
    motherName: null,
    gender: null,
    address: null,
    village: null,
    contactNo: null,
    transportOpted: false,
    transportArea: null,
    admissionFee: null,
    previousSchool: null,
    tcNumber: null,
    birthCertificateSubmitted: false,
    aadhaarSubmitted: false,
    remarks: null,
    admissionDate: null,
    status: 'Active',
    ...overrides,
  }
}

export function aFeeStructure(overrides: Partial<FeeStructure> = {}): FeeStructure {
  return { id: 'fee-1', schoolId: 'school-1', classId: 'class-1', className: 'Class 1', monthlyTuitionFee: 1000, notes: null, ...overrides }
}

export function aTransportFee(overrides: Partial<TransportFee> = {}): TransportFee {
  return { id: 'transport-1', schoolId: 'school-1', area: 'Area 1', monthlyFee: 500, notes: null, ...overrides }
}

export function aChargeRule(overrides: Partial<ChargeRule> = {}): ChargeRule {
  return {
    id: 'rule-1',
    schoolId: 'school-1',
    classId: null,
    className: 'All',
    chargeTypeId: 'ct-tuition',
    chargeTypeName: 'Tuition',
    monthIndex: 1,
    amount: 1000,
    mandatory: true,
    remarks: null,
    academicYear: '2026-27',
    ...overrides,
  }
}

export function aCharge(overrides: Partial<StudentCharge> = {}): StudentCharge {
  return {
    id: 'charge-1',
    schoolId: 'school-1',
    studentId: 'student-1',
    chargeTypeId: 'ct-tuition',
    chargeTypeName: 'Tuition',
    date: null,
    description: null,
    remarks: null,
    amount: 1000,
    dueDate: '2026-04-05',
    academicYear: '2026-27',
    status: 'Active',
    ...overrides,
  }
}

export function anAllocation(overrides: Partial<PaymentAllocation> = {}): PaymentAllocation {
  return { id: 'allocation-1', studentChargeId: 'charge-1', chargeTypeName: 'Tuition', amountApplied: 1000, ...overrides }
}

export function aPayment(overrides: Partial<Payment> = {}): Payment {
  return {
    id: 'payment-1',
    schoolId: 'school-1',
    studentId: 'student-1',
    studentName: 'Student One',
    admissionNo: 1,
    className: 'Class 1',
    receiptNo: 'GVA-00001',
    paymentDate: '2026-04-10',
    amountReceived: 1000,
    concessionGiven: 0,
    mode: 'Cash',
    receivedBy: 'admin.user',
    remarks: null,
    status: 'Active',
    allocations: [],
    ...overrides,
  }
}

export function anAuditEntry(overrides: Partial<AuditLogEntry> = {}): AuditLogEntry {
  return {
    id: 'audit-1',
    schoolId: 'school-1',
    tableName: 'Payments',
    recordId: 'record-1',
    field: null,
    oldValue: null,
    newValue: null,
    changedBy: 'admin.user',
    changedAt: '2026-04-10T10:00:00.0000000Z',
    reason: null,
    ...overrides,
  }
}

export function anImportResult(overrides: Partial<StudentImportResult> = {}): StudentImportResult {
  return { importedCount: 0, failedCount: 0, errors: [], dryRun: false, ...overrides }
}
