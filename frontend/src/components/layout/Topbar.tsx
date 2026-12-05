import { useState } from 'react'
import { useAuth } from '@/context/AuthContext'
import { useEffect } from 'react'

function ApiProblemToast({ problem, onClose }: { problem: any; onClose: () => void }) {
  if (!problem) return null
  return (
    <div className="fixed right-6 top-20 z-50 w-96 rounded shadow px-4 py-3 bg-white border border-ledger-line">
      <div className="font-semibold text-sm text-ledger-ink">{problem.title ?? 'Server error'}</div>
      <div className="text-xs text-ledger-muted mt-1">{problem.detail ?? ''}</div>
      <div className="text-right mt-2">
        <button onClick={onClose} className="text-sm text-ledger-gold">Close</button>
      </div>
    </div>
  )
}

export function Topbar({ title, onToggleSidebar }: { title: string; onToggleSidebar: () => void }) {
  const { user, logout } = useAuth()
  const [menuOpen, setMenuOpen] = useState(false)
  const [apiProblem, setApiProblem] = useState<any | null>(null)

  useEffect(() => {
    const handler = (e: Event) => {
      // @ts-ignore
      const d = e?.detail
      if (!d || d.kind === 'validation') return
      setApiProblem(d.problem ?? { detail: 'Unknown API problem' })
      setTimeout(() => setApiProblem(null), 8000)
    }
    window.addEventListener('apiProblem', handler as EventListener)
    return () => window.removeEventListener('apiProblem', handler as EventListener)
  }, [])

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
          className="flex items-center gap-2 rounded-full border border-ledger-line bg-white px-3 py-1.5 text-sm hover:border-ledger-gold"
        >
          <span className="flex h-6 w-6 items-center justify-center rounded-full bg-ledger-gold text-xs font-semibold text-ledger-ink">
            {user?.username?.[0]?.toUpperCase() ?? '?'}
          </span>
          <span className="hidden sm:inline">{user?.username}</span>
          <span className="stamp-badge bg-ledger-ink/5 text-ledger-ink text-[10px]">{user?.role}</span>
        </button>
        {menuOpen && (
          <div className="absolute right-0 mt-2 w-40 rounded-md border border-ledger-line bg-white shadow-stamp py-1">
            <button
              onClick={logout}
              className="w-full text-left px-3 py-2 text-sm text-ledger-rust hover:bg-ledger-paperDark"
            >
              Log out
            </button>
          </div>
        )}
        <ApiProblemToast problem={apiProblem} onClose={() => setApiProblem(null)} />
      </div>
    </header>
  )
}
