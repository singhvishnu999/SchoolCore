import { describe, expect, it } from 'vitest'
import { makeUser } from '@/test/utils'
import { isSuperAdmin, schoolIdForRequest, tenantKeyOf } from './tenant'

describe('tenant helpers', () => {
  it('only SuperAdmin is a SuperAdmin', () => {
    expect(isSuperAdmin(makeUser('SuperAdmin'))).toBe(true)
    expect(isSuperAdmin(makeUser('Admin'))).toBe(false)
    expect(isSuperAdmin(makeUser('Staff'))).toBe(false)
    expect(isSuperAdmin(null)).toBe(false)
  })

  it('sends the selected schoolId only for SuperAdmin; Admin/Staff never send one', () => {
    expect(schoolIdForRequest(makeUser('SuperAdmin'), 'school-2')).toBe('school-2')
    expect(schoolIdForRequest(makeUser('SuperAdmin'), '')).toBeUndefined()
    expect(schoolIdForRequest(makeUser('Admin'), 'school-2')).toBeUndefined()
    expect(schoolIdForRequest(makeUser('Admin'), 'school-1')).toBeUndefined()
    expect(schoolIdForRequest(makeUser('Staff'), 'school-2')).toBeUndefined()
    expect(schoolIdForRequest(null, 'school-2')).toBeUndefined()
  })

  it('gives every user/school its own cache scope', () => {
    const adminA = makeUser('Admin', { id: 'a', schoolId: 'school-1' })
    const adminB = makeUser('Admin', { id: 'b', schoolId: 'school-2' })
    const movedA = makeUser('Admin', { id: 'a', schoolId: 'school-2' })
    const keys = [tenantKeyOf(adminA), tenantKeyOf(adminB), tenantKeyOf(movedA), tenantKeyOf(makeUser('SuperAdmin')), tenantKeyOf(null)]
    expect(new Set(keys).size).toBe(keys.length)
    expect(tenantKeyOf(adminA)).toBe(tenantKeyOf({ ...adminA }))
  })
})
