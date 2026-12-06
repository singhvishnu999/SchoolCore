/** Prev / next pager showing "Page X of Y". */
export function Pagination({ page, pageSize, total, onPageChange, disabled }: {
  page: number
  pageSize: number
  total: number
  onPageChange: (page: number) => void
  disabled?: boolean
}) {
  const totalPages = totalPagesOf(total, pageSize)
  return (
    <nav aria-label="Pagination" className="flex items-center justify-between gap-3 px-4 py-3 text-sm text-ledger-muted">
      <span>{total} {total === 1 ? 'record' : 'records'}</span>
      <div className="flex items-center gap-3">
        <button type="button" className="btn-secondary" disabled={disabled || page <= 1} onClick={() => onPageChange(page - 1)}>
          Previous
        </button>
        <span aria-live="polite">Page {Math.min(page, totalPages)} of {totalPages}</span>
        <button type="button" className="btn-secondary" disabled={disabled || page >= totalPages} onClick={() => onPageChange(page + 1)}>
          Next
        </button>
      </div>
    </nav>
  )
}

export function totalPagesOf(total: number, pageSize: number) {
  return Math.max(1, Math.ceil(total / Math.max(1, pageSize)))
}
