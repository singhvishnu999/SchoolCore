import { useEffect, useId, type ReactNode } from 'react'
import { createPortal } from 'react-dom'

/**
 * Minimal accessible modal dialog (Escape or backdrop click closes it).
 * Portalled to <body> so ancestors with transforms / backdrop-filter (e.g. the sticky Topbar) can't clip it.
 */
export function Modal({ title, onClose, children }: { title: string; onClose: () => void; children: ReactNode }) {
  const titleId = useId()

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [onClose])

  return createPortal(
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/40 px-4" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose() }}>
      <div role="dialog" aria-modal="true" aria-labelledby={titleId} className="w-full max-w-md rounded-lg border border-ledger-line bg-white p-6">
        <h2 id={titleId} className="font-display text-lg font-semibold text-ledger-ink">{title}</h2>
        <div className="mt-4">{children}</div>
      </div>
    </div>,
    document.body,
  )
}
