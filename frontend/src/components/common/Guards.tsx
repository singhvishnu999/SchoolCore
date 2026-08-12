import { Navigate, Outlet, useLocation } from 'react-router-dom'
import { useAuth } from '@/context/AuthContext'
import type { Role } from '@/types'

export function ProtectedRoute() {
  const { user, loading } = useAuth()
  const location = useLocation()

  if (loading) return null
  if (!user) return <Navigate to="/login" state={{ from: location }} replace />
  return <Outlet />
}

export function RoleGuard({ roles, children }: { roles: Role[]; children: React.ReactNode }) {
  const { user, hasRole } = useAuth()

  if (!user) {
    return <Navigate to="/login" replace />
  }

  if (!hasRole(...roles)) {
    return (
      <div className="card p-8 text-center">
        <p className="font-display text-lg text-ledger-ink">Restricted</p>
        <p className="mt-1 text-sm text-ledger-muted">
          Your role doesn't have access to this screen. Ask an Admin if you believe this is a mistake.
        </p>
      </div>
    )
  }
  return <>{children}</>
}
