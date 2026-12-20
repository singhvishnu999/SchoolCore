import { describe, expect, it } from 'vitest'
import { formatDate } from './utils'
import * as XLSX from 'xlsx'
import { buildReportWorkbook, excelCell, excelDateSerial, excelDateTimeSerialIST, HEADER_ROWS } from './reportExcel'
import { classDuesDocument, dailyCollectionDocument, defaultersDocument } from './reports'
import { aClassDuesReport, aDailyCollectionReport, aDefaulterReport } from '@/test/reportFixtures'

const cell = (sheet: XLSX.WorkSheet, ref: string) => sheet[ref] as XLSX.CellObject | undefined

describe('Excel cells', () => {
  it('converts business dates and IST instants to Excel serials', () => {
    expect(excelDateSerial('1900-03-01')).toBe(61)
    expect(excelDateSerial('2026-12-20')).toBe(46376)
    expect(excelDateSerial('20-12-2026')).toBeNull()
    // 09:00 IST is 0.375 of the day, whatever the computer's own time zone.
    expect(excelDateTimeSerialIST('2026-12-20T03:30:00Z')).toBeCloseTo(46376.375, 6)
  })

  it('writes money and counts as numbers and dates as formatted date numbers', () => {
    expect(excelCell(1500.5, 'money')).toEqual({ t: 'n', v: 1500.5, z: '#,##0.00' })
    expect(excelCell(12, 'number')).toEqual({ t: 'n', v: 12, z: '0' })
    expect(excelCell('2026-12-20', 'date')).toEqual({ t: 'n', v: 46376, z: 'dd-mmm-yyyy' })
    expect(excelCell('2026-04', 'month')).toMatchObject({ t: 'n', z: 'mmm-yyyy' })
    expect(excelCell('Total', 'month')).toEqual({ t: 's', v: 'Total' })
    expect(excelCell('GVA-00001', 'text')).toEqual({ t: 's', v: 'GVA-00001' })
    expect(excelCell(null, 'money')).toBeUndefined()
  })
})

describe('buildReportWorkbook', () => {
  it('starts every sheet with school, report, filter and generated-at rows above the column headers', () => {
    const workbook = buildReportWorkbook(XLSX, dailyCollectionDocument(aDailyCollectionReport()))
    expect(workbook.SheetNames).toEqual(['Receipts', 'By payment mode', 'By collector'])

    const sheet = workbook.Sheets.Receipts
    expect(cell(sheet, 'A1')?.v).toBe('Green Valley Academy')
    expect(cell(sheet, 'A2')?.v).toBe('Daily Collection - Receipts')
    expect(cell(sheet, 'A3')?.v).toBe(`Date: ${formatDate('2026-12-20')}`)
    expect(String(cell(sheet, 'A4')?.v)).toMatch(/^Generated: 20[ -]Dec[ -]2026, 06:45 pm IST$/i)
    expect(sheet['!merges']?.[0]).toEqual({ s: { r: 0, c: 0 }, e: { r: 0, c: 9 } })

    const headerRow = HEADER_ROWS + 1
    expect(cell(sheet, `A${headerRow}`)?.v).toBe('Receipt No')
    expect(cell(sheet, `J${headerRow}`)?.v).toBe('Amount')
  })

  it('writes receipt amounts as numeric cells and a totals row that leaves voided receipts out', () => {
    const sheet = buildReportWorkbook(XLSX, dailyCollectionDocument(aDailyCollectionReport())).Sheets.Receipts
    const first = HEADER_ROWS + 2
    expect(cell(sheet, `J${first}`)).toEqual({ t: 'n', v: 1500.5, z: '#,##0.00' })
    expect(cell(sheet, `B${first}`)).toEqual({ t: 'n', v: 46376, z: 'dd-mmm-yyyy' })
    expect(cell(sheet, `C${first}`)).toMatchObject({ t: 'n', z: 'hh:mm AM/PM' })
    expect(cell(sheet, `E${first}`)).toEqual({ t: 'n', v: 1001, z: '0' })
    expect(cell(sheet, `I${first + 1}`)?.v).toBe('Voided')

    const totals = first + 3
    expect(String(cell(sheet, `A${totals}`)?.v)).toContain('Total')
    expect(cell(sheet, `J${totals}`)).toEqual({ t: 'n', v: 3500.5, z: '#,##0.00' })
    expect(sheet['!ref']).toBe(`A1:J${totals}`)
  })

  it('survives a write/read round trip with numbers intact', () => {
    const workbook = buildReportWorkbook(XLSX, classDuesDocument(aClassDuesReport()))
    const bytes = XLSX.write(workbook, { type: 'array', bookType: 'xlsx' })
    const read = XLSX.read(bytes, { type: 'array' })
    const sheet = read.Sheets[read.SheetNames[0]]
    const rows = XLSX.utils.sheet_to_json<unknown[]>(sheet, { header: 1, raw: true, blankrows: true })
    expect(rows[0]).toEqual(['Green Valley Academy'])
    expect(rows[HEADER_ROWS]).toEqual(['Class', 'Students', 'With Dues', 'Charged to Date', 'Collected (incl. concession)', 'Outstanding'])
    expect(rows[HEADER_ROWS + 1]).toEqual(['Nursery', 10, 3, 50000, 45000, 5000])
    expect(rows[HEADER_ROWS + 3]).toEqual(['Total', 18, 3, 90000, 85000, 5000])
  })

  it('keeps contact numbers as text (leading digits are not a number to add up)', () => {
    const sheet = buildReportWorkbook(XLSX, defaultersDocument(aDefaulterReport())).Sheets.Defaulters
    expect(cell(sheet, `E${HEADER_ROWS + 2}`)).toEqual({ t: 's', v: '9876543210' })
    expect(cell(sheet, `I${HEADER_ROWS + 2}`)).toEqual({ t: 'n', v: 2000, z: '#,##0.00' })
  })
})
