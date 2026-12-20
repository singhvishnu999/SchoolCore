import { describe, expect, it } from 'vitest'
import { buildRequest, defaultMapping, outcomeOf, summarize, type RolloverPreview, type RolloverStudent } from './academicYearRollover'

const student = (studentId: string, classId: string, outstandingBalance = 0): RolloverStudent => ({
  studentId, admissionNo: 1, name: studentId, fatherName: null, classId, className: classId, transportArea: null, outstandingBalance, defaultAction: 'Promote',
})

const classes: RolloverPreview['classes'] = [
  { classId: 'a', className: 'A', sortOrder: 1, studentCount: 1, nextClassId: 'b', nextClassName: 'B', hasFeeStructure: true, monthlyTuitionFee: 100 },
  { classId: 'b', className: 'B', sortOrder: 2, studentCount: 1, nextClassId: null, nextClassName: null, hasFeeStructure: false, monthlyTuitionFee: null },
]

describe('academic year rollover', () => {
  it('defaults each class to its next class and the last to Alumni', () => {
    expect(defaultMapping(classes)).toEqual({ a: 'b', b: '' })
  })

  it('resolves what happens to a student from the mapping and their override', () => {
    const mapping = { a: 'b', b: '' }
    expect(outcomeOf(student('s', 'a'), mapping, {})).toEqual({ kind: 'promoted', toClassId: 'b' })
    expect(outcomeOf(student('s', 'b'), mapping, {})).toEqual({ kind: 'graduated' })
    expect(outcomeOf(student('s', 'a'), { a: 'a' }, {})).toEqual({ kind: 'detained' })
    expect(outcomeOf(student('s', 'a'), mapping, { s: 'Detain' })).toEqual({ kind: 'detained' })
    expect(outcomeOf(student('s', 'a'), mapping, { s: 'Leave' })).toEqual({ kind: 'left' })
    expect(outcomeOf(student('s', 'a'), mapping, { s: 'Graduate' })).toEqual({ kind: 'graduated' })
  })

  it('counts outcomes and adds up every old due', () => {
    const students = [student('1', 'a', 10.1), student('2', 'a', 0.2), student('3', 'b', 5), student('4', 'a')]
    expect(summarize(students, { a: 'b', b: '' }, { 2: 'Detain', 4: 'Leave' })).toEqual({ promoted: 1, detained: 1, graduated: 1, left: 1, oldDues: 15.3 })
  })

  it('sends the whole mapping and only the non-default overrides', () => {
    const preview = { currentAcademicYear: '2026-27', targetAcademicYear: '2027-28', classes } as RolloverPreview
    expect(buildRequest(preview, { a: 'b', b: '' }, { x: 'Promote', y: 'Leave' }, false, 'school-9')).toEqual({
      schoolId: 'school-9',
      expectedCurrentAcademicYear: '2026-27',
      targetAcademicYear: '2027-28',
      classMappings: [{ fromClassId: 'a', toClassId: 'b' }, { fromClassId: 'b', toClassId: null }],
      studentOverrides: [{ studentId: 'y', action: 'Leave' }],
      copyChargeRules: false,
    })
  })
})
