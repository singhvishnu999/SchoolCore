import { useEffect, useRef, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useAuth } from '@/context/AuthContext'
import { ChangePasswordDialog } from '@/components/auth/ChangePasswordDialog'
import { getErrorMessage } from '@/lib/errors'

/** How long an API problem toast stays up before closing itself. */
export const TOAST_DURATION_MS = 8000

function ApiProblemToast({ problem, onClose }: { problem: any; onClose: () => void }) {
  if (!problem) return null
  // `detail` may be the raw response body (e.g. { message }) rather than a string; never render an object.
  const title = typeof problem.title === 'string' && problem.title ? problem.title : 'Server error'
  const detail = getErrorMessage({ problem: { detail: problem.detail } }, '')
  return (
    <div role="alert" className="fixed right-6 top-20 z-50 w-96 rounded shadow px-4 py-3 bg-white border border-ledger-line">
      <div className="font-semibold text-sm text-ledger-ink">{title}</div>
      <div className="text-xs text-ledger-muted mt-1">{detail === title ? '' : detail}</div>
      <div className="text-right mt-2">
        <button onClick={onClose} className="text-sm text-ledger-gold">Close</button>
      </div>
    </div>
  )
}

export function Topbar({ title, onToggleSidebar }: { title: string; onToggleSidebar: () => void }) {
  const { user, logout } = useAuth()
  const navigate = useNavigate()
  const [menuOpen, setMenuOpen] = useState(false)
  const [changePasswordOpen, setChangePasswordOpen] = useState(false)
  const [apiProblem, setApiProblem] = useState<any | null>(null)
  const toastTimer = useRef<ReturnType<typeof setTimeout> | null>(null)

  const clearToastTimer = () => {
    if (toastTimer.current) {
      clearTimeout(toastTimer.current)
      toastTimer.current = null
    }
  }

  useEffect(() => {
    const handler = (e: Event) => {
      const d = (e as CustomEvent).detail
      if (!d || d.kind === 'validation') return
      setApiProblem(d.problem ?? { detail: 'Unknown API problem' })
      // Restart the timer so an older toast's timer can never close this newer toast early.
      clearToastTimer()
      toastTimer.current = setTimeout(() => {
        toastTimer.current = null
        setApiProblem(null)
      }, TOAST_DURATION_MS)
    }
    window.addEventListener('apiProblem', handler as EventListener)
    return () => {
      window.removeEventListener('apiProblem', handler as EventListener)
      clearToastTimer()
    }
  }, [])

  const closeToast = () => {
    clearToastTimer()
    setApiProblem(null)
  }

  return (
    <header className="flex items-center justify-between border-b border-ledger-line bg-ledger-paper/95 backdrop-blur px-4 py-4 sm:px-6 sticky top-0 z-10 print:hidden">
      <div className="flex items-center gap-3">
        <button
          type="button"
          onClick={onToggleSidebar}
          className="inline-flex h-10 w-10 items-center justify-center rounded-full border border-ledger-line bg-white text-lg text-ledger-ink shadow-sm md:hidden"
          aria-label="Toggle navigation"
        >
          ☰
        </button>
        <h1 className="font-display text-xl font-semibold text-ledger-ink">{title}</h1>
      </div>
      <div className="relative">
        <button
          onClick={() => setMenuOpen((v) => !v)}
          aria-haspopup="menu"
          aria-expanded={menuOpen}
          className="flex items-center gap-2 rounded-full border border-ledger-line bg-white px-3 py-1.5 text-sm hover:border-ledger-gold"
        >
          <span className="flex h-6 w-6 items-center justify-center rounded-full bg-ledger-gold text-xs font-semibold text-ledger-ink">
            {user?.username?.[0]?.toUpperCase() ?? '?'}
          </span>
          <span className="hidden sm:inline">{user?.username}</span>
          <span className="stamp-badge bg-ledger-ink/5 text-ledger-ink text-[10px]">{user?.role}</span>
        </button>
        {menuOpen && (
          <div role="menu" className="absolute right-0 mt-2 w-44 rounded-md border border-ledger-line bg-white shadow-stamp py-1">
            <button
              role="menuitem"
              onClick={() => {
                setMenuOpen(false)
                setChangePasswordOpen(true)
              }}
              className="w-full text-left px-3 py-2 text-sm text-ledger-ink hover:bg-ledger-paperDark"
            >
              Change password
            </button>
            <button
              role="menuitem"
              onClick={() => {
                logout()
                // Go to the login page without a "from" location: the next person to sign in (possibly another user or
                // school) starts on the dashboard instead of being sent to the page the previous user was on.
                navigate('/login', { replace: true })
              }}
              className="w-full text-left px-3 py-2 text-sm text-ledger-rust hover:bg-ledger-paperDark"
            >
              Log out
            </button>
          </div>
        )}
        <ApiProblemToast problem={apiProblem} onClose={closeToast} />
      </div>
      {changePasswordOpen && <ChangePasswordDialog onClose={() => setChangePasswordOpen(false)} />}
    </header>
  )
}
