import { useState, type FormEvent } from 'react'
import { Navigate, useLocation, useNavigate } from 'react-router-dom'
import { useAuth } from '@/context/AuthContext'

export function LoginPage() {
  const { user, login } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [submitting, setSubmitting] = useState(false)

  const from = (location.state as { from?: Location })?.from?.pathname ?? '/'

  if (user) {
    return <Navigate to={from} replace />
  }

  async function handleSubmit(e: FormEvent) {
    e.preventDefault()
    setError(null)
    setSubmitting(true)
    try {
      await login(username, password)
      navigate(from, { replace: true })
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Login failed')
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <div className="min-h-screen flex items-center justify-center bg-ledger-ink px-4">
      <div className="w-full max-w-sm">
        <div className="text-center mb-8">
          <p className="font-display text-2xl font-semibold text-ledger-paper">Rohtas ERP</p>
          <p className="text-sm text-ledger-paper/60 mt-1">Fee Management System</p>
        </div>

        <form onSubmit={handleSubmit} className="card bg-ledger-paper p-6 space-y-4">
          <div>
            <label className="field-label" htmlFor="username">Username</label>
            <input
              id="username"
              className="field-input"
              value={username}
              onChange={(e) => setUsername(e.target.value)}
              placeholder="staff.meena"
              autoFocus
              required
            />
          </div>
          <div>
            <label className="field-label" htmlFor="password">Password</label>
            <input
              id="password"
              type="password"
              className="field-input"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              placeholder="••••••••"
              required
            />
          </div>

          {error && (
            <p className="text-sm text-ledger-rust bg-ledger-rust/10 rounded-md px-3 py-2">{error}</p>
          )}

          <button type="submit" disabled={submitting} className="btn-primary w-full">
            {submitting ? 'Signing in…' : 'Sign in'}
          </button>

          {/* Local demo accounts: only rendered (and only bundled) in dev builds. */}
          {import.meta.env.DEV && (
            <div className="pt-2 border-t border-ledger-line text-xs text-ledger-muted space-y-1">
              <p className="font-semibold uppercase tracking-wide">Dev seeded accounts</p>
              <p>admin.rps / Admin@2026!</p>
              <p>staff.meena / Staff@2026!</p>
              <p>vishnu.admin / Super@2026!</p>
            </div>
          )}
        </form>
      </div>
    </div>
  )
}
