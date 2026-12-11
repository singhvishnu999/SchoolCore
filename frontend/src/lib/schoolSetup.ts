import { getErrorMessage } from '@/lib/errors'
import type { AppUser, ClassRoom, FeeStructure, TransportFee } from '@/types'

/** The new-school setup wizard's steps, in order. */
export const SETUP_STEPS = [
  { key: 'school', label: 'School' },
  { key: 'classes', label: 'Classes' },
  { key: 'fees', label: 'Fee structure' },
  { key: 'transport', label: 'Transport' },
  { key: 'admin', label: 'First Admin' },
  { key: 'summary', label: 'Summary' },
] as const

export type SetupStepKey = (typeof SETUP_STEPS)[number]['key']

export function isSetupStepKey(value: string | null | undefined): value is SetupStepKey {
  return SETUP_STEPS.some((step) => step.key === value)
}

/** Quick-fill class list (editable before saving). Class names need at least 2 characters, hence "Class 1". */
export const CLASS_PRESET: readonly string[] = [
  'Nursery',
  'LKG',
  'UKG',
  ...Array.from({ length: 12 }, (_, index) => `Class ${index + 1}`),
]

/** What a school already has, as loaded from the existing list endpoints (filtered to the school). */
export interface SchoolSetupData {
  classes: ClassRoom[]
  feeStructures: FeeStructure[]
  transportFees: TransportFee[]
  users: AppUser[]
}

export interface SchoolSetupStatus {
  classes: boolean
  /** Every class has a fee structure (and there is at least one class). */
  fees: boolean
  /** Optional: true when at least one transport area exists. */
  transport: boolean
  /** At least one active Admin of this school. */
  admin: boolean
  /** The required steps (classes, fees, admin) are done; transport is optional. */
  complete: boolean
  classesWithoutFees: ClassRoom[]
  admins: AppUser[]
}

export function setupStatusFor(schoolId: string, data: Partial<SchoolSetupData>): SchoolSetupStatus {
  const classes = (data.classes ?? []).filter((c) => c.schoolId === schoolId)
  const feeClassIds = new Set((data.feeStructures ?? []).filter((f) => f.schoolId === schoolId).map((f) => f.classId))
  const classesWithoutFees = classes.filter((c) => !feeClassIds.has(c.id))
  const admins = (data.users ?? []).filter((u) => u.schoolId === schoolId && u.role === 'Admin' && u.active)
  const status = {
    classes: classes.length > 0,
    fees: classes.length > 0 && classesWithoutFees.length === 0,
    transport: (data.transportFees ?? []).some((t) => t.schoolId === schoolId),
    admin: admins.length > 0,
    classesWithoutFees,
    admins,
  }
  return { ...status, complete: status.classes && status.fees && status.admin }
}

/** Where resuming should start: the first required step not done yet (transport is optional), else the summary. */
export function firstIncompleteStep(status: SchoolSetupStatus): SetupStepKey {
  if (!status.classes) return 'classes'
  if (!status.fees) return 'fees'
  if (!status.admin) return 'admin'
  return 'summary'
}

/**
 * Default receipt prefix for a new school, mirroring the server (ReceiptPrefixes.DefaultFor + FirstFree): the initials
 * of the name's words (max 4), else its first 3 letters, else "SCH"; then "2", "3"… appended while another school has it.
 */
export function defaultReceiptPrefix(name: string, takenPrefixes: Iterable<string> = []): string {
  const words = name.split(/\s+/).filter(Boolean)
  const initials = words
    .map((word) => [...word].find((c) => /[A-Za-z]/.test(c)))
    .filter((c): c is string => !!c)
    .map((c) => c.toUpperCase())
    .slice(0, 4)
    .join('')
  let prefix = initials
  if (prefix.length < 2) {
    const letters = [...name].filter((c) => /[A-Za-z]/.test(c)).slice(0, 3).join('').toUpperCase()
    prefix = letters.length >= 2 ? letters : 'SCH'
  }

  const taken = new Set(takenPrefixes)
  if (!taken.has(prefix)) return prefix
  for (let n = 2; ; n++) {
    const suffix = String(n)
    const candidate = prefix.slice(0, Math.min(prefix.length, 6 - suffix.length)) + suffix
    if (!taken.has(candidate)) return candidate
  }
}

/**
 * The academic year in progress on `today` for a year starting in `startMonth`, written "2026-27" (the server's own
 * format; "2026-2027" is accepted too and matched as the same year).
 */
export function defaultAcademicYear(startMonth = 4, today = new Date()): string {
  const start = today.getMonth() + 1 < startMonth ? today.getFullYear() - 1 : today.getFullYear()
  return `${start}-${String((start + 1) % 100).padStart(2, '0')}`
}

/** "2026-27" or "2026-2027" for two consecutive years (the server's rule). */
export function isValidAcademicYear(value: string): boolean {
  const match = /^(\d{4})-(\d{2}|\d{4})$/.exec(value.trim())
  if (!match) return false
  const start = Number(match[1])
  const end = match[2]
  const expected = end.length === 2 ? String((start + 1) % 100).padStart(2, '0') : String(start + 1)
  return start >= 1900 && end === expected
}

/**
 * Splits an API error into per-field messages (keys matched case-insensitively against `fields`) and a general message.
 * Understands ValidationProblem `{ errors: { Field: [msg] } }` and 409 `{ message }` bodies; `guess` maps a message
 * without a field key (e.g. a 409) to a field by its text.
 */
export function fieldErrorsFrom<F extends string>(
  error: unknown,
  fields: readonly F[],
  guess?: (message: string) => F | undefined,
): { fields: Partial<Record<F, string>>; general?: string } {
  const result: Partial<Record<F, string>> = {}
  const general: string[] = []
  const byLower = new Map(fields.map((f) => [f.toLowerCase(), f] as const))
  const validation = (error as { validation?: unknown })?.validation

  if (validation && typeof validation === 'object') {
    for (const [key, value] of Object.entries(validation as Record<string, unknown>)) {
      const messages = (Array.isArray(value) ? value : [value]).map(String).filter((m) => m.trim())
      if (!messages.length) continue
      const field = byLower.get(key.toLowerCase()) ?? guess?.(messages.join(' '))
      if (field) result[field] = [result[field], ...messages].filter(Boolean).join(' ')
      else general.push(...messages)
    }
  } else {
    const message = getErrorMessage(error, 'The changes could not be saved.')
    const field = guess?.(message)
    if (field) result[field] = message
    else general.push(message)
  }

  return { fields: result, general: general.length ? general.join(' ') : undefined }
}

/** Sort order after the highest existing one. */
export function nextSortOrder(classes: Pick<ClassRoom, 'sortOrder'>[]): number {
  return classes.reduce((max, c) => Math.max(max, c.sortOrder || 0), 0) + 1
}
