// "Start new academic year" (rollover): what happens to each student, and the summary shown before confirming.
// The backend applies exactly the same rules (AcademicYearRolloverService); this only previews them.

import type { Schemas } from '@/api/contract'

export type RolloverPreview = Schemas['RolloverPreviewDto']
export type RolloverClass = Schemas['RolloverClassDto']
export type RolloverStudent = Schemas['RolloverStudentDto']
export type RolloverSummary = Schemas['RolloverSummaryDto']
export type RolloverRequest = Schemas['RolloverExecuteRequest']

/** Promote = follow the class mapping (which may mean leaving as Alumni from the last class). */
export const ROLLOVER_ACTIONS = ['Promote', 'Detain', 'Leave', 'Graduate'] as const
export type RolloverAction = (typeof ROLLOVER_ACTIONS)[number]

export const ACTION_LABELS: Record<RolloverAction, string> = {
  Promote: 'Promote (by class)',
  Detain: 'Detain (same class)',
  Leave: 'Mark Left',
  Graduate: 'Graduate (Alumni)',
}

/** Class id -> class id it moves to; '' = leaves the school as Alumni. */
export type ClassMapping = Record<string, string>

/** Student id -> action chosen for that student (absent = Promote). */
export type StudentOverrides = Record<string, RolloverAction>

export type Outcome =
  | { kind: 'promoted'; toClassId: string }
  | { kind: 'detained' }
  | { kind: 'graduated' }
  | { kind: 'left' }

export function defaultMapping(classes: RolloverClass[]): ClassMapping {
  return Object.fromEntries(classes.map((c) => [c.classId, c.nextClassId ?? '']))
}

export function actionOf(student: Pick<RolloverStudent, 'studentId'>, overrides: StudentOverrides): RolloverAction {
  return overrides[student.studentId] ?? 'Promote'
}

export function outcomeOf(student: Pick<RolloverStudent, 'studentId' | 'classId'>, mapping: ClassMapping, overrides: StudentOverrides): Outcome {
  switch (actionOf(student, overrides)) {
    case 'Detain':
      return { kind: 'detained' }
    case 'Leave':
      return { kind: 'left' }
    case 'Graduate':
      return { kind: 'graduated' }
    default: {
      const to = mapping[student.classId] ?? ''
      if (!to) return { kind: 'graduated' }
      if (to === student.classId) return { kind: 'detained' }
      return { kind: 'promoted', toClassId: to }
    }
  }
}

export interface RolloverCounts {
  promoted: number
  detained: number
  graduated: number
  left: number
  /** Unpaid dues from before the new year of every Active student (they stay owed, whatever happens to the student). */
  oldDues: number
}

export function summarize(students: RolloverStudent[], mapping: ClassMapping, overrides: StudentOverrides): RolloverCounts {
  const counts: RolloverCounts = { promoted: 0, detained: 0, graduated: 0, left: 0, oldDues: 0 }
  for (const student of students) {
    counts[outcomeOf(student, mapping, overrides).kind] += 1
    counts.oldDues += student.outstandingBalance
  }
  counts.oldDues = Math.round(counts.oldDues * 100) / 100
  return counts
}

/** The request body for POST /api/academic-year/rollover. Only overrides that differ from Promote are sent. */
export function buildRequest(
  preview: RolloverPreview,
  mapping: ClassMapping,
  overrides: StudentOverrides,
  copyChargeRules: boolean,
  schoolId: string | undefined,
): RolloverRequest {
  return {
    schoolId,
    expectedCurrentAcademicYear: preview.currentAcademicYear,
    targetAcademicYear: preview.targetAcademicYear,
    classMappings: preview.classes.map((c) => ({ fromClassId: c.classId, toClassId: mapping[c.classId] || null })),
    studentOverrides: Object.entries(overrides)
      .filter(([, action]) => action !== 'Promote')
      .map(([studentId, action]) => ({ studentId, action })),
    copyChargeRules,
  }
}
