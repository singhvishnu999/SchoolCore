import { forwardRef, type ReactNode } from 'react'
import type { Receipt } from '@/types'
import type { ReceiptLayout } from '@/lib/devicePrefs'
import { amountInWords } from '@/lib/amountInWords'
import { cx, formatCurrency, formatDate } from '@/lib/utils'

interface Props {
  receipt: Receipt
  layout: ReceiptLayout
  /** Used only when the API has no name for the school (e.g. it was renamed to blank). */
  fallbackSchoolName?: string
}

type Item = Receipt['items'][number]

/** "Apr 2026" for a yyyy-MM-dd due date (read as a calendar date, never shifted by time zone). */
function monthYear(date?: string | null): string | null {
  if (!date || !/^\d{4}-\d{2}-\d{2}/.test(date)) return null
  const d = new Date(`${date.slice(0, 10)}T00:00:00Z`)
  return d.toLocaleDateString('en-IN', { month: 'short', year: 'numeric', timeZone: 'UTC' })
}

function itemLabel(item: Item): { title: string; detail: string | null } {
  const month = monthYear(item.dueDate)
  const title = month ? `${item.chargeTypeName} (${month})` : item.chargeTypeName
  // Generated charges are described as "Tuition — 2026-04"; only show descriptions that add something.
  const description = item.description?.trim()
  const detail = description && !description.toLowerCase().startsWith(item.chargeTypeName.toLowerCase()) ? description : null
  return { title, detail }
}

function itemsOf(receipt: Receipt): Item[] {
  if (receipt.items?.length) return receipt.items
  return receipt.payment.allocations.map((a) => ({ studentChargeId: a.studentChargeId, chargeTypeName: a.chargeTypeName, description: null, dueDate: null, amountApplied: a.amountApplied }))
}

/** The printable receipt, in the chosen layout. The page around it supplies the @page rules. */
export const ReceiptDocument = forwardRef<HTMLDivElement, Props>(function ReceiptDocument({ receipt, layout, fallbackSchoolName }, ref) {
  return layout === 'a5'
    ? <A5Receipt ref={ref} receipt={receipt} fallbackSchoolName={fallbackSchoolName} />
    : <ThermalReceipt ref={ref} receipt={receipt} width={layout === 'thermal58' ? 58 : 80} fallbackSchoolName={fallbackSchoolName} />
})

function receiptFacts(receipt: Receipt, fallbackSchoolName?: string) {
  const { payment, school } = receipt
  return {
    payment,
    schoolName: school?.name?.trim() || fallbackSchoolName || 'Fee Receipt',
    address: school?.address?.trim() || school?.location?.trim() || null,
    phone: school?.phone?.trim() || null,
    voided: payment.status === 'Voided',
    items: itemsOf(receipt),
    words: amountInWords(payment.amountReceived),
  }
}

const A5Receipt = forwardRef<HTMLDivElement, Omit<Props, 'layout'>>(function A5Receipt({ receipt, fallbackSchoolName }, ref) {
  const { payment, schoolName, address, phone, voided, items, words } = receiptFacts(receipt, fallbackSchoolName)
  return (
    <div
      ref={ref}
      data-testid="receipt-document"
      data-layout="a5"
      className="receipt-doc relative mx-auto w-full max-w-[148mm] overflow-hidden rounded-lg border border-ledger-line bg-white p-[8mm] text-ledger-ink shadow-sm"
    >
      {voided && (
        <div aria-hidden className="pointer-events-none absolute inset-0 flex items-center justify-center">
          <span className="receipt-watermark -rotate-[30deg] select-none text-[34mm] font-black tracking-widest text-ledger-rust/15">VOID</span>
        </div>
      )}

      <header className="relative border-b-2 border-ledger-ink pb-3 text-center">
        <p className="font-display text-xl font-semibold leading-tight">{schoolName}</p>
        {address && <p className="text-xs text-ledger-muted">{address}</p>}
        {phone && <p className="text-xs text-ledger-muted">Phone: {phone}</p>}
        <p className="mt-2 text-sm font-semibold uppercase tracking-[0.2em]">Fee Receipt</p>
      </header>

      {voided && <VoidBanner className="relative mt-3" />}

      <div className="relative mt-3 flex justify-between text-sm">
        <p>Receipt No. <span className="font-mono font-semibold">{payment.receiptNo}</span></p>
        <p>Date: <span className="font-semibold">{formatDate(payment.paymentDate)}</span></p>
      </div>

      <dl className="relative mt-3 grid grid-cols-2 gap-x-6 gap-y-1.5 text-sm">
        <Field label="Student">{payment.studentName}</Field>
        <Field label="Admission No.">{payment.admissionNo}</Field>
        <Field label="Class">{payment.className}</Field>
        <Field label="Father's Name">{receipt.fatherName || '—'}</Field>
      </dl>

      <table className="relative mt-4 w-full text-sm">
        <thead>
          <tr className="border-y border-ledger-ink text-xs uppercase tracking-wide">
            <th className="py-1.5 text-left font-semibold">Particulars</th>
            <th className="py-1.5 text-right font-semibold">Amount</th>
          </tr>
        </thead>
        <tbody>
          {items.map((item, index) => {
            const { title, detail } = itemLabel(item)
            return (
              <tr key={`${item.studentChargeId}-${index}`} className="border-b border-ledger-line/70 align-top">
                <td className="py-1.5">
                  {title}
                  {detail && <span className="block text-xs text-ledger-muted">{detail}</span>}
                </td>
                <td className="py-1.5 text-right font-mono">{formatCurrency(item.amountApplied)}</td>
              </tr>
            )
          })}
          {payment.concessionGiven > 0 && (
            <tr className="border-b border-ledger-line/70">
              <td className="py-1.5">Concession</td>
              <td className="py-1.5 text-right font-mono">− {formatCurrency(payment.concessionGiven)}</td>
            </tr>
          )}
        </tbody>
      </table>

      <div className="relative mt-2 flex items-center justify-between border-b-2 border-ledger-ink pb-2">
        <span className="font-semibold">Total Received</span>
        <span className="font-display text-xl font-semibold" data-testid="receipt-total">{formatCurrency(payment.amountReceived)}</span>
      </div>
      <p className="relative mt-2 text-sm" data-testid="amount-in-words"><span className="text-ledger-muted">In words: </span><span className="font-medium">{words}</span></p>

      <dl className="relative mt-3 grid grid-cols-2 gap-x-6 gap-y-1.5 text-sm">
        <Field label="Payment Mode">{payment.mode}</Field>
        <Field label="Received By">{payment.receivedBy}</Field>
        {receipt.balanceDue != null && (
          <Field label={`Balance due as on ${formatDate(receipt.balanceAsOf)}`}>{formatCurrency(receipt.balanceDue)}</Field>
        )}
        {payment.remarks && <Field label="Remarks">{payment.remarks}</Field>}
      </dl>

      {voided && <VoidBanner className="relative mt-4" />}

      <div className="relative mt-10 flex items-end justify-between text-xs text-ledger-muted">
        <p>Computer-generated receipt.</p>
        <p className="border-t border-ledger-ink px-6 pt-1 text-ledger-ink">Authorised Signatory</p>
      </div>
    </div>
  )
})

