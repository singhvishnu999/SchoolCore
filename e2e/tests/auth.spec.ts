import { test, expect } from '@playwright/test'
import { USERS, SEEDED_SCHOOL, apiAs, createSchool, login, navLink, sidebar, storageStateFor, unique } from './helpers'

test.describe('sidebar by role', () => {
  test.describe('SuperAdmin', () => {
    test.use({ storageState: storageStateFor('superAdmin') })

    test('sees school configuration and user management', async ({ page }) => {
      await page.goto('/')
      await expect(page.getByRole('heading', { name: 'Executive Dashboard' })).toBeVisible()
      for (const item of ['Dashboard', 'Students', 'Collect Fee', 'School Config', 'Users', 'Audit Log', 'Fee Structures']) {
        await expect(navLink(page, item)).toBeVisible()
      }
      await expect(navLink(page, 'My School')).toHaveCount(0)

      await navLink(page, 'School Config').click()
      await expect(page.getByRole('button', { name: 'Add School' })).toBeVisible()
      await expect(page.getByRole('cell', { name: SEEDED_SCHOOL.name, exact: true })).toBeVisible()
    })
  })

  test.describe('Admin', () => {
    test.use({ storageState: storageStateFor('admin') })

    test('sees My School and Users, and no other school', async ({ page }) => {
      // Another school exists, but an Admin must never see it.
      const superAdmin = await apiAs('superAdmin')
      const otherSchool = await createSchool(superAdmin, `Other School ${unique()}`)
      await superAdmin.dispose()

      await page.goto('/')
      await expect(sidebar(page)).toBeVisible()
      for (const item of ['Dashboard', 'Students', 'Collect Fee', 'My School', 'Users', 'Audit Log']) {
        await expect(navLink(page, item)).toBeVisible()
      }
      await expect(navLink(page, 'School Config')).toHaveCount(0)
      // The sidebar is branded with the Admin's own school.
      await expect(page.getByRole('complementary')).toContainText(SEEDED_SCHOOL.name)

      await navLink(page, 'My School').click()
      await expect(page.getByText("View and update your school's profile")).toBeVisible()
      await expect(page.getByRole('cell', { name: SEEDED_SCHOOL.name, exact: true })).toBeVisible()
      await expect(page.getByRole('cell', { name: otherSchool.name })).toHaveCount(0)
      await expect(page.getByRole('button', { name: 'Add School' })).toHaveCount(0)
      const ownSchoolRow = page.getByRole('row').filter({ has: page.getByRole('cell', { name: SEEDED_SCHOOL.name, exact: true }) })
      await expect(ownSchoolRow.getByRole('button', { name: 'Edit' })).toBeVisible()
      await expect(ownSchoolRow.getByRole('button', { name: 'Delete' })).toHaveCount(0)
    })
  })

  test.describe('Staff', () => {
    test.use({ storageState: storageStateFor('staff') })

    test('sees fee collection but no Users, Audit Log or school setup', async ({ page }) => {
      await page.goto('/')
      for (const item of ['Dashboard', 'Students', 'Collect Fee', 'Defaulters']) {
        await expect(navLink(page, item)).toBeVisible()
      }
      for (const item of ['Users', 'Audit Log', 'My School', 'School Config', 'Fee Structures', 'Charge Rules']) {
        await expect(navLink(page, item)).toHaveCount(0)
      }
    })
  })
})

test.describe('sign in and out', () => {
  test('wrong password shows an error and stays on the login page', async ({ page }) => {
    await page.goto('/login')
    await page.getByLabel('Username').fill(USERS.staff.username)
    await page.getByLabel('Password').fill('Wrong-Password-1')
    await page.getByRole('button', { name: 'Sign in' }).click()
    await expect(page.getByText(/invalid username or password/i)).toBeVisible()
    await expect(page).toHaveURL(/\/login$/)
    await expect(navLink(page, 'Dashboard')).toHaveCount(0)
  })

  test('logout returns to the login page and ends the session', async ({ page }) => {
    // Own sign-in: logging out revokes the session, so the shared saved sessions must not be used here.
    await login(page, USERS.admin.username, USERS.admin.password)
    await page.getByRole('button', { name: new RegExp(USERS.admin.username) }).click()
    await page.getByRole('menuitem', { name: 'Log out' }).click()
    await expect(page).toHaveURL(/\/login$/)
    await expect(page.getByRole('button', { name: 'Sign in' })).toBeVisible()

    // The session is gone server-side too: protected pages send us back to the login page.
    await page.goto('/students')
    await expect(page).toHaveURL(/\/login$/)
    await expect(page.getByRole('button', { name: 'Sign in' })).toBeVisible()
  })

  test('a deep link while signed out returns to that page after login', async ({ page }) => {
    await page.goto('/audit-log')
    await expect(page).toHaveURL(/\/login$/)
    await login(page, USERS.superAdmin.username, USERS.superAdmin.password)
    await expect(page).toHaveURL(/\/audit-log$/)
    await expect(page.getByRole('heading', { name: 'Audit Log' })).toBeVisible()
  })
})
