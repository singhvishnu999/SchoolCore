import { useAuth } from '@/context/AuthContext'
import type { AuthUser } from '@/types'

/**
 * Multi-school (tenant) isolation helpers for the UI.
 *
 * The backend is the authority: Admin and Staff only ever get their own school's data, and any
 * schoolId they send is ignored. The UI mirrors that: only a SuperAdmin sees or picks a school,
 * and a non-SuperAdmin never sends a schoolId at all.
 */

type TenantUser = Pick<AuthUser, 'id' | 'role' | 'schoolId'> | null | undefined

export function isSuperAdmin(user: TenantUser): boolean {
  return user?.role === 'SuperAdmin'
}

/** The schoolId to send with a request: the SuperAdmin's selection, never anything for other roles. */
export function schoolIdForRequest(user: TenantUser, selectedSchoolId: string | null | undefined): string | undefined {
  return isSuperAdmin(user) ? selectedSchoolId || undefined : undefined
}

/** Identifies whose data a cached query holds (user + school). */
export function tenantKeyOf(user: TenantUser): string {
  return user ? `tenant:${user.id}:${user.schoolId ?? '*'}` : 'tenant:anonymous'
}

/**
 * Appended as the last element of every query key, so cached data from one user/school can never be
 * read by another (even a request still in flight at logout lands under the old user's key).
 * Being the last element keeps prefix invalidation such as `['students']` working.
 */
export function useTenantKey(): string {
  const { user } = useAuth()
  return tenantKeyOf(user)
}
