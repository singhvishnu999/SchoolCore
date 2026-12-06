import type { AppUser, AuthUser, Role } from '@/types'

/**
 * User-management permission policy. Mirrors the backend exactly; the backend is still the authority
 * (e.g. it alone enforces "keep at least one active SuperAdmin").
 *
 * - SuperAdmin manages everyone except themselves: create any role, edit role + school + remarks,
 *   reset password, enable/disable, delete.
 * - Admin manages only Staff users of their own school (remarks, password, enable/disable, delete)
 *   and may create only Staff in their own school. Nothing on other Admins or SuperAdmins.
 * - Staff (or nobody signed in) manages no one.
 * - Nobody manages their own account from the Users page (they use Change password instead).
 */

export type PermissionActor = Pick<AuthUser, 'id' | 'role' | 'schoolId'> | null | undefined
export type PermissionTarget = Pick<AppUser, 'id' | 'role' | 'schoolId'>

export const ALL_ROLES: readonly Role[] = ['SuperAdmin', 'Admin', 'Staff']

/** Edit, reset password, enable/disable and delete are all gated by this. */
export function canManageUser(actor: PermissionActor, target: PermissionTarget): boolean {
  if (!actor || actor.id === target.id) return false
  if (actor.role === 'SuperAdmin') return true
  if (actor.role === 'Admin') return target.role === 'Staff' && !!actor.schoolId && target.schoolId === actor.schoolId
  return false
}

/** Whether the actor may change the target's role and school (Admins may only edit remarks). */
export function canChangeRole(actor: PermissionActor, target: PermissionTarget): boolean {
  return actor?.role === 'SuperAdmin' && canManageUser(actor, target)
}

/** Roles the actor may give to a new user. */
export function allowedRolesToAssign(actor: PermissionActor): Role[] {
  if (actor?.role === 'SuperAdmin') return [...ALL_ROLES]
  if (actor?.role === 'Admin') return ['Staff']
  return []
}

/** Only SuperAdmin chooses a school; Admin's new users always land in the Admin's own school. */
export function canChooseSchool(actor: PermissionActor): boolean {
  return actor?.role === 'SuperAdmin'
}
