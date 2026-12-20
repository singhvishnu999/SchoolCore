/**
 * Per-device (per browser) preferences kept in localStorage. Printers belong to a counter, not to a school or user,
 * so these are deliberately not stored in the database.
 */

export type ReceiptLayout = 'a5' | 'thermal80' | 'thermal58'

export const RECEIPT_LAYOUTS: { value: ReceiptLayout; label: string }[] = [
  { value: 'a5', label: 'A5 sheet' },
  { value: 'thermal80', label: 'Thermal 80 mm' },
  { value: 'thermal58', label: 'Thermal 58 mm' },
]

export const RECEIPT_LAYOUT_KEY = 'schoolcore.receiptLayout'
export const AUTO_PRINT_KEY = 'schoolcore.collectFee.autoPrint'

function read(key: string): string | null {
  try {
    return window.localStorage.getItem(key)
  } catch {
    return null
  }
}

function write(key: string, value: string) {
  try {
    window.localStorage.setItem(key, value)
  } catch {
    // Storage disabled (private mode, quota): the choice just isn't remembered.
  }
}

export function getReceiptLayout(): ReceiptLayout {
  const stored = read(RECEIPT_LAYOUT_KEY)
  return RECEIPT_LAYOUTS.some((l) => l.value === stored) ? (stored as ReceiptLayout) : 'a5'
}

export function setReceiptLayout(layout: ReceiptLayout) {
  write(RECEIPT_LAYOUT_KEY, layout)
}

export function getAutoPrint(): boolean {
  return read(AUTO_PRINT_KEY) === '1'
}

export function setAutoPrint(enabled: boolean) {
  write(AUTO_PRINT_KEY, enabled ? '1' : '0')
}
