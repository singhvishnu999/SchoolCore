import { test, expect, type Page } from '@playwright/test'
import {
  SEEDED_SCHOOL,
  TEST_PASSWORD,
  apiAs,
  currentAcademicYear,
  field,
  firstStudentId,
  login,
  navLink,
  receiptPrefix,
  storageStateFor,
  unique,
} from './helpers'

test.use({ storageState: storageStateFor('superAdmin') })

async function addUser(page: Page, user: { username: string; role: 'Admin' | 'Staff'; schoolName: string }) {
  await page.getByLabel('Username').fill(user.username)
  await page.getByLabel('Password (required)').fill(TEST_PASSWORD)
  await page.getByLabel('Role').selectOption(user.role)
  await page.getByLabel('School').selectOption({ label: user.schoolName })
  await page.getByRole('button', { name: 'Add User' }).click()
  const row = page.getByRole('row').filter({ has: page.getByRole('cell', { name: user.username, exact: true }) })
  await expect(row).toBeVisible()
  await expect(row).toContainText(user.role)
  await expect(row).toContainText('Active')
}

test('SuperAdmin sets up a school, class and users; the new Admin sees only that school', async ({ page, browser }) => {
  const id = unique()
  const schoolName = `E2E Academy ${id}`
  const className = `Grade ${id}`
  const adminName = `e2e.admin.${id}`
  const staffName = `e2e.staff.${id}`
  const academicYear = currentAcademicYear()

  // 1. Create the school.
  await page.goto('/')
  await navLink(page, 'School Config').click()
  await field(page, 'School Name').fill(schoolName)
  await field(page, 'Current Academic Year').fill(academicYear)
  // Per-school receipt numbering (when the app has it) needs a prefix for the new school.
  const prefixInput = field(page, /receipt\s*(no\.?|number)?\s*prefix/i)
  if (await prefixInput.count()) await prefixInput.fill(receiptPrefix())
  await page.getByRole('button', { name: 'Add School' }).click()
  await expect(page.getByRole('status')).toHaveText('School added successfully.')
  const schoolRow = page.getByRole('row').filter({ has: page.getByRole('cell', { name: schoolName, exact: true }) })
  await expect(schoolRow).toContainText(academicYear)
  await expect(schoolRow).toContainText('Active')

  // 2. Add a class to it.
  await page.getByLabel('School', { exact: true }).selectOption({ label: schoolName })
  await expect(page.getByText('No classes')).toBeVisible()
  await field(page, 'Class Name').fill(className)
  await page.getByRole('button', { name: 'Add Class' }).click()
  await expect(page.getByText('Class added successfully.')).toBeVisible()
  await expect(page.getByRole('cell', { name: className, exact: true })).toBeVisible()

  // 3. Create an Admin and a Staff user for it.
  await navLink(page, 'Users').click()
  await addUser(page, { username: adminName, role: 'Admin', schoolName })
  await addUser(page, { username: staffName, role: 'Staff', schoolName })

  // 4. The new Admin, in a fresh browser context, sees only their own (empty) school.
  const seededStudentId = await (async () => {
    const api = await apiAs('admin') // seeded school's Admin: lists only the seeded school's students
    try {
      return await firstStudentId(api)
    } finally {
      await api.dispose()
    }
  })()

  // A brand-new, signed-out browser profile for the new Admin.
  const adminContext = await browser.newContext({
    baseURL: test.info().project.use.baseURL,
    storageState: { cookies: [], origins: [] },
  })
  try {
    const adminPage = await adminContext.newPage()
    await login(adminPage, adminName, TEST_PASSWORD)
    await expect(adminPage.getByRole('complementary')).toContainText(schoolName)
    await expect(navLink(adminPage, 'My School')).toBeVisible()
    await expect(navLink(adminPage, 'School Config')).toHaveCount(0)

    await navLink(adminPage, 'Students').click()
    await expect(adminPage.getByText('No students found')).toBeVisible()
    await expect(adminPage.getByLabel('Filter by school')).toHaveCount(0)
    await expect(adminPage.getByLabel('Filter by class').getByRole('option', { name: className })).toHaveCount(1)

    await navLink(adminPage, 'My School').click()
    await expect(adminPage.getByRole('cell', { name: schoolName, exact: true })).toBeVisible()
    await expect(adminPage.getByRole('cell', { name: SEEDED_SCHOOL.name, exact: true })).toHaveCount(0)
    await expect(adminPage.getByRole('cell', { name: className, exact: true })).toBeVisible()
    await expect(adminPage.getByLabel('School', { exact: true })).toHaveCount(0)

    // Another school's student, opened by URL, is "not found".
    await adminPage.goto(`/students/${seededStudentId}`)
    await expect(adminPage.getByText('Student not found')).toBeVisible()
    await expect(adminPage.getByText('It may have been removed, or it belongs to another school.')).toBeVisible()
  } finally {
    await adminContext.close()
  }
})
