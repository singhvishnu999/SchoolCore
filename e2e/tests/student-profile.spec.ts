import { test, expect } from '@playwright/test'
import { API_URL, SEEDED_CLASS, USERS, apiAs, createPayment, navLink, storageStateFor, unique, uniqueAdmissionNo } from './helpers'

async function createStudentWithDates(role: 'admin', name: string, admissionNo: number) {
  const api = await apiAs(role)
  const response = await api.post(`${API_URL}/students`, {
    data: {
      admissionNo,
      name,
      classId: SEEDED_CLASS.id,
      className: SEEDED_CLASS.name,
      transportOpted: false,
      birthCertificateSubmitted: false,
      aadhaarSubmitted: false,
      fatherName: `Father ${name}`,
      contactNo: '9876500000',
      dob: '2015-03-04',
      status: 'Active',
    },
  })
  expect(response.status(), await response.text()).toBe(201)
  const student = (await response.json()) as { id: string; dob: string }
  expect(student.dob).toBe('2015-03-04')
  const payment = await createPayment(api, { studentId: student.id, amount: 200, receivedBy: USERS.admin.username })
  await api.dispose()
  return { id: student.id, receiptNo: payment.receiptNo }
}

test.describe('Admin', () => {
  test.use({ storageState: storageStateFor('admin') })

  test('opens a student profile from the list and switches tabs (URL keeps the tab)', async ({ page }) => {
    const name = `Profile Kid ${unique()}`
    const student = await createStudentWithDates('admin', name, uniqueAdmissionNo())

    await page.goto('/')
    await navLink(page, 'Students').click()
    await page.getByLabel('Search students').fill(name)
    await page.getByRole('row').filter({ hasText: name }).getByRole('link', { name, exact: true }).click()

    // Header and Overview.
    await expect(page).toHaveURL(new RegExp(`/students/${student.id}$`))
    const main = page.getByRole('main')
    await expect(main.getByRole('heading', { name })).toBeVisible()
    await expect(main.getByText(`Father ${name}`).first()).toBeVisible()
    await expect(main.getByRole('link', { name: 'Collect Fee' })).toHaveAttribute('href', `/collect-fee?studentId=${student.id}`)
    await expect(page.getByRole('tab', { name: 'Overview' })).toHaveAttribute('aria-selected', 'true')
    await expect(page.getByRole('tabpanel').getByText(/^04[ -]Mar[ -]2015$/)).toBeVisible()

    // Fees tab by click; the tab survives a reload.
    await page.getByRole('tab', { name: 'Fees & Ledger' }).click()
    await expect(page).toHaveURL(/\?tab=fees$/)
    await page.reload()
    await expect(page.getByRole('tab', { name: 'Fees & Ledger' })).toHaveAttribute('aria-selected', 'true')
    await expect(page.getByRole('button', { name: '+ Add Charge' })).toBeVisible()

    // Payments by keyboard (arrow right from the selected tab).
    await page.getByRole('tab', { name: 'Fees & Ledger' }).focus()
    await page.keyboard.press('ArrowRight')
    await expect(page.getByRole('tab', { name: 'Payments' })).toBeFocused()
    await expect(page).toHaveURL(/\?tab=payments$/)
    await expect(page.getByRole('link', { name: student.receiptNo, exact: true })).toHaveAttribute('href', /\/receipts\//)

    // History: the student's own audit entries.
    await page.getByRole('tab', { name: 'History' }).click()
    await expect(page.getByRole('tabpanel').getByText(/Student created/)).toBeVisible()

    // Editing the date of birth shows up in History.
    await main.getByRole('button', { name: 'Edit Student' }).click()
    await expect(page.getByRole('tab', { name: 'Overview' })).toHaveAttribute('aria-selected', 'true')
    await page.getByLabel('Date of Birth').fill('2015-03-05')
    await page.getByRole('button', { name: 'Save changes' }).click()
    await expect(page.getByRole('tabpanel').getByText(/^05[ -]Mar[ -]2015$/)).toBeVisible()
    await page.getByRole('tab', { name: 'History' }).click()
    await expect(page.getByRole('row').filter({ hasText: 'dob' })).toContainText('2015-03-05')
  })
})

test.describe('Staff', () => {
  test.use({ storageState: storageStateFor('staff') })

  test('has no History tab, even when the URL asks for it', async ({ page }) => {
    const name = `Profile Staff ${unique()}`
    const student = await createStudentWithDates('admin', name, uniqueAdmissionNo())

    await page.goto(`/students/${student.id}?tab=history`)
    await expect(page.getByRole('main').getByRole('heading', { name })).toBeVisible()
    await expect(page.getByRole('tab', { name: 'Overview' })).toHaveAttribute('aria-selected', 'true')
    await expect(page.getByRole('tab', { name: 'History' })).toHaveCount(0)
    await page.getByRole('tab', { name: 'Payments' }).click()
    await expect(page.getByRole('link', { name: student.receiptNo, exact: true })).toBeVisible()
  })
})
