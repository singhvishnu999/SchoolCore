import { createContext, useContext, useEffect, useState, type ReactNode } from 'react'
import type { AuthUser, Role } from '@/types'
import { auth } from '@/api'
import { clearAuthStorage, LOGOUT_EVENT } from '@/lib/authStorage'

interface AuthContextValue {
  user: AuthUser | null
  loading: boolean
  login: (username: string, password: string) => Promise<void>
  logout: () => void
  hasRole: (...roles: Role[]) => boolean
}

const AuthContext = createContext<AuthContextValue | undefined>(undefined)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<AuthUser | null>(null)
  const [loading, setLoading] = useState(true)

  useEffect(() => {
    let active = true

    async function hydrateAuth() {
      try {
        const { user: currentUser } = await auth.getCurrentUser()
        if (active) {
          setUser(currentUser as AuthUser)
        }
      } catch {
        if (active) {
          setUser(null)
        }
      } finally {
        if (active) {
          setLoading(false)
        }
      }
    }

    void hydrateAuth()
    return () => {
      active = false
    }
  }, [])

  useEffect(() => {
    const handleLogout = () => setUser(null)
    window.addEventListener(LOGOUT_EVENT, handleLogout)
    return () => window.removeEventListener(LOGOUT_EVENT, handleLogout)
  }, [])

  async function login(username: string, password: string) {
    try {
      const { user: loggedInUser } = await auth.login(username, password)
      setUser(loggedInUser as AuthUser)
    } catch (error: any) {
      const message = error?.problem?.detail || error?.validation?.message || 'Invalid username or password.'
      throw new Error(message)
    }
  }

  function logout() {
    void auth.logout().catch(() => undefined)
    clearAuthStorage()
    setUser(null)
  }

  function hasRole(...roles: Role[]) {
    return !!user && roles.includes(user.role)
  }

  return (
    <AuthContext.Provider value={{ user, loading, login, logout, hasRole }}>
      {children}
    </AuthContext.Provider>
  )
}

export function useAuth() {
  const ctx = useContext(AuthContext)
  if (!ctx) throw new Error('useAuth must be used within AuthProvider')
  return ctx
}
