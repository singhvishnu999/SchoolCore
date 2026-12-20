import type {
  ClassDuesReport,
  CollectionSummaryReport,
  ConcessionReport,
  DailyCollectionReport,
  DefaulterReport,
  ReportTotal,
} from '@/types'
import { formatCurrency, formatDate, formatMonth } from '@/lib/utils'

/**
 * One model per report, shared by the on-screen table, the print/PDF view and the Excel export, so all three always show
 * the same rows and totals. Values stay typed (money and counts are numbers, dates are yyyy-MM-dd strings, instants are
 * ISO strings) and each output formats them itself: Excel writes real number and date cells.
 */
export type ColumnKind = 'text' | 'number' | 'money' | 'date' | 'datetime' | 'time' | 'month'

export interface ReportColumn {
  header: string
  kind: ColumnKind
}

export type CellValue = string | number | null

export interface ReportSection {
  /** Sheet name in Excel (max 31 characters) and heading in print. */
  title: string
  columns: ReportColumn[]
  rows: CellValue[][]
  /** Rows shown struck through (voided receipts): listed but not counted. */
  struckRows?: boolean[]
  totals?: CellValue[]
  emptyText?: string
}

export interface ReportDocument {
  schoolName: string
  reportName: string
  /** Human description of the filters, e.g. "From 01 Dec 2026 to 20 Dec 2026". */
  filterText: string
  /** ISO instant (IST offset from the API). */
  generatedAt: string
  /** File name without extension. */
  fileName: string
  orientation: 'portrait' | 'landscape'
  sections: ReportSection[]
}

const IST = 'Asia/Kolkata'

/** "20 Dec 2026, 10:15 am IST" */
export function formatDateTimeIST(value: string | null | undefined): string {
  if (!value) return '—'
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return value
  return `${date.toLocaleString('en-IN', { day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: true, timeZone: IST })} IST`
}

/** "10:15 am" in IST. */
export function formatTimeIST(value: string | null | undefined): string {
  if (!value) return '—'
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return value
  return date.toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit', hour12: true, timeZone: IST })
}

/** On-screen / print text of a cell. */
export function formatCell(value: CellValue, kind: ColumnKind): string {
  if (value === null || value === undefined || value === '') return kind === 'money' || kind === 'number' ? '' : '—'
  switch (kind) {
    case 'money':
      return typeof value === 'number' ? formatCurrency(value) : String(value)
    case 'number':
      return typeof value === 'number' ? value.toLocaleString('en-IN') : String(value)
    case 'date':
      return formatDate(String(value))
    case 'datetime':
      return formatDateTimeIST(String(value))
    case 'time':
      return formatTimeIST(String(value))
    case 'month':
      return /^\d{4}-\d{2}$/.test(String(value)) ? formatMonth(String(value)) : String(value)
    default:
      return String(value)
  }
}

export function rangeText(from: string, to: string): string {
  return from === to ? `Date: ${formatDate(from)}` : `From ${formatDate(from)} to ${formatDate(to)}`
}

function slug(text: string): string {
  return text.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '')
}

function fileName(reportName: string, ...parts: string[]): string {
  return [slug(reportName), ...parts.filter(Boolean)].join('_')
}

function totalsSection(title: string, labelHeader: string, totals: ReportTotal[], countHeader = 'Receipts'): ReportSection {
  return {
    title,
    columns: [{ header: labelHeader, kind: 'text' }, { header: countHeader, kind: 'number' }, { header: 'Amount', kind: 'money' }],
    rows: totals.map((t) => [t.label, t.receiptCount, t.amount]),
    totals: ['Total', totals.reduce((sum, t) => sum + t.receiptCount, 0), totals.reduce((sum, t) => sum + t.amount, 0)],
    emptyText: 'Nothing collected in this period.',
  }
}

// ---------------------------------------------------------------------------------------------- 1. daily collection

