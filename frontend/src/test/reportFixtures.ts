import type { ClassDuesReport, CollectionSummaryReport, ConcessionReport, DailyCollectionReport, DefaulterReport, ReportSchool } from '@/types'

export const reportSchool: ReportSchool = { id: 'school-1', name: 'Green Valley Academy', address: null, currentAcademicYear: '2026-27' }

const generatedAt = '2026-12-20T18:45:00+05:30'

export function aDailyCollectionReport(overrides: Partial<DailyCollectionReport> = {}): DailyCollectionReport {
  return {
    school: reportSchool,
    from: '2026-12-20',
    to: '2026-12-20',
    generatedAt,
    receipts: [
      { paymentId: 'p1', receiptNo: 'GVA-00001', paymentDate: '2026-12-20', collectedAt: '2026-12-20T09:15:00+05:30', studentId: 's1', studentName: 'Aarav Sharma', admissionNo: 1001, className: 'Nursery', amountReceived: 1500.5, concessionGiven: 0, mode: 'Cash', receivedBy: 'staff.meena', status: 'Active' },
      { paymentId: 'p2', receiptNo: 'GVA-00002', paymentDate: '2026-12-20', collectedAt: null, studentId: 's2', studentName: 'Diya Verma', admissionNo: 1002, className: 'LKG', amountReceived: 999, concessionGiven: 0, mode: 'UPI', receivedBy: 'admin.rps', status: 'Voided' },
      { paymentId: 'p3', receiptNo: 'GVA-00003', paymentDate: '2026-12-20', collectedAt: '2026-12-20T11:00:00+05:30', studentId: 's3', studentName: 'Kabir Singh', admissionNo: 1003, className: 'LKG', amountReceived: 2000, concessionGiven: 100, mode: 'UPI', receivedBy: 'admin.rps', status: 'Active' },
    ],
    receiptCount: 2,
    totalCollected: 3500.5,
    totalConcession: 100,
    voidedCount: 1,
    voidedAmount: 999,
    byMode: [{ label: 'UPI', receiptCount: 1, amount: 2000 }, { label: 'Cash', receiptCount: 1, amount: 1500.5 }],
    byCollector: [{ label: 'admin.rps', receiptCount: 1, amount: 2000 }, { label: 'staff.meena', receiptCount: 1, amount: 1500.5 }],
    byDay: [{ date: '2026-12-20', receiptCount: 2, amount: 3500.5 }],
    ...overrides,
  }
}

const summaryRow = { receiptCount: 1, tuition: 1000, transport: 300, admission: 0, other: 0, settled: 1300, concession: 100, collected: 1200 }

export function aCollectionSummaryReport(overrides: Partial<CollectionSummaryReport> = {}): CollectionSummaryReport {
  return {
    school: reportSchool,
    from: '2026-04-01',
    to: '2027-03-31',
    academicYear: '2026-27',
    generatedAt,
    months: [{ month: '2026-04', ...summaryRow }, { month: '2026-05', ...summaryRow }],
    totals: { month: 'Total', ...summaryRow, receiptCount: 2, tuition: 2000, transport: 600, settled: 2600, concession: 200, collected: 2400 },
    byChargeType: [{ label: 'Tuition', receiptCount: 2, amount: 2000 }],
    ...overrides,
  }
}

export function aClassDuesReport(overrides: Partial<ClassDuesReport> = {}): ClassDuesReport {
  return {
    school: reportSchool,
    asOf: '2026-12-20',
    generatedAt,
    classes: [
      { classId: 'cls-nur', className: 'Nursery', studentCount: 10, studentsWithDues: 3, chargedToDate: 50000, collected: 45000, outstanding: 5000 },
      { classId: 'cls-lkg', className: 'LKG', studentCount: 8, studentsWithDues: 0, chargedToDate: 40000, collected: 40000, outstanding: 0 },
    ],
    totals: { classId: '', className: 'Total', studentCount: 18, studentsWithDues: 3, chargedToDate: 90000, collected: 85000, outstanding: 5000 },
    ...overrides,
  }
}

export function aDefaulterReport(overrides: Partial<DefaulterReport> = {}): DefaulterReport {
  return {
    school: reportSchool,
    asOf: '2026-12-20',
    classId: null,
    className: null,
    generatedAt,
    students: [
      { studentId: 's1', admissionNo: 1001, name: 'Aarav Sharma', fatherName: 'Rakesh Sharma', classId: 'cls-nur', className: 'Nursery', contactNo: '9876543210', chargedToDate: 6000, collected: 4000, outstanding: 2000, oldestDueDate: '2026-10-05' },
    ],
    totalOutstanding: 2000,
    ...overrides,
  }
}

export function aConcessionReport(overrides: Partial<ConcessionReport> = {}): ConcessionReport {
  return {
    school: reportSchool,
    from: '2026-12-01',
    to: '2026-12-20',
    generatedAt,
    concessions: [
      { paymentId: 'p3', receiptNo: 'GVA-00003', paymentDate: '2026-12-20', studentId: 's3', studentName: 'Kabir Singh', admissionNo: 1003, className: 'LKG', amountReceived: 2000, concession: 100, approvedBy: 'admin.rps', remarks: 'Sibling discount' },
    ],
    totalConcession: 100,
    byApprover: [{ label: 'admin.rps', receiptCount: 1, amount: 100 }],
    ...overrides,
  }
}
