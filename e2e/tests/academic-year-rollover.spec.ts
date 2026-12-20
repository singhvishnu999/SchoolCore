import { test, expect, type APIRequestContext } from '@playwright/test'
import { API_URL, apiAs, createSchool, createStudent, navLink, storageStateFor, unique, uniqueAdmissionNo } from './helpers'

test.use({ storageState: storageStateFor('superAdmin') })

async function post<T>(api: APIRequestContext, path: string, data: unknown): Promise<T> {
  const response = await api.post(`${API_URL}${path}`, { data })
  if (!response.ok()) throw new Error(`POST ${path} failed: HTTP ${response.status()} ${await response.text()}`)
  return (await response.json()) as T
}

test('SuperAdmin starts the next academic year: promotes, detains one, graduates the last class, keeps old dues', async ({ page }) => {
  const id = unique()
  const api = await apiAs('superAdmin')
  // A school of its own (never the seeded one, which other specs use): Nursery -> Class 1 -> Alumni.
  const school = await createSchool(api, `E2E Rollover ${id}`)
  const nursery = await post<{ id: string }>(api, '/students/classes', { name: 'Nursery', sortOrder: 1, schoolId: school.id })
  const class1 = await post<{ id: string }>(api, '/students/classes', { name: 'Class 1', sortOrder: 2, schoolId: school.id })
  await post(api, '/fee-structures', { classId: nursery.id, className: 'Nursery', monthlyTuitionFee: 400, schoolId: school.id })
  await post(api, '/fee-structures', { classId: class1.id, className: 'Class 1', monthlyTuitionFee: 600, schoolId: school.id })
  const promoted = await createStudent(api, { admissionNo: uniqueAdmissionNo(), name: `Asha ${id}`, classId: nursery.id, className: 'Nursery', schoolId: school.id })
  const detained = await createStudent(api, { admissionNo: uniqueAdmissionNo(), name: `Bina ${id}`, classId: nursery.id, className: 'Nursery', schoolId: school.id })
  const graduating = await createStudent(api, { admissionNo: uniqueAdmissionNo(), name: `Chetan ${id}`, classId: class1.id, className: 'Class 1', schoolId: school.id })
  const schoolBefore = await (await api.get(`${API_URL}/schools/${school.id}`)).json()
  const fromYear: string = schoolBefore.currentAcademicYear
  const start = Number(fromYear.slice(0, 4)) + 1
  const targetYear = fromYear.length === 9 ? `${start}-${start + 1}` : `${start}-${String((start + 1) % 100).padStart(2, '0')}`

  await page.goto('/')
  await navLink(page, 'Start New Year').click()
  await expect(page.getByRole('banner')).toContainText('Start New Academic Year')
  await page.getByLabel('School', { exact: true }).selectOption(school.id)

  // Step 1: default mapping.
  await expect(page.getByLabel('Nursery moves to')).toHaveValue(class1.id)
  await expect(page.getByLabel('Class 1 moves to')).toHaveValue('')
  await page.getByRole('button', { name: 'Next: students' }).click()

  // Step 2: detain Bina.
  await page.getByLabel(`Select Bina ${id}`).check()
  await page.getByRole('button', { name: 'Detain selected' }).click()
  await expect(page.getByLabel(`Action for Bina ${id}`)).toHaveValue('Detain')
  await page.getByRole('button', { name: 'Next: confirm' }).click()

  // Step 3: summary and typed confirmation.
  await expect(page.getByTestId('rollover-summary')).toContainText('1 promoted, 1 detained, 1 graduated, 0 marked left')
  const startButton = page.getByRole('button', { name: `Start ${targetYear}` })
  await expect(startButton).toBeDisabled()
  await page.getByLabel(/to confirm/).fill(targetYear)
  await startButton.click()

  await expect(page.getByRole('status')).toContainText(`Academic year ${targetYear} started`)
  await expect(page.getByRole('status')).toContainText('1 promoted, 1 detained, 1 graduated, 0 marked left')

  // The API agrees: new year, classes and statuses changed, old charges still there.
  const schoolAfter = await (await api.get(`${API_URL}/schools/${school.id}`)).json()
  expect(schoolAfter.currentAcademicYear).toBe(targetYear)
  const student = async (studentId: string) => (await api.get(`${API_URL}/students/${studentId}`)).json()
  expect((await student(promoted.id)).classId).toBe(class1.id)
  expect((await student(detained.id)).classId).toBe(nursery.id)
  expect((await student(graduating.id)).status).toBe('Alumni')
  const ledger = await (await api.get(`${API_URL}/students/${promoted.id}/ledger`)).json()
  const years = new Set((ledger.charges as { academicYear: string }[]).map((c) => c.academicYear))
  expect(years).toEqual(new Set([fromYear, targetYear]))

  // A second run for the same year is refused.
  const again = await api.post(`${API_URL}/academic-year/rollover`, {
    data: { schoolId: school.id, expectedCurrentAcademicYear: fromYear, targetAcademicYear: targetYear, classMappings: [], copyChargeRules: false },
  })
  expect(again.status()).toBe(409)
  await api.dispose()
})