export function dailyCollectionDocument(report: DailyCollectionReport): ReportDocument {
  const multiDay = report.from !== report.to
  const sections: ReportSection[] = [
    {
      title: 'Receipts',
      columns: [
        { header: 'Receipt No', kind: 'text' },
        { header: 'Date', kind: 'date' },
        { header: 'Time (IST)', kind: 'time' },
        { header: 'Student', kind: 'text' },
        { header: 'Adm No', kind: 'number' },
        { header: 'Class', kind: 'text' },
        { header: 'Mode', kind: 'text' },
        { header: 'Received By', kind: 'text' },
        { header: 'Status', kind: 'text' },
        { header: 'Amount', kind: 'money' },
      ],
      rows: report.receipts.map((r) => [
        r.receiptNo,
        r.paymentDate,
        r.collectedAt,
        r.studentName,
        r.admissionNo,
        r.className,
        r.mode,
        r.receivedBy,
        r.status === 'Active' ? '' : r.status,
        r.amountReceived,
      ]),
      struckRows: report.receipts.map((r) => r.status !== 'Active'),
      totals: [`Total (${report.receiptCount} receipts${report.voidedCount ? `, ${report.voidedCount} voided excluded` : ''})`, null, null, null, null, null, null, null, null, report.totalCollected],
      emptyText: 'No receipts in this period.',
    },
    totalsSection('By payment mode', 'Mode', report.byMode),
    totalsSection('By collector', 'Received By', report.byCollector),
  ]
  if (multiDay) {
    sections.push({
      title: 'By day',
      columns: [{ header: 'Date', kind: 'date' }, { header: 'Receipts', kind: 'number' }, { header: 'Amount', kind: 'money' }],
      rows: report.byDay.map((d) => [d.date, d.receiptCount, d.amount]),
      totals: ['Total', report.receiptCount, report.totalCollected],
    })
  }
  return {
    schoolName: report.school.name,
    reportName: 'Daily Collection',
    filterText: rangeText(report.from, report.to),
    generatedAt: report.generatedAt,
    fileName: fileName('Daily Collection', report.from, multiDay ? report.to : ''),
    orientation: 'landscape',
    sections,
  }
}

// ---------------------------------------------------------------------------------------------- 2. collection summary

export function collectionSummaryDocument(report: CollectionSummaryReport): ReportDocument {
  const row = (r: CollectionSummaryReport['totals'], label: CellValue): CellValue[] =>
    [label, r.receiptCount, r.tuition, r.transport, r.admission, r.other, r.settled, r.concession, r.collected]
  return {
    schoolName: report.school.name,
    reportName: 'Collection Summary',
    filterText: `${report.academicYear ? `Academic year ${report.academicYear}: ` : ''}${rangeText(report.from, report.to)}`,
    generatedAt: report.generatedAt,
    fileName: fileName('Collection Summary', report.academicYear ?? `${report.from}_${report.to}`),
    orientation: 'landscape',
    sections: [
      {
        title: 'By month and fee head',
        columns: [
          { header: 'Month', kind: 'month' },
          { header: 'Receipts', kind: 'number' },
          { header: 'Tuition', kind: 'money' },
          { header: 'Transport', kind: 'money' },
          { header: 'Admission', kind: 'money' },
          { header: 'Other', kind: 'money' },
          { header: 'Total Settled', kind: 'money' },
          { header: 'Less Concession', kind: 'money' },
          { header: 'Cash Collected', kind: 'money' },
        ],
        rows: report.months.map((m) => row(m, m.month)),
        totals: row(report.totals, 'Total'),
      },
      totalsSection('By charge type', 'Charge Type', report.byChargeType, 'Allocations'),
    ],
  }
}

// ---------------------------------------------------------------------------------------------- 3. class-wise dues

