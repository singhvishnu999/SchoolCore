import { afterEach, describe, expect, it, vi } from 'vitest'
import { cx, formatCurrency, formatDate, formatMonth, todayIST } from './utils'

describe('formatCurrency', () => {
  it('shows whole rupees without decimals', () => {
    expect(formatCurrency(1500)).toBe('₹1,500')
  })

  it('uses Indian digit grouping', () => {
    expect(formatCurrency(123456)).toBe('₹1,23,456')
    expect(formatCurrency(10000000)).toBe('₹1,00,00,000')
  })

  it('never rounds paise away: shows exactly 2 decimals when there are paise', () => {
    expect(formatCurrency(1234.5)).toBe('₹1,234.50')
    expect(formatCurrency(1234.56)).toBe('₹1,234.56')
    expect(formatCurrency(0.75)).toBe('₹0.75')
  })

  it('treats sub-paise floating noise as whole rupees', () => {
    expect(formatCurrency(100.004)).toBe('₹100')
    expect(formatCurrency(99.999)).toBe('₹100')
    expect(formatCurrency(0.1 + 0.2)).toBe('₹0.30')
  })

  it('formats zero', () => {
    expect(formatCurrency(0)).toBe('₹0')
  })

  it('formats negatives', () => {
    expect(formatCurrency(-500)).toBe('-₹500')
    expect(formatCurrency(-1234.56)).toBe('-₹1,234.56')
  })
})

describe('formatDate', () => {
  it('returns an em dash for empty values', () => {
    expect(formatDate('')).toBe('—')
  })

  it('returns the raw value when it is not a date', () => {
    expect(formatDate('not-a-date')).toBe('not-a-date')
  })

  it('formats as day, short month, full year', () => {
    // Local-time timestamp so the result does not depend on the machine's time zone.
    // Separator differs between ICU versions ('15 Apr 2026' vs '15-Apr-2026').
    expect(formatDate('2026-04-15T12:00:00')).toMatch(/^15[ -]Apr[ -]2026$/)
  })

  describe('in a browser outside India', () => {
    const originalTz = process.env.TZ
    afterEach(() => {
      process.env.TZ = originalTz
    })

    it('never shifts a YYYY-MM-DD business date to the previous day', () => {
      process.env.TZ = 'America/New_York'
      expect(formatDate('2026-04-15')).toMatch(/^15[ -]Apr[ -]2026$/)
    })

    it('shows a UTC timestamp as its date in India (IST)', () => {
      process.env.TZ = 'UTC'
      // 20:00 UTC on the 14th is 01:30 IST on the 15th.
      expect(formatDate('2026-04-14T20:00:00.0000000Z')).toMatch(/^15[ -]Apr[ -]2026$/)
    })
  })
})

describe('formatMonth', () => {
  it('formats yyyy-mm as Mon yy', () => {
    expect(formatMonth('2026-04')).toBe('Apr 26')
    expect(formatMonth('2027-01')).toBe('Jan 27')
  })
})

describe('cx', () => {
  it('joins truthy class names and drops falsy ones', () => {
    expect(cx('a', false, null, undefined, '', 'b')).toBe('a b')
    expect(cx()).toBe('')
  })
})

describe('todayIST', () => {
  afterEach(() => {
    vi.useRealTimers()
  })

  it('is still the same date just before 18:30 UTC (23:59:59 IST)', () => {
    vi.useFakeTimers()
    vi.setSystemTime(new Date('2026-12-06T18:29:59.999Z'))
    expect(todayIST()).toBe('2026-12-06')
  })

  it('rolls over to the next date at 18:30 UTC (00:00 IST) while the UTC date has not changed', () => {
    vi.useFakeTimers()
    vi.setSystemTime(new Date('2026-12-06T18:30:00.000Z'))
    expect(new Date().toISOString().slice(0, 10)).toBe('2026-12-06')
    expect(todayIST()).toBe('2026-12-07')
  })

  it('handles month and year boundaries', () => {
    vi.useFakeTimers()
    vi.setSystemTime(new Date('2026-12-31T20:00:00Z'))
    expect(todayIST()).toBe('2027-01-01')
  })

  it('accepts an explicit instant', () => {
    expect(todayIST(new Date('2026-04-01T00:00:00Z'))).toBe('2026-04-01')
    expect(todayIST(new Date('2026-03-31T18:30:00Z'))).toBe('2026-04-01')
  })
})
