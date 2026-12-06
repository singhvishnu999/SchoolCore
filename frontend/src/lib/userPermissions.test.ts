import { describe, expect, it } from 'vitest'
import type { Role } from '@/types'
import { allowedRolesToAssign, canChangeRole, canChooseSchool, canManageUser, type PermissionActor, type PermissionTarget } from './userPermissions'

const actors: Record<Role, NonNullable<PermissionActor>> = {
  SuperAdmin: { id: 'actor-super', role: 'SuperAdmin', schoolId: null },
  Admin: { id: 'actor-admin', role: 'Admin', schoolId: 'school-1' },
  Staff: { id: 'actor-staff', role: 'Staff', schoolId: 'school-1' },
}

const targets: Record<string, PermissionTarget> = {
  superAdmin: { id: 't-super', role: 'SuperAdmin', schoolId: null },
  adminSameSchool: { id: 't-admin-1', role: 'Admin', schoolId: 'school-1' },
  adminOtherSchool: { id: 't-admin-2', role: 'Admin', schoolId: 'school-2' },
  staffSameSchool: { id: 't-staff-1', role: 'Staff', schoolId: 'school-1' },
  staffOtherSchool: { id: 't-staff-2', role: 'Staff', schoolId: 'school-2' },
}

type Expect = Record<keyof typeof targets | 'self', boolean>

const manageMatrix: Record<Role, Expect> = {
  SuperAdmin: { superAdmin: true, adminSameSchool: true, adminOtherSchool: true, staffSameSchool: true, staffOtherSchool: true, self: false },
  Admin: { superAdmin: false, adminSameSchool: false, adminOtherSchool: false, staffSameSchool: true, staffOtherSchool: false, self: false },
  Staff: { superAdmin: false, adminSameSchool: false, adminOtherSchool: false, staffSameSchool: false, staffOtherSchool: false, self: false },
}

const changeRoleMatrix: Record<Role, Expect> = {
  SuperAdmin: { superAdmin: true, adminSameSchool: true, adminOtherSchool: true, staffSameSchool: true, staffOtherSchool: true, self: false },
  Admin: { superAdmin: false, adminSameSchool: false, adminOtherSchool: false, staffSameSchool: false, staffOtherSchool: false, self: false },
  Staff: { superAdmin: false, adminSameSchool: false, adminOtherSchool: false, staffSameSchool: false, staffOtherSchool: false, self: false },
}

function targetFor(actorRole: Role, key: keyof Expect): PermissionTarget {
  return key === 'self' ? actors[actorRole] : targets[key]
}

describe('userPermissions', () => {
  for (const actorRole of Object.keys(manageMatrix) as Role[]) {
    for (const key of Object.keys(manageMatrix[actorRole]) as (keyof Expect)[]) {
      it(`canManageUser: ${actorRole} -> ${key} is ${manageMatrix[actorRole][key]}`, () => {
        expect(canManageUser(actors[actorRole], targetFor(actorRole, key))).toBe(manageMatrix[actorRole][key])
      })
      it(`canChangeRole: ${actorRole} -> ${key} is ${changeRoleMatrix[actorRole][key]}`, () => {
        expect(canChangeRole(actors[actorRole], targetFor(actorRole, key))).toBe(changeRoleMatrix[actorRole][key])
      })
    }
  }

  it('denies everything without a signed-in actor', () => {
    for (const target of Object.values(targets)) {
      expect(canManageUser(null, target)).toBe(false)
      expect(canChangeRole(undefined, target)).toBe(false)
    }
    expect(allowedRolesToAssign(null)).toEqual([])
    expect(canChooseSchool(null)).toBe(false)
  })

  it('an Admin without a school manages nobody (even school-less Staff)', () => {
    const orphanAdmin = { id: 'a', role: 'Admin' as const, schoolId: null }
    expect(canManageUser(orphanAdmin, { id: 's', role: 'Staff', schoolId: null })).toBe(false)
  })

  it('allowedRolesToAssign: SuperAdmin all roles, Admin only Staff, Staff none', () => {
    expect(allowedRolesToAssign(actors.SuperAdmin)).toEqual(['SuperAdmin', 'Admin', 'Staff'])
    expect(allowedRolesToAssign(actors.Admin)).toEqual(['Staff'])
    expect(allowedRolesToAssign(actors.Staff)).toEqual([])
  })

  it('canChooseSchool only for SuperAdmin', () => {
    expect(canChooseSchool(actors.SuperAdmin)).toBe(true)
    expect(canChooseSchool(actors.Admin)).toBe(false)
    expect(canChooseSchool(actors.Staff)).toBe(false)
  })
})
