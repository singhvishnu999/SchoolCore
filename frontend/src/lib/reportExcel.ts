import type * as XLSXModule from 'xlsx'
import { formatDateTimeIST, type CellValue, type ColumnKind, type ReportDocument, type ReportSection } from '@/lib/reports'

type Xlsx = typeof XLSXModule

/** Rows above the column headers: school, report, filters, generated-at, blank. */
export const HEADER_ROWS = 5

const MS_PER_DAY = 86_400_000
const EXCEL_EPOCH_MS = Date.UTC(1899, 11, 30)
const IST_OFFSET_MS = (5 * 60 + 30) * 60 * 1000

export const EXCEL_FORMATS: Record<Exclude<ColumnKind, 'text'>, string> = {
  money: '#,##0.00',
  number: '0',
  date: 'dd-mmm-yyyy',
  datetime: 'dd-mmm-yyyy hh:mm AM/PM',
  time: 'hh:mm AM/PM',
  month: 'mmm-yyyy',
}

/** Excel's serial day number of a yyyy-MM-dd business date (null when it is not one). */
export function excelDateSerial(isoDate: string): number | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(isoDate)
  if (!match) return null
  return (Date.UTC(Number(match[1]), Number(match[2]) - 1, Number(match[3])) - EXCEL_EPOCH_MS) / MS_PER_DAY
}

/** Excel serial of an instant as India wall-clock time (Excel has no time zones). */
export function excelDateTimeSerialIST(instant: string): number | null {
  const ms = new Date(instant).getTime()
  if (Number.isNaN(ms)) return null
  return (ms + IST_OFFSET_MS - EXCEL_EPOCH_MS) / MS_PER_DAY
}

/** A typed cell: money/counts are numbers, dates are real (formatted) date cells; text otherwise. */
export function excelCell(value: CellValue, kind: ColumnKind): XLSXModule.CellObject | undefined {
  if (value === null || value === undefined || value === '') return undefined
  if (typeof value === 'number' && (kind === 'money' || kind === 'number')) return { t: 'n', v: value, z: EXCEL_FORMATS[kind] }
  if (typeof value === 'string') {
    if (kind === 'date') {
      const serial = excelDateSerial(value)
      if (serial !== null) return { t: 'n', v: serial, z: EXCEL_FORMATS.date }
    }
    if (kind === 'month') {
      const serial = /^\d{4}-\d{2}$/.test(value) ? excelDateSerial(`${value}-01`) : null
      if (serial !== null) return { t: 'n', v: serial, z: EXCEL_FORMATS.month }
    }
    if (kind === 'datetime' || kind === 'time') {
      const serial = excelDateTimeSerialIST(value)
      if (serial !== null) return { t: 'n', v: serial, z: EXCEL_FORMATS[kind] }
    }
  }
  return { t: 's', v: String(value) }
}

function sheetName(title: string, used: Set<string>): string {
  const base = title.replace(/[[\]:*?/\\]/g, ' ').trim().slice(0, 31) || 'Sheet'
  let name = base
  for (let i = 2; used.has(name.toLowerCase()); i++) name = `${base.slice(0, 28)} ${i}`
  used.add(name.toLowerCase())
  return name
}

function displayWidth(value: CellValue, kind: ColumnKind): number {
  if (value === null || value === undefined) return 0
  if (kind === 'money') return 14
  if (kind === 'date' || kind === 'month') return 12
  if (kind === 'datetime') return 20
  if (kind === 'time') return 10
  return String(value).length
}

export function buildReportSheet(XLSX: Xlsx, doc: ReportDocument, section: ReportSection): XLSXModule.WorkSheet {
  const sheet: XLSXModule.WorkSheet = {}
  const columnCount = Math.max(section.columns.length, 1)
  const put = (r: number, c: number, cell: XLSXModule.CellObject | undefined) => {
    if (cell) sheet[XLSX.utils.encode_cell({ r, c })] = cell
  }

  const title = doc.sections.length > 1 ? `${doc.reportName} - ${section.title}` : doc.reportName
  const headerLines = [doc.schoolName, title, doc.filterText, `Generated: ${formatDateTimeIST(doc.generatedAt)}`]
  headerLines.forEach((line, r) => put(r, 0, { t: 's', v: line }))

  const headerRow = HEADER_ROWS
  section.columns.forEach((column, c) => put(headerRow, c, { t: 's', v: column.header }))

  let r = headerRow + 1
  for (const row of section.rows) {
    section.columns.forEach((column, c) => put(r, c, excelCell(row[c] ?? null, column.kind)))
    r++
  }
  if (section.totals) {
    // The label cell of the totals row is always text ("Total"), whatever its column's kind.
    section.columns.forEach((column, c) => put(r, c, c === 0 ? excelCell(section.totals![0], 'text') : excelCell(section.totals![c] ?? null, column.kind)))
    r++
  }

  const lastRow = Math.max(r - 1, headerRow)
  sheet['!ref'] = XLSX.utils.encode_range({ s: { r: 0, c: 0 }, e: { r: lastRow, c: columnCount - 1 } })
  sheet['!merges'] = headerLines.map((_, row) => ({ s: { r: row, c: 0 }, e: { r: row, c: columnCount - 1 } }))
  sheet['!cols'] = section.columns.map((column, c) => ({
    wch: Math.min(40, Math.max(column.header.length, ...section.rows.map((row) => displayWidth(row[c] ?? null, column.kind)), 6) + 2),
  }))
  return sheet
}

/** One sheet per report section, each with the school/report/filter/generated-at header rows. */
export function buildReportWorkbook(XLSX: Xlsx, doc: ReportDocument): XLSXModule.WorkBook {
  const workbook = XLSX.utils.book_new()
  const used = new Set<string>()
  for (const section of doc.sections) {
    XLSX.utils.book_append_sheet(workbook, buildReportSheet(XLSX, doc, section), sheetName(section.title, used))
  }
  workbook.Props = { Title: `${doc.reportName} - ${doc.schoolName}`, Company: doc.schoolName }
  return workbook
}

/** Builds the workbook and downloads it (xlsx is loaded on demand, in its own chunk). */
export async function exportReportToExcel(doc: ReportDocument): Promise<void> {
  const XLSX = await import('xlsx')
  XLSX.writeFile(buildReportWorkbook(XLSX, doc), `${doc.fileName}.xlsx`, { compression: true })
}
