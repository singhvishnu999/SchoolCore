export function formatCurrency(amount: number): string {
  // Backend amounts are decimals; never round paise away (receipts must match what was recorded).
  const hasPaise = !Number.isInteger(Math.round(amount * 100) / 100)
  return new Intl.NumberFormat('en-IN', {
    style: 'currency',
    currency: 'INR',
    minimumFractionDigits: hasPaise ? 2 : 0,
    maximumFractionDigits: hasPaise ? 2 : 0,
  }).format(amount)
}

export function formatDate(value: string): string {
  if (!value) return '—'
  const d = new Date(value)
  if (Number.isNaN(d.getTime())) return value
  // A plain `YYYY-MM-DD` business date (due date, receipt date) is parsed as UTC midnight: format it in UTC so it is
  // never shifted to the previous day. A timestamp (audit entry, last login) is shown as its date in India.
  const timeZone = /^\d{4}-\d{2}-\d{2}$/.test(value) ? 'UTC' : 'Asia/Kolkata'
  return d.toLocaleDateString('en-IN', { day: '2-digit', month: 'short', year: 'numeric', timeZone })
}

export function formatMonth(ym: string): string {
  const [year, month] = ym.split('-')
  const d = new Date(Number(year), Number(month) - 1, 1)
  return d.toLocaleDateString('en-IN', { month: 'short', year: '2-digit' })
}

export function cx(...classes: (string | false | null | undefined)[]): string {
  return classes.filter(Boolean).join(' ')
}

/** India Standard Time is a fixed UTC+05:30 (no DST). */
const IST_OFFSET_MS = (5 * 60 + 30) * 60 * 1000

/**
 * Today's business date in India (IST, UTC+05:30) as `YYYY-MM-DD`.
 * Use this instead of `new Date().toISOString().slice(0, 10)`, which is the UTC date and lags
 * India by a day between 00:00 and 05:30 IST.
 */
export function todayIST(now: Date = new Date()): string {
  return new Date(now.getTime() + IST_OFFSET_MS).toISOString().slice(0, 10)
}