function Field({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div>
      <dt className="text-xs text-ledger-muted">{label}</dt>
      <dd className="font-medium break-words">{children}</dd>
    </div>
  )
}

function VoidBanner({ className }: { className?: string }) {
  return (
    <p
      role="status"
      className={cx('receipt-void rounded border-2 border-ledger-rust px-3 py-1 text-center text-sm font-bold uppercase tracking-widest text-ledger-rust', className)}
    >
      VOID — cancelled, not valid
    </p>
  )
}

const ThermalReceipt = forwardRef<HTMLDivElement, Omit<Props, 'layout'> & { width: 58 | 80 }>(function ThermalReceipt({ receipt, width, fallbackSchoolName }, ref) {
  const { payment, schoolName, address, phone, voided, items, words } = receiptFacts(receipt, fallbackSchoolName)
  const narrow = width === 58
  return (
    <div
      ref={ref}
      data-testid="receipt-document"
      data-layout={narrow ? 'thermal58' : 'thermal80'}
      className={cx(
        'receipt-doc receipt-thermal mx-auto bg-white font-mono leading-snug text-black shadow-sm [overflow-wrap:anywhere]',
        // Printable width of a 80 mm roll is ~72 mm and of a 58 mm roll ~48 mm: the side padding keeps text inside it.
        narrow ? 'w-[58mm] px-[5mm] py-[3mm] text-[10px]' : 'w-[80mm] px-[4mm] py-[3mm] text-[11.5px]',
      )}
    >
      <div className="text-center">
        <p className={cx('font-bold leading-tight', narrow ? 'text-[12px]' : 'text-[14px]')}>{schoolName}</p>
        {address && <p>{address}</p>}
        {phone && <p>Ph: {phone}</p>}
        <p className="mt-1 font-bold tracking-widest">FEE RECEIPT</p>
      </div>
      {voided && <ThermalVoid />}
      <Rule />
      <Line label="Receipt">{payment.receiptNo}</Line>
      <Line label="Date">{formatDate(payment.paymentDate)}</Line>
      <Rule />
      <p className="font-bold">{payment.studentName}</p>
      <Line label="Adm. No.">{payment.admissionNo}</Line>
      <Line label="Class">{payment.className}</Line>
      {receipt.fatherName && <Line label="Father">{receipt.fatherName}</Line>}
      <Rule />
      {items.map((item, index) => {
        const { title, detail } = itemLabel(item)
        return (
          <div key={`${item.studentChargeId}-${index}`}>
            <Line label={title}>{formatCurrency(item.amountApplied)}</Line>
            {detail && <p className="pl-2 text-[0.9em]">{detail}</p>}
          </div>
        )
      })}
      {payment.concessionGiven > 0 && <Line label="Concession">− {formatCurrency(payment.concessionGiven)}</Line>}
      <Rule />
      <div className="flex justify-between gap-2 font-bold text-[1.2em]">
        <span>TOTAL</span>
        <span data-testid="receipt-total">{formatCurrency(payment.amountReceived)}</span>
      </div>
      <p className="mt-1" data-testid="amount-in-words">{words}</p>
      <Rule />
      <Line label="Mode">{payment.mode}</Line>
      <Line label="Received by">{payment.receivedBy}</Line>
      {receipt.balanceDue != null && (
        <Line label={`Balance due (${formatDate(receipt.balanceAsOf)})`}>{formatCurrency(receipt.balanceDue)}</Line>
      )}
      {payment.remarks && <p>Remarks: {payment.remarks}</p>}
      {voided && <ThermalVoid />}
      <Rule />
      <p className="text-center">Computer-generated receipt</p>
    </div>
  )
})

function Line({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className="flex justify-between gap-2">
      <span>{label}</span>
      <span className="text-right">{children}</span>
    </div>
  )
}

function Rule() {
  return <div aria-hidden className="my-1 border-t border-dashed border-black" />
}

function ThermalVoid() {
  return (
    <p role="status" className="receipt-void my-1 border-2 border-black py-0.5 text-center font-bold tracking-widest">
      *** VOID — NOT VALID ***
    </p>
  )
}
