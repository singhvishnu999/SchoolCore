import { expect, request as playwrightRequest, type APIRequestContext, type Locator, type Page } from '@playwright/test'
import path from 'node:path'

const apiPort = process.env.E2E_API_PORT || '5055'
export const API_URL = `http://localhost:${apiPort}/api`

/** Demo accounts created by the Development seed (backend/SchoolFeeBackend/Data/SeedData.cs). */
export const USERS = {
  superAdmin: { username: 'vishnu.admin', password: 'Super@2026!', role: 'SuperAdmin' },
  admin: { username: 'admin.rps', password: 'Admin@2026!', role: 'Admin' },
  staff: { username: 'staff.meena', password: 'Staff@2026!', role: 'Staff' },
} as const
export type SeedRole = keyof typeof USERS

/** The seeded school and two of its classes (fixed ids in the seed). */
export const SEEDED_SCHOOL = { id: 'sch-rohtas', name: 'Rohtas Public School' }
export const SEEDED_CLASS = { id: 'cls-1', name: 'Class 1' }

/** Saved sessions written by auth.setup.ts: one sign-in per role per run (login is rate limited per username). */
export const storageStateFor = (role: SeedRole) => path.join(__dirname, '..', '.auth', `${role}.json`)

let counter = 0
/** Short unique token for names created by a test (runs share one database across parallel workers). */
export function unique(): string {
  counter += 1
  return `${Date.now().toString(36).slice(-5)}${process.pid.toString(36).slice(-2)}${counter}${Math.random().toString(36).slice(2, 5)}`
}

/** A random admission number unlikely to collide with the seed (1001+) or other tests. */
export function uniqueAdmissionNo(): number {
  return 100_000 + Math.floor(Math.random() * 800_000)
}

/** The academic year in progress today for a school whose year starts in April, e.g. "2026-2027". */
export function currentAcademicYear(startMonth = 4, today = new Date()): string {
  const start = today.getMonth() + 1 < startMonth ? today.getFullYear() - 1 : today.getFullYear()
  return `${start}-${start + 1}`
}

/** Parses "₹12,345.50" (en-IN) into 12345.5. */
export function parseRupees(text: string): number {
  const cleaned = text.replace(/[^\d.-]/g, '')
  const value = Number(cleaned)
  if (!cleaned || Number.isNaN(value)) throw new Error(`Not an amount: "${text}"`)
  return value
}

/**
 * The control right after a `<label class="field-label">` with this exact text. Several forms in the app render
 * labels without `htmlFor`, so getByLabel cannot reach them; prefer a real label association when there is one.
 */
export function field(scope: Page | Locator, label: string | RegExp): Locator {
  const text = typeof label === 'string' ? new RegExp(`^\\s*${escapeRegExp(label)}\\s*$`) : label
  return scope
    .locator('label', { hasText: text })
    .first()
    .locator('xpath=following-sibling::*[self::input or self::select or self::textarea][1]')
}

function escapeRegExp(value: string): string {
  return value.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
}

/** Signs in through the login form and waits for the app shell. */
export async function login(page: Page, username: string, password: string) {
  if (!page.url().includes('/login')) await page.goto('/login')
  await page.getByLabel('Username').fill(username)
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page.getByRole('button', { name: new RegExp(escapeRegExp(username)) })).toBeVisible()
}

export const sidebar = (page: Page) => page.getByRole('navigation')
export const navLink = (page: Page, name: string) => sidebar(page).getByRole('link', { name, exact: true })

/** An API client signed in as a seeded role (reuses the saved session; no extra login). */
export async function apiAs(role: SeedRole): Promise<APIRequestContext> {
  return playwrightRequest.newContext({ storageState: storageStateFor(role) })
}

async function ok<T>(response: Awaited<ReturnType<APIRequestContext['get']>>, what: string): Promise<T> {
  if (!response.ok()) {
    throw new Error(`${what} failed: HTTP ${response.status()} ${await response.text()}`)
  }
  const text = await response.text()
  return (text ? JSON.parse(text) : undefined) as T
}

export interface StudentSeed {
  admissionNo: number
  name: string
  fatherName?: string
  classId?: string
  className?: string
  schoolId?: string
}

/** Creates a student through the API (test setup only; the UI flows are tested separately). */
export async function createStudent(api: APIRequestContext, student: StudentSeed): Promise<{ id: string; name: string; admissionNo: number }> {
  const response = await api.post(`${API_URL}/students`, {
    data: {
      admissionNo: student.admissionNo,
      name: student.name,
      classId: student.classId ?? SEEDED_CLASS.id,
      className: student.className ?? SEEDED_CLASS.name,
      transportOpted: false,
      birthCertificateSubmitted: false,
      aadhaarSubmitted: false,
      fatherName: student.fatherName ?? `Father ${student.name}`,
      status: 'Active',
      schoolId: student.schoolId,
    },
  })
  return ok(response, 'Create student')
}

export async function createPayment(api: APIRequestContext, input: { studentId: string; amount: number; receivedBy: string }) {
  const response = await api.post(`${API_URL}/payments`, {
    data: { studentId: input.studentId, amountReceived: input.amount, concessionGiven: 0, mode: 'Cash', receivedBy: input.receivedBy },
  })
  return ok<{ id: string; receiptNo: string }>(response, 'Create payment')
}

export async function createSchool(api: APIRequestContext, name: string): Promise<{ id: string; name: string }> {
  const response = await api.post(`${API_URL}/schools`, {
    data: {
      name,
      academicYearStartMonth: 4,
      currentAcademicYear: currentAcademicYear(),
      status: 'Active',
      // Ignored by backends without per-school receipt prefixes; required to be unique by those with them.
      receiptPrefix: receiptPrefix(),
    },
  })
  return ok(response, 'Create school')
}

export async function createUser(api: APIRequestContext, user: { username: string; password: string; role: 'Admin' | 'Staff' | 'SuperAdmin'; schoolId: string | null }) {
  const response = await api.post(`${API_URL}/users`, { data: user })
  return ok<{ id: string }>(response, 'Create user')
}

/** First student of the caller's school (Admin/Staff are scoped to their own school by the API). */
export async function firstStudentId(api: APIRequestContext): Promise<string> {
  const body = await ok<unknown>(await api.get(`${API_URL}/students`, { params: { page: 1, pageSize: 1 } }), 'List students')
  const items = Array.isArray(body) ? body : (body as { items?: unknown[] }).items
  const first = items?.[0] as { id?: string } | undefined
  if (!first?.id) throw new Error('No students found')
  return first.id
}

/** A random upper-case receipt prefix for schools created by tests. */
export function receiptPrefix(): string {
  const letters = 'ABCDEFGHJKLMNPQRSTUVWXYZ'
  return Array.from({ length: 4 }, () => letters[Math.floor(Math.random() * letters.length)]).join('')
}

/** Password that satisfies the app policy (8+ chars, upper, lower, digit). */
export const TEST_PASSWORD = 'E2eTest@2026'
