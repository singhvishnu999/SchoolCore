import { test, expect, type Page } from '@playwright/test'
import {
  SEEDED_CLASS,
  SEEDED_SCHOOL,
  USERS,
  apiAs,
  createStudent,
  field,
  navLink,
  parseRupees,
  storageStateFor,
  unique,
  uniqueAdmissionNo,
} from './helpers'

/** Reads an amount shown in the paragraph right after a caption such as "Due to Date" / "Due Now". */
async function amountAfterCaption(page: Page, caption: string): Promise<number> {
  const value = page.getByText(caption, { exact: true }).locator('xpath=following-sibling::p[1]')
  await expect(value).toHaveText(/₹/)
  return parseRupees(await value.innerText())
}

async function amountInRow(page: Page, label: string): Promise<number> {
  const value = page.getByText(label, { exact: true }).locator('xpath=following-sibling::span[1]')
  await expect(value).toHaveText(/₹/)
  return parseRupees(await value.innerText())
}

const submitPayment = (page: Page) => page.getByRole('button', { name: 'Collect Fee & Generate Receipt' })

async function expectReceipt(page: Page, student: { name: string }, amount: number, receivedBy: string): Promise<string> {
  await expect(page).toHaveURL(/\/receipts\/[^/]+$/)
  const main = page.getByRole('main')
  await expect(main.getByText(SEEDED_SCHOOL.name, { exact: true })).toBeVisible()
  // Format-agnostic: the receipt number scheme is owned by the backend.
  const receiptLine = main.getByText(/^Receipt No\.\s*\S+/)
  await expect(receiptLine).toBeVisible()
  const receiptNo = (await receiptLine.innerText()).replace(/^Receipt No\.\s*/, '').trim()
  expect(receiptNo.length).toBeGreaterThan(0)
  await expect(main.getByRole('button', { name: 'Print Receipt' })).toBeVisible()
  await expect(main.getByText(student.name, { exact: true })).toBeVisible()
  await expect(main.getByText(receivedBy, { exact: true })).toBeVisible()
  const total = main.getByText('Total Received').locator('xpath=following-sibling::span[1]')
  expect(parseRupees(await total.innerText())).toBe(amount)
  return receiptNo
}

test.describe('Admin', () => {
  test.use({ storageState: storageStateFor('admin') })

  test('adds a student, collects a fee, gets a receipt, and the balance goes down', async ({ page }) => {
    const id = unique()
    const student = { name: `Fee Student ${id}`, admissionNo: uniqueAdmissionNo() }

    // Add the student through the UI.
    await page.goto('/')
    await navLink(page, 'Students').click()
    await page.getByRole('button', { name: '+ Add Student' }).click()
    await field(page, 'Admission Number').fill(String(student.admissionNo))
    await field(page, 'Student Name').fill(student.name)
    await field(page, 'Class').selectOption({ label: SEEDED_CLASS.name })
    await field(page, "Father's Name").fill(`Father ${id}`)
    await page.getByRole('button', { name: 'Create Student' }).click()
    await expect(page.getByRole('button', { name: 'Create Student' })).toHaveCount(0)

    await page.getByLabel('Search students').fill(student.name)
    const row = page.getByRole('row').filter({ hasText: student.name })
    await expect(row).toContainText(String(student.admissionNo))
    await expect(row).toContainText(SEEDED_CLASS.name)
    await row.getByRole('link', { name: /View ledger/ }).click()

    // Ledger: the new student owes this year's charges due so far.
    await expect(page.getByRole('heading', { name: 'Student Ledger' })).toBeVisible()
    await expect(page.getByRole('main').getByText(student.name, { exact: true })).toBeVisible()
    const dueBefore = await amountAfterCaption(page, 'Due to Date')
    expect(dueBefore).toBeGreaterThanOrEqual(500)
    await expect(page.getByText('No payments yet')).toBeVisible()

    // Collect Fee, with the student preselected.
    await page.getByRole('main').getByRole('link', { name: 'Collect Fee' }).click()
    await expect(page).toHaveURL(/\/collect-fee$/)
    expect(await amountAfterCaption(page, 'Due Now')).toBe(dueBefore)
    expect(await amountInRow(page, 'Due now')).toBe(dueBefore)
    const totalOutstanding = await amountInRow(page, 'Total outstanding')
    expect(totalOutstanding).toBeGreaterThanOrEqual(dueBefore)
    // Admins may grant a concession.
    await expect(field(page, 'Concession')).toBeVisible()

    // Paying more than everything outstanding (upcoming charges included) is blocked.
    await field(page, 'Amount Received').fill(String(totalOutstanding + 1000))
    await expect(page.getByText(/^Exceeds total outstanding of/)).toBeVisible()
    await submitPayment(page).click()
    await expect(page.getByText(/exceeds the total outstanding/i)).toBeVisible()
    await expect(page).toHaveURL(/\/collect-fee$/)

    // A normal payment succeeds and opens the receipt.
    await field(page, 'Amount Received').fill('500')
    await expect(page.getByText(/^Exceeds total outstanding of/)).toHaveCount(0)
    await submitPayment(page).click()
    const receiptNo = await expectReceipt(page, student, 500, USERS.admin.username)

    // Back on the ledger the balance has gone down by the payment, which is listed with its receipt number.
    await page.getByRole('link', { name: '← Back to ledger' }).click()
    await expect(page.getByRole('heading', { name: 'Student Ledger' })).toBeVisible()
    await expect.poll(() => amountAfterCaption(page, 'Due to Date')).toBe(dueBefore - 500)
    await expect(page.getByRole('link', { name: receiptNo, exact: true })).toBeVisible()
  })
})

test.describe('Staff', () => {
  test.use({ storageState: storageStateFor('staff') })

  test('finds a student, sees the amount due, collects a fee without a concession field', async ({ page }) => {
    const id = unique()
    const admin = await apiAs('admin')
    const student = await createStudent(admin, { admissionNo: uniqueAdmissionNo(), name: `Staff Pay ${id}` })
    await admin.dispose()

    await page.goto('/')
    await navLink(page, 'Collect Fee').click()
    await field(page, 'Find student').fill(student.name)
    await page.getByRole('button', { name: new RegExp(student.name) }).click()

    const main = page.getByRole('main')
    await expect(main.getByText(student.name, { exact: true })).toBeVisible()
    const dueNow = await amountAfterCaption(page, 'Due Now')
    expect(dueNow).toBeGreaterThan(0)
    // Concessions are for Admins only.
    await expect(page.getByText('Concession', { exact: true })).toHaveCount(0)

    await field(page, 'Amount Received').fill('100')
    await submitPayment(page).click()
    await expectReceipt(page, student, 100, USERS.staff.username)

    await page.getByRole('link', { name: '← Back to ledger' }).click()
    await expect.poll(() => amountAfterCaption(page, 'Due to Date')).toBe(dueNow - 100)
  })
})
