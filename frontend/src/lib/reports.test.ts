import { describe, expect, it } from 'vitest'
import { formatDate } from './utils'
import { collectionSummaryDocument, concessionsDocument, dailyCollectionDocument, defaultersDocument, formatCell, rangeText } from './reports'
import { aCollectionSummaryReport, aConcessionReport, aDailyCollectionReport, aDefaulterReport } from '@/test/reportFixtures'

describe('report documents', () => {
  it('daily collection marks voided receipts and totals only active ones', () => {
    const doc = dailyCollectionDocument(aDailyCollectionReport())
    const receipts = doc.sections[0]
    expect(receipts.struckRows).toEqual([false, true, false])
    expect(receipts.totals?.at(-1)).toBe(3500.5)
    expect(receipts.totals?.[0]).toBe('Total (2 receipts, 1 voided excluded)')
    expect(doc.sections.map((s) => s.title)).toEqual(['Receipts', 'By payment mode', 'By collector'])
    expect(doc.fileName).toBe('daily-collection_2026-12-20')
  })

  it('adds a by-day section for a multi-day range', () => {
    const doc = dailyCollectionDocument(aDailyCollectionReport({ to: '2026-12-21' }))
    expect(doc.sections.at(-1)?.title).toBe('By day')
    expect(doc.filterText).toBe(`From ${formatDate('2026-12-20')} to ${formatDate('2026-12-21')}`)
  })

  it('collection summary has a row per month and a reconciling totals row', () => {
    const doc = collectionSummaryDocument(aCollectionSummaryReport())
    const months = doc.sections[0]
    expect(months.rows.map((r) => r[0])).toEqual(['2026-04', '2026-05'])
    expect(months.totals).toEqual(['Total', 2, 2000, 600, 0, 0, 2600, 200, 2400])
    expect(doc.filterText).toBe(`Academic year 2026-27: From ${formatDate('2026-04-01')} to ${formatDate('2027-03-31')}`)
  })

  it('defaulters carry father name and contact number and name the class filter', () => {
    const doc = defaultersDocument(aDefaulterReport({ classId: 'cls-nur', className: 'Nursery' }))
    expect(doc.sections[0].rows[0]).toEqual([1001, 'Aarav Sharma', 'Rakesh Sharma', 'Nursery', '9876543210', '2026-10-05', 6000, 4000, 2000])
    expect(doc.filterText).toBe(`Dues as of ${formatDate('2026-12-20')} · Class Nursery`)
  })

  it('concessions total the concession column', () => {
    const doc = concessionsDocument(aConcessionReport())
    expect(doc.sections[0].totals?.at(-1)).toBe(100)
  })

  it('formats cells by kind', () => {
    expect(formatCell(1500.5, 'money')).toBe('₹1,500.50')
    expect(formatCell('2026-12-20', 'date')).toBe(formatDate('2026-12-20'))
    expect(formatCell(null, 'text')).toBe('—')
    expect(formatCell(null, 'money')).toBe('')
    expect(rangeText('2026-12-20', '2026-12-20')).toBe(`Date: ${formatDate('2026-12-20')}`)
  })
})
