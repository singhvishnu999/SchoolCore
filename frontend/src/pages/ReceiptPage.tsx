import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { paymentsApi } from '@/api'
import { useAuth } from '@/context/AuthContext'
import { LoadingBlock, EmptyState, ErrorState } from '@/components/common/States'
import { ReceiptDocument } from '@/components/receipt/ReceiptDocument'
import { getErrorMessage, isNotFoundError } from '@/lib/errors'
import { useTenantKey } from '@/lib/tenant'
import { RECEIPT_LAYOUTS, getReceiptLayout, setReceiptLayout, type ReceiptLayout } from '@/lib/devicePrefs'
import { cx } from '@/lib/utils'

const PX_PER_MM = 96 / 25.4

/**
 * @page rules for the chosen layout. Thermal rolls have no fixed page length, so the page is sized to the measured
 * receipt (plus slack): the whole receipt prints on one "page" with no cut-off and no blank paper fed after it.
 */
export function receiptPageCss(layout: ReceiptLayout, contentHeightMm: number | null): string {
  const page = layout === 'a5'
    ? '@page { size: A5 portrait; margin: 10mm; }'
    : `@page { size: ${layout === 'thermal58' ? 58 : 80}mm ${contentHeightMm ?? 297}mm; margin: 0; }`
  return `${page}
@media print {
  html, body { background: #fff !important; }
  .min-h-screen { min-height: 0 !important; }
  main { padding: 0 !important; margin: 0 !important; max-width: none !important; }
  .receipt-doc { box-shadow: none !important; border: none !important; border-radius: 0 !important; margin: 0 !important; break-inside: avoid; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
  .receipt-doc.receipt-thermal, .receipt-doc.receipt-thermal * { color: #000 !important; }
  ${layout === 'a5' ? '.receipt-doc { max-width: none !important; padding: 0 !important; }' : ''}
}`
}

export function ReceiptPage() {
  const { id = '' } = useParams()
  const [searchParams, setSearchParams] = useSearchParams()
  const navigate = useNavigate()
  const { user } = useAuth()
  const tenantKey = useTenantKey()
  // A payment of another school is a 404 from the API, shown as "Receipt not found". The letterhead in the response is
  // always the payment's own school.
  const { data: receipt, isLoading, isError, error, refetch } = useQuery({
    queryKey: ['payment', id, 'receipt', tenantKey],
    queryFn: () => paymentsApi.receipt(id),
  })

  const [layout, setLayout] = useState<ReceiptLayout>(getReceiptLayout)
  const chooseLayout = (next: ReceiptLayout) => {
    setLayout(next)
    setReceiptLayout(next)
  }

  const documentRef = useRef<HTMLDivElement>(null)
  const [heightMm, setHeightMm] = useState<number | null>(null)
  useLayoutEffect(() => {
    const height = documentRef.current?.getBoundingClientRect().height ?? 0
    setHeightMm(height > 0 ? Math.ceil(height / PX_PER_MM) + 8 : null)
  }, [receipt, layout])

  const nextStudentRef = useRef<HTMLButtonElement>(null)
  const print = useCallback(() => {
    window.print()
    nextStudentRef.current?.focus()
  }, [])

  // /receipts/:id?print=1 (after collecting a fee): print once the receipt has loaded, exactly once. The flag is
  // dropped from the URL so a refresh or Back does not print again.
  const printRequested = searchParams.get('print') === '1'
  const autoPrinted = useRef(false)
  const printTimer = useRef<number>()
  useEffect(() => {
    if (!receipt || !printRequested || autoPrinted.current) return
    autoPrinted.current = true
    // Let the @page rules and the measured height land in the DOM before the dialog opens.
    printTimer.current = window.setTimeout(() => {
      setSearchParams((current) => {
        const next = new URLSearchParams(current)
        next.delete('print')
        return next
      }, { replace: true })
      print()
    }, 50)
  }, [receipt, printRequested, print, setSearchParams])
  useEffect(() => () => window.clearTimeout(printTimer.current), [])

  if (isLoading) return <LoadingBlock />
  if (isError && !isNotFoundError(error)) {
    return <ErrorState title="Receipt unavailable" hint={getErrorMessage(error, 'Server is unreachable. Please try again.')} onRetry={() => refetch()} />
  }
  if (!receipt) return <EmptyState title="Receipt not found" hint="It may have been removed, or it belongs to another school." />

  const { payment } = receipt
  const fallbackSchoolName = user?.schoolId === payment.schoolId ? user?.schoolName ?? undefined : undefined

  return (
    <div className="mx-auto max-w-3xl">
      <style>{receiptPageCss(layout, heightMm)}</style>
      <div className="mb-4 flex flex-wrap items-center justify-between gap-3 print:hidden">
        <Link to={`/students/${payment.studentId}`} className="text-sm text-ledger-goldDark hover:underline">← Back to ledger</Link>
        <div className="flex flex-wrap items-center gap-2">
          <button type="button" ref={nextStudentRef} onClick={() => navigate('/collect-fee')} className="btn-secondary">
            Next student
          </button>
          <button type="button" onClick={print} className="btn-gold">Print Receipt</button>
        </div>
      </div>

      <fieldset className="mb-4 flex flex-wrap items-center gap-2 text-sm print:hidden">
        <legend className="sr-only">Receipt layout</legend>
        <span className="text-ledger-muted" aria-hidden>Layout:</span>
        {RECEIPT_LAYOUTS.map((option) => (
          <label
            key={option.value}
            className={cx(
              'cursor-pointer rounded-full border px-3 py-1 focus-within:ring-2 focus-within:ring-ledger-gold',
              layout === option.value ? 'border-ledger-ink bg-ledger-ink text-ledger-paper' : 'border-ledger-line bg-white text-ledger-ink hover:bg-ledger-paperDark',
            )}
          >
            <input
              type="radio"
              name="receipt-layout"
              value={option.value}
              checked={layout === option.value}
              onChange={() => chooseLayout(option.value)}
              className="sr-only"
            />
            {option.label}
          </label>
        ))}
        <span className="text-xs text-ledger-muted">Remembered on this computer.</span>
      </fieldset>

      <ReceiptDocument ref={documentRef} receipt={receipt} layout={layout} fallbackSchoolName={fallbackSchoolName} />
    </div>
  )
}
