import { test, expect, type Page } from '@playwright/test'
import { SEEDED_SCHOOL, TEST_PASSWORD, USERS, apiAs, createSchool, createUser, navLink, storageStateFor, unique } from './helpers'

test.use({ storageState: storageStateFor('admin') })

const userRow = (page: Page, username: string) =>
  page.getByRole('row').filter({ has: page.getByRole('cell', { name: username, exact: true }) })

const ACTIONS = ['Edit', 'Reset password', 'Disable', 'Delete'] as const

test('Admin manages only Staff of their own school', async ({ page }) => {
  const id = unique()
  const otherAdmin = `e2e.peer.${id}`
  const otherSchoolStaff = `e2e.away.${id}`
  const newStaff = `e2e.mystaff.${id}`

  // Setup (as SuperAdmin): a second Admin in the seeded school, and a Staff user in a different school.
  const superAdmin = await apiAs('superAdmin')
  await createUser(superAdmin, { username: otherAdmin, password: TEST_PASSWORD, role: 'Admin', schoolId: SEEDED_SCHOOL.id })
  const otherSchool = await createSchool(superAdmin, `Away School ${id}`)
  await createUser(superAdmin, { username: otherSchoolStaff, password: TEST_PASSWORD, role: 'Staff', schoolId: otherSchool.id })
  await superAdmin.dispose()

  await page.goto('/')
  await navLink(page, 'Users').click()
  await expect(page.getByRole('heading', { name: 'User Management' })).toBeVisible()

  // An Admin can only create Staff, always in their own school (no school picker).
  await expect(page.getByLabel('Role').getByRole('option')).toHaveText(['Staff'])
  await expect(page.getByLabel('School', { exact: true })).toHaveCount(0)
  await page.getByLabel('Username').fill(newStaff)
  await page.getByLabel('Password (required)').fill(TEST_PASSWORD)
  await page.getByRole('button', { name: 'Add User' }).click()
  await expect(userRow(page, newStaff)).toContainText('Staff')

  // Own-school Staff: every action.
  for (const staff of [newStaff, USERS.staff.username]) {
    for (const action of ACTIONS) {
      await expect(userRow(page, staff).getByRole('button', { name: action, exact: true })).toBeVisible()
    }
  }

  // Another Admin of the same school, and the Admin's own row: listed, but no actions at all.
  for (const admin of [otherAdmin, USERS.admin.username]) {
    await expect(userRow(page, admin)).toContainText('Admin')
    await expect(userRow(page, admin).getByRole('button')).toHaveCount(0)
  }

  // Users of other schools and SuperAdmins are not listed.
  await expect(userRow(page, otherSchoolStaff)).toHaveCount(0)
  await expect(userRow(page, USERS.superAdmin.username)).toHaveCount(0)
})
