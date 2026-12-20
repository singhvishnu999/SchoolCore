import type { ReactNode } from 'react'

/** Error text under a field; `id` is what the input's aria-describedby points at. */
export function FieldError({ id, message }: { id: string; message?: string }) {
  if (!message) return null
  return (
    <p id={id} className="mt-1 text-xs text-ledger-rust">
      {message}
    </p>
  )
}

/** A step's error that belongs to no single field. */
export function StepError({ message }: { message?: string | null }) {
  if (!message) return null
  return (
    <div role="alert" className="rounded bg-ledger-rust/10 px-3 py-2 text-sm text-ledger-rust">
      {message}
    </div>
  )
}

export function StepHeader({ title, children }: { title: string; children?: ReactNode }) {
  return (
    <div>
      <h2 className="font-display text-lg font-semibold text-ledger-ink">{title}</h2>
      {children ? <div className="mt-1 text-sm text-ledger-muted">{children}</div> : null}
    </div>
  )
}

/** Back / skip / save buttons at the bottom of a step. */
export function StepActions({
  onBack,
  onSkip,
  skipLabel = 'Skip this step',
  saving,
  submitLabel = 'Save & continue',
  submitDisabled,
}: {
  onBack?: () => void
  onSkip?: () => void
  skipLabel?: string
  saving?: boolean
  submitLabel?: string
  submitDisabled?: boolean
}) {
  return (
    <div className="flex flex-wrap items-center gap-3 border-t border-ledger-line pt-4">
      {onBack ? (
        <button type="button" className="btn-secondary" onClick={onBack} disabled={saving}>
          Back
        </button>
      ) : null}
      <div className="flex-1" />
      {onSkip ? (
        <button type="button" className="btn-secondary" onClick={onSkip} disabled={saving}>
          {skipLabel}
        </button>
      ) : null}
      <button type="submit" className="btn-gold" disabled={saving || submitDisabled}>
        {saving ? 'Saving…' : submitLabel}
      </button>
    </div>
  )
}
