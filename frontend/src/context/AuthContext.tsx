import { createContext, useContext, useEffect, useState, type ReactNode } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import type { AuthUser, Role } from '@/types'
import { auth } from '@/api'
import { clearAuthStorage, LOGOUT_EVENT } from '@/lib/authStorage'

interface AuthContextValue {
  user: AuthUser | null
  loading: boolean
  login: (username: string, password: string) => Promise<void>
  logout: () => void
  /** Re-reads the signed-in user from /auth/me (e.g. after their school was renamed). */
  refreshUser: () => Promise<void>
  hasRole: (...roles: Role[]) => boolean
}

const AuthContext = createContext<AuthContextValue | undefined>(undefined)

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<AuthUser | null>(null)
  const [loading, setLoading] = useState(true)
  const queryClient = useQueryClient()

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
    // Drop cached server data so the next user (possibly another school) never sees it.
    const handleLogout = () => {
      queryClient.clear()
      setUser(null)
    }
    window.addEventListener(LOGOUT_EVENT, handleLogout)
    return () => window.removeEventListener(LOGOUT_EVENT, handleLogout)
  }, [queryClient])

  async function login(username: string, password: string) {
    try {
      const { user: loggedInUser } = await auth.login(username, password)
      queryClient.clear()
      setUser(loggedInUser as AuthUser)
    } catch (error: any) {
      const status = error?.problem?.status ?? error?.original?.response?.status ?? error?.response?.status
      if (status === 429) {
        throw new Error('Too many failed login attempts. Please wait 10 minutes and try again.')
      }
      // No HTTP status means the request never got an answer (server down, network or browser policy block):
      // don't tell the user their password is wrong.
      if (status === undefined && !error?.problem && !error?.validation) {
        throw new Error('Could not reach the server. Check your connection and try again.')
      }
      if (typeof status === 'number' && status >= 500) {
        throw new Error('The server had a problem signing you in. Please try again in a moment.')
      }
      const message = error?.problem?.detail || error?.validation?.message || 'Invalid username or password.'
      throw new Error(message)
    }
  }

  async function refreshUser() {
    try {
      const { user: currentUser } = await auth.getCurrentUser()
      setUser((currentUser as AuthUser) ?? null)
    } catch {
      // Keep the current session; a 401 is handled globally by the API client.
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
    <AuthContext.Provider value={{ user, loading, login, logout, refreshUser, hasRole }}>
      {children}
    </AuthContext.Provider>
  )
}

export function useAuth() {
  const ctx = useContext(AuthContext)
  if (!ctx) throw new Error('useAuth must be used within AuthProvider')
  return ctx
}
