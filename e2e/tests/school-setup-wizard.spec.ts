import { test, expect } from '@playwright/test'
import { SEEDED_SCHOOL, TEST_PASSWORD, login, navLink, receiptPrefix, storageStateFor, unique } from './helpers'

test.use({ storageState: storageStateFor('superAdmin') })

test('SuperAdmin sets up a school with the wizard; the new Admin sees only that school', async ({ page, browser }) => {
  const id = unique()
  const schoolName = `Wizard Academy ${id}`
  const adminName = `wiz.admin.${id}`
  const prefix = receiptPrefix()

  // Entry point on the Schools page.
  await page.goto('/')
  await navLink(page, 'School Config').click()
  await page.getByRole('link', { name: 'Set up new school' }).click()
  await expect(page).toHaveURL(/\/schools\/new$/)

  // 1. School.
  await page.getByLabel('School name').fill(schoolName)
  await expect(page.getByText(/Leave blank to use [A-Z0-9]{2,6}/)).toBeVisible()
  await page.getByLabel('Address (optional)').fill('Station Road')
  await page.getByLabel('Receipt prefix').fill(prefix)
  await page.getByRole('button', { name: 'Create school & continue' }).click()
  await expect(page).toHaveURL(/\/schools\/[^/]+\/setup\?step=classes$/)
  const schoolUrl = page.url().replace(/\?.*$/, '')

  // 2. Classes: the quick-fill preset, edited before saving.
  await page.getByRole('button', { name: /Quick fill/ }).click()
  await expect(page.getByLabel(/^Class name \d+$/)).toHaveCount(15)
  await page.getByLabel('Class name 1', { exact: true }).fill('Play Group')
  await page.getByRole('button', { name: 'Save & continue' }).click()

  // 3. Fee structure: one amount copied to every class.
  await expect(page.getByLabel('Monthly tuition for Play Group')).toBeVisible()
  await page.getByLabel('Same monthly tuition for every class').fill('800')
  await page.getByRole('button', { name: 'Copy to all classes' }).click()
  await expect(page.getByLabel('Monthly tuition for Class 12')).toHaveValue('800')
  await page.getByRole('button', { name: 'Save & continue' }).click()

  // 4. Transport.
  await page.getByLabel('Area 1', { exact: true }).fill('North Zone')
  await page.getByLabel('Monthly fee 1', { exact: true }).fill('250')
  await page.getByRole('button', { name: 'Save & continue' }).click()

  // 5. First Admin: the password rules are checked before anything is sent.
  await page.getByLabel('Admin username').fill(adminName)
  await page.getByLabel('Password', { exact: true }).fill('short')
  await page.getByLabel('Confirm password').fill('short')
  await page.getByRole('button', { name: 'Create Admin & continue' }).click()
  await expect(page.getByText('Password must be at least 8 characters.')).toBeVisible()
  await page.getByLabel('Password', { exact: true }).fill(TEST_PASSWORD)
  await page.getByLabel('Confirm password').fill(TEST_PASSWORD)
  await page.getByRole('button', { name: 'Create Admin & continue' }).click()

  // 6. Summary, and it survives a reload (everything was saved as we went).
  await expect(page.getByRole('heading', { name: 'Setup complete' })).toBeVisible()
  await page.reload()
  const summary = page.getByRole('list', { name: 'Setup summary' })
  await expect(summary).toContainText('Classes (15)')
  await expect(summary).toContainText('Monthly tuition is set for every class.')
  await expect(summary).toContainText('North Zone')
  await expect(summary).toContainText(adminName)
  await expect(page.getByRole('link', { name: 'Import students' })).toBeVisible()

  // Going back to the classes step shows the saved classes for editing (nothing new to create).
  await page.goto(`${schoolUrl}?step=classes`)
  await expect(page.getByLabel(/^Class name \d+$/)).toHaveCount(15)
  await expect(page.getByLabel('Class name 1', { exact: true })).toHaveValue('Play Group')

  // The finished school has no "Continue setup" link.
  await page.goto('/schools')
  await expect(page.getByRole('cell', { name: schoolName, exact: true })).toBeVisible()
  await expect(page.getByRole('link', { name: `Continue setup of ${schoolName}` })).toHaveCount(0)

  // The new Admin, in a fresh browser profile, sees only their school.
  const adminContext = await browser.newContext({
    baseURL: test.info().project.use.baseURL,
    storageState: { cookies: [], origins: [] },
  })
  try {
    const adminPage = await adminContext.newPage()
    await login(adminPage, adminName, TEST_PASSWORD)
    await expect(adminPage.getByRole('complementary')).toContainText(schoolName)
    await expect(navLink(adminPage, 'School Config')).toHaveCount(0)

    await navLink(adminPage, 'My School').click()
    await expect(adminPage.getByRole('cell', { name: schoolName, exact: true })).toBeVisible()
    await expect(adminPage.getByRole('cell', { name: SEEDED_SCHOOL.name, exact: true })).toHaveCount(0)
    await expect(adminPage.getByRole('cell', { name: prefix, exact: true })).toBeVisible()

    await navLink(adminPage, 'Students').click()
    await expect(adminPage.getByText('No students found')).toBeVisible()
    await expect(adminPage.getByLabel('Filter by class').getByRole('option', { name: 'Play Group' })).toHaveCount(1)

    // The wizard itself is SuperAdmin-only.
    await adminPage.goto('/schools/new')
    await expect(adminPage.getByText('Restricted')).toBeVisible()
  } finally {
    await adminContext.close()
  }
})
