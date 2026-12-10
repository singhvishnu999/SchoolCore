import { test, expect, type Page } from '@playwright/test'
import { USERS, apiAs, createPayment, createStudent, navLink, storageStateFor, unique, uniqueAdmissionNo } from './helpers'

test.use({ storageState: storageStateFor('admin') })

async function filterTable(page: Page, table: string) {
  await page.getByLabel('Table').fill(table)
  await expect(page.getByRole('row').nth(1).getByRole('cell').nth(1)).toHaveText(table)
}

test('Admin sees the student and payment entries in the audit log', async ({ page }) => {
  const id = unique()
  const name = `Audit Kid ${id}`
  const admissionNo = uniqueAdmissionNo()
  // A distinctive amount so this test's payment entry can be told apart from others.
  const amount = 300 + Math.floor(Math.random() * 600)

  const api = await apiAs('admin')
  const student = await createStudent(api, { admissionNo, name })
  await createPayment(api, { studentId: student.id, amount, receivedBy: USERS.admin.username })
  await api.dispose()

  await page.goto('/')
  await navLink(page, 'Audit Log').click()
  await expect(page.getByRole('heading', { name: 'Audit Log' })).toBeVisible()

  await filterTable(page, 'students')
  const studentEntry = page.getByRole('row').filter({ hasText: `#${admissionNo} ${name}` })
  await expect(studentEntry).toHaveCount(1)
  await expect(studentEntry).toContainText('Student created')
  await expect(studentEntry).toContainText(USERS.admin.username)

  await filterTable(page, 'payments')
  const paymentEntry = page
    .getByRole('row')
    .filter({ hasText: 'Fee collection entry' })
    .filter({ hasText: USERS.admin.username })
    .filter({ hasText: new RegExp(`→\\s*${amount}(\\.0+)?(?!\\d)`) })
  await expect(paymentEntry.first()).toBeVisible()
})
