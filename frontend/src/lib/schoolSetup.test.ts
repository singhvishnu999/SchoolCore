import { describe, expect, it } from 'vitest'
import {
  CLASS_PRESET,
  defaultAcademicYear,
  defaultReceiptPrefix,
  fieldErrorsFrom,
  firstIncompleteStep,
  isValidAcademicYear,
  setupStatusFor,
} from './schoolSetup'
import type { AppUser, ClassRoom } from '@/types'
import { aFeeStructure, aUser } from '@/test/fixtures'

const cls = (id: string, schoolId = 's1'): ClassRoom => ({ id, schoolId, name: id, sortOrder: 1 })
const admin = (overrides: Partial<AppUser> = {}): AppUser => aUser({ id: 'u1', username: 'a', role: 'Admin', schoolId: 's1', active: true, ...overrides })

describe('schoolSetup helpers', () => {
  it('has the Nursery-to-12 preset', () => {
    expect(CLASS_PRESET).toHaveLength(15)
    expect(CLASS_PRESET.slice(0, 4)).toEqual(['Nursery', 'LKG', 'UKG', 'Class 1'])
    expect(CLASS_PRESET.at(-1)).toBe('Class 12')
  })

  it.each([
    ['Rohtas Public School', [], 'RPS'],
    ['Green Valley Higher Secondary School', [], 'GVHS'],
    ['Kendriya', [], 'KEN'],
    ['1 2', [], 'SCH'],
    ['Rohtas Public School', ['RPS'], 'RPS2'],
    ['Rohtas Public School', ['RPS', 'RPS2'], 'RPS3'],
    ['Green Valley Higher Secondary School', ['GVHS', 'GVHS2', 'GVHS3', 'GVHS4', 'GVHS5', 'GVHS6', 'GVHS7', 'GVHS8', 'GVHS9'], 'GVHS10'],
  ])('default receipt prefix of %s (taken %j) is %s', (name, taken, expected) => {
    expect(defaultReceiptPrefix(name, taken)).toBe(expected)
  })

  it('defaults the academic year to the one in progress, written YYYY-YY', () => {
    expect(defaultAcademicYear(4, new Date(2026, 11, 10))).toBe('2026-27')
    expect(defaultAcademicYear(4, new Date(2027, 1, 10))).toBe('2026-27')
    expect(defaultAcademicYear(1, new Date(2099, 5, 1))).toBe('2099-00')
  })

  it.each([
    ['2026-27', true],
    ['2026-2027', true],
    ['2026-28', false],
    ['26-27', false],
    ['', false],
  ])('academic year %s valid: %s', (value, valid) => {
    expect(isValidAcademicYear(value)).toBe(valid)
  })

  it('reports each step of a school and ignores other schools', () => {
    const empty = setupStatusFor('s1', { classes: [cls('other', 's2')], users: [admin({ schoolId: 's2' })] })
    expect(empty).toMatchObject({ classes: false, fees: false, transport: false, admin: false, complete: false })
    expect(firstIncompleteStep(empty)).toBe('classes')

    const partial = setupStatusFor('s1', {
      classes: [cls('c1'), cls('c2')],
      feeStructures: [aFeeStructure({ id: 'f1', schoolId: 's1', classId: 'c1', className: 'c1', monthlyTuitionFee: 500 })],
      users: [admin({ active: false }), admin({ id: 'u2', role: 'Staff' })],
    })
    expect(partial).toMatchObject({ classes: true, fees: false, admin: false, complete: false })
    expect(partial.classesWithoutFees.map((c) => c.id)).toEqual(['c2'])
    expect(firstIncompleteStep(partial)).toBe('fees')

    const done = setupStatusFor('s1', {
      classes: [cls('c1')],
      feeStructures: [aFeeStructure({ id: 'f1', schoolId: 's1', classId: 'c1', className: 'c1', monthlyTuitionFee: 500 })],
      users: [admin()],
    })
    expect(done).toMatchObject({ complete: true, transport: false })
    expect(firstIncompleteStep(done)).toBe('summary')
  })

  it('maps server errors to fields', () => {
    const validation = { validation: { ReceiptPrefix: ['Bad prefix.'], Other: ['Something else.'] } }
    expect(fieldErrorsFrom(validation, ['receiptPrefix'] as const)).toEqual({ fields: { receiptPrefix: 'Bad prefix.' }, general: 'Something else.' })

    const conflict = { problem: { status: 409, detail: "Receipt prefix 'ABC' is already used by another school." } }
    expect(fieldErrorsFrom(conflict, ['receiptPrefix'] as const, (m) => (/receipt prefix/i.test(m) ? 'receiptPrefix' : undefined))).toEqual({
      fields: { receiptPrefix: "Receipt prefix 'ABC' is already used by another school." },
      general: undefined,
    })
    expect(fieldErrorsFrom(new Error('Network Error'), ['name'] as const).general).toBe('Network Error')
  })
})