export function classDuesDocument(report: ClassDuesReport): ReportDocument {
  const row = (r: ClassDuesReport['totals'], label: string): CellValue[] =>
    [label, r.studentCount, r.studentsWithDues, r.chargedToDate, r.collected, r.outstanding]
  return {
    schoolName: report.school.name,
    reportName: 'Class-wise Dues',
    filterText: `As of ${formatDate(report.asOf)}`,
    generatedAt: report.generatedAt,
    fileName: fileName('Class-wise Dues', report.asOf),
    orientation: 'portrait',
    sections: [
      {
        title: 'Class-wise dues',
        columns: [
          { header: 'Class', kind: 'text' },
          { header: 'Students', kind: 'number' },
          { header: 'With Dues', kind: 'number' },
          { header: 'Charged to Date', kind: 'money' },
          { header: 'Collected (incl. concession)', kind: 'money' },
          { header: 'Outstanding', kind: 'money' },
        ],
        rows: report.classes.map((c) => row(c, c.className)),
        totals: row(report.totals, 'Total'),
        emptyText: 'No classes yet.',
      },
    ],
  }
}

// ---------------------------------------------------------------------------------------------- 4. defaulters

export function defaultersDocument(report: DefaulterReport): ReportDocument {
  return {
    schoolName: report.school.name,
    reportName: 'Defaulter List',
    filterText: `Dues as of ${formatDate(report.asOf)}${report.className ? ` · Class ${report.className}` : ' · All classes'}`,
    generatedAt: report.generatedAt,
    fileName: fileName('Defaulter List', report.asOf, report.className ?? ''),
    orientation: 'landscape',
    sections: [
      {
        title: 'Defaulters',
        columns: [
          { header: 'Adm No', kind: 'number' },
          { header: 'Student', kind: 'text' },
          { header: "Father's Name", kind: 'text' },
          { header: 'Class', kind: 'text' },
          { header: 'Contact No', kind: 'text' },
          { header: 'Due Since', kind: 'date' },
          { header: 'Charged to Date', kind: 'money' },
          { header: 'Paid', kind: 'money' },
          { header: 'Outstanding', kind: 'money' },
        ],
        rows: report.students.map((s) => [s.admissionNo, s.name, s.fatherName, s.className, s.contactNo, s.oldestDueDate, s.chargedToDate, s.collected, s.outstanding]),
        totals: [`Total (${report.students.length} students)`, null, null, null, null, null,
          report.students.reduce((sum, s) => sum + s.chargedToDate, 0),
          report.students.reduce((sum, s) => sum + s.collected, 0),
          report.totalOutstanding],
        emptyText: 'No student has dues as of this date.',
      },
    ],
  }
}

// ---------------------------------------------------------------------------------------------- 5. concessions

export function concessionsDocument(report: ConcessionReport): ReportDocument {
  return {
    schoolName: report.school.name,
    reportName: 'Concessions Given',
    filterText: rangeText(report.from, report.to),
    generatedAt: report.generatedAt,
    fileName: fileName('Concessions', report.from, report.to),
    orientation: 'landscape',
    sections: [
      {
        title: 'Concessions',
        columns: [
          { header: 'Date', kind: 'date' },
          { header: 'Receipt No', kind: 'text' },
          { header: 'Student', kind: 'text' },
          { header: 'Adm No', kind: 'number' },
          { header: 'Class', kind: 'text' },
          { header: 'Approved By', kind: 'text' },
          { header: 'Remarks', kind: 'text' },
          { header: 'Amount Paid', kind: 'money' },
          { header: 'Concession', kind: 'money' },
        ],
        rows: report.concessions.map((c) => [c.paymentDate, c.receiptNo, c.studentName, c.admissionNo, c.className, c.approvedBy, c.remarks, c.amountReceived, c.concession]),
        totals: [`Total (${report.concessions.length})`, null, null, null, null, null, null,
          report.concessions.reduce((sum, c) => sum + c.amountReceived, 0), report.totalConcession],
        emptyText: 'No concessions in this period.',
      },
      totalsSection('By approver', 'Approved By', report.byApprover, 'Receipts'),
    ],
  }
}
