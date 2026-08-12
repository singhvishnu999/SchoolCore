export function LoadingBlock({ label = 'Loading…' }: { label?: string }) {
  return (
    <div className="flex items-center justify-center py-16 text-sm text-ledger-muted">
      <span className="inline-block h-4 w-4 animate-spin rounded-full border-2 border-ledger-gold border-t-transparent mr-2" />
      {label}
    </div>
  )
}

export function EmptyState({ title, hint }: { title: string; hint?: string }) {
  return (
    <div className="flex flex-col items-center justify-center py-16 text-center">
      <p className="font-display text-lg text-ledger-ink">{title}</p>
      {hint && <p className="mt-1 text-sm text-ledger-muted max-w-sm">{hint}</p>}
    </div>
  )
}

export function ErrorState({
  title = 'Unable to load data',
  hint = 'The server is unreachable. Please check your connection and try again.',
  retryLabel = 'Retry',
  onRetry,
}: {
  title?: string
  hint?: string
  retryLabel?: string
  onRetry?: () => void
}) {
  return (
    <div className="flex flex-col items-center justify-center py-16 text-center">
      <p className="font-display text-lg text-ledger-ink">{title}</p>
      <p className="mt-2 text-sm text-ledger-muted max-w-sm">{hint}</p>
      {onRetry && (
        <button onClick={onRetry} className="btn-gold mt-4">
          {retryLabel}
        </button>
      )}
    </div>
  )
}
