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
const confirmPayment = (page: Page) => page.getByRole('button', { name: 'Confirm & Save' })
const searchBox = (page: Page) => page.getByRole('combobox', { name: 'Find student' })

/** window.print() is replaced by a counter, so tests can see that (and how often) the receipt was printed. */
async function stubPrint(page: Page) {
  await page.addInitScript(() => {
    const w = window as unknown as { __printCount: number }
    w.__printCount = 0
    window.print = () => {
      w.__printCount += 1
    }
  })
}
const printCount = (page: Page) => page.evaluate(() => (window as unknown as { __printCount: number }).__printCount)

/** Records the payment: review, then the explicit confirmation; returns the receipt number shown on success. */
async function collectAndConfirm(page: Page, amount: number): Promise<string> {
  await submitPayment(page).click()
  await expect(page.getByRole('group', { name: 'Confirm payment' })).toContainText(`Collect ₹${amount.toLocaleString('en-IN')}`)
  await confirmPayment(page).click()
  const success = page.getByRole('status').filter({ hasText: 'Payment recorded' })
  await expect(success).toBeVisible()
  const receiptNo = (await success.getByText(/^Receipt No\./).innerText()).replace(/^Receipt No\.\s*/, '').trim()
  expect(receiptNo.length).toBeGreaterThan(0)
  return receiptNo
}

async function expectReceipt(page: Page, student: { name: string }, amount: number, receivedBy: string, words: string): Promise<string> {
  await expect(page).toHaveURL(/\/receipts\/[^/?]+(\?print=1)?$/)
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
  await expect(main.getByTestId('amount-in-words')).toContainText(words)
  return receiptNo
}

test.describe('Admin', () => {
  test.use({ storageState: storageStateFor('admin') })

  test('adds a student, collects a fee, gets a receipt, and the balance goes down', async ({ page }) => {
    await stubPrint(page)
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
    // 'View ledger' opens the profile's Fees tab; payments are on their own tab.
    await page.getByRole('tab', { name: 'Payments' }).click()
    await expect(page.getByText('No payments yet')).toBeVisible()

    // Collect Fee, with the student preselected.
    await page.getByRole('main').getByRole('link', { name: 'Collect Fee' }).click()
    await expect(page).toHaveURL(/\/collect-fee(\?studentId=[^&]+)?$/)
    expect(await amountAfterCaption(page, 'Due Now')).toBe(dueBefore)
    expect(await amountInRow(page, 'Due now')).toBe(dueBefore)
    const totalOutstanding = await amountInRow(page, 'Total outstanding')
    expect(totalOutstanding).toBeGreaterThanOrEqual(dueBefore)
    // Admins may grant a concession. The amount starts as what is due now, ready to type over.
    await expect(field(page, 'Concession')).toBeVisible()
    await expect(field(page, 'Amount Received')).toHaveValue(String(dueBefore))
    await expect(field(page, 'Amount Received')).toBeFocused()

    // Paying more than everything outstanding (upcoming charges included) is blocked.
    await field(page, 'Amount Received').fill(String(totalOutstanding + 1000))
    await expect(page.getByText(/^Exceeds total outstanding of/)).toBeVisible()
    await submitPayment(page).click()
    await expect(page.getByText(/exceeds the total outstanding/i)).toBeVisible()
    await expect(page).toHaveURL(/\/collect-fee(\?studentId=[^&]+)?$/)

    // A normal payment needs an explicit confirmation, then shows its receipt number.
    await field(page, 'Amount Received').fill('500')
    await expect(page.getByText(/^Exceeds total outstanding of/)).toHaveCount(0)
    const shownReceiptNo = await collectAndConfirm(page, 500)

    // "Print receipt" opens the receipt and prints it once.
    await page.getByRole('button', { name: 'Print receipt' }).click()
    const receiptNo = await expectReceipt(page, student, 500, USERS.admin.username, 'Rupees Five Hundred Only')
    expect(receiptNo).toBe(shownReceiptNo)
    await expect.poll(() => printCount(page)).toBe(1)
    await expect(page).toHaveURL(/\/receipts\/[^/?]+$/)
    await expect(page.getByRole('main').getByText(`Father ${id}`, { exact: true })).toBeVisible()

    // Back on the ledger the balance has gone down by the payment, which is listed with its receipt number.
    await page.getByRole('link', { name: '← Back to ledger' }).click()
    await expect(page.getByRole('heading', { name: 'Student Ledger' })).toBeVisible()
    await expect.poll(() => amountAfterCaption(page, 'Due to Date')).toBe(dueBefore - 500)
    await page.getByRole('tab', { name: 'Payments' }).click()
    await expect(page.getByRole('link', { name: receiptNo, exact: true })).toBeVisible()
  })
})

test.describe('Staff', () => {
  test.use({ storageState: storageStateFor('staff') })

  test('finds a student by keyboard, collects a fee with confirmation, prints in the remembered layout, next student', async ({ page }) => {
    await stubPrint(page)
    const id = unique()
    const admin = await apiAs('admin')
    const student = await createStudent(admin, { admissionNo: uniqueAdmissionNo(), name: `Staff Pay ${id}` })
    await admin.dispose()

    await page.goto('/')
    await navLink(page, 'Collect Fee').click()
    await expect(page).toHaveURL(/\/collect-fee$/)

    // F2 jumps to the search; the admission number finds the student; Down/Enter picks the result.
    await page.evaluate(() => (document.activeElement as HTMLElement | null)?.blur())
    await page.keyboard.press('F2')
    await expect(searchBox(page)).toBeFocused()
    await page.keyboard.type(String(student.admissionNo))
    const option = page.getByRole('option', { name: new RegExp(student.name) })
    await expect(option).toBeVisible()
    await page.keyboard.press('ArrowDown')
    await expect(option).toHaveAttribute('aria-selected', 'true')
    await page.keyboard.press('Enter')

    const main = page.getByRole('main')
    await expect(main.getByText(student.name, { exact: true })).toBeVisible()
    await expect(searchBox(page)).toHaveValue('')
    const dueNow = await amountAfterCaption(page, 'Due Now')
    expect(dueNow).toBeGreaterThan(0)
    // Concessions are for Admins only.
    await expect(page.getByText('Concession', { exact: true })).toHaveCount(0)

    // Amount is pre-filled with the due and focused; Enter reviews, Esc goes back, Enter twice records it.
    const amount = field(page, 'Amount Received')
    await expect(amount).toHaveValue(String(dueNow))
    await expect(amount).toBeFocused()
    await amount.fill('100')
    await page.keyboard.press('Enter')
    await expect(confirmPayment(page)).toBeFocused()
    await page.keyboard.press('Escape')
    await expect(page.getByRole('group', { name: 'Confirm payment' })).toHaveCount(0)
    await expect(amount).toBeFocused()
    await page.keyboard.press('Enter')
    await expect(confirmPayment(page)).toBeFocused()
    await page.keyboard.press('Enter')
    const success = page.getByRole('status').filter({ hasText: 'Payment recorded' })
    await expect(success).toContainText('₹100')
    await expect(success).toContainText(/Receipt No\.\s*\S+/)

    // Print: the receipt page prints once; choose the 80 mm thermal layout, which this computer remembers.
    await expect(page.getByRole('button', { name: 'Print receipt' })).toBeFocused()
    await page.keyboard.press('Enter')
    await expectReceipt(page, student, 100, USERS.staff.username, 'Rupees One Hundred Only')
    await expect.poll(() => printCount(page)).toBe(1)
    await page.getByText('Thermal 80 mm', { exact: true }).click()
    await expect(page.getByTestId('receipt-document')).toHaveAttribute('data-layout', 'thermal80')
    await page.reload()
    await expect(page.getByTestId('receipt-document')).toHaveAttribute('data-layout', 'thermal80')
    await expect(page.getByRole('radio', { name: 'Thermal 80 mm' })).toBeChecked()
    expect(await printCount(page)).toBe(0) // the reload did not print again

    // Next student: back to an empty Collect Fee with the search focused.
    await page.getByRole('button', { name: 'Next student' }).click()
    await expect(page).toHaveURL(/\/collect-fee$/)
    await expect(searchBox(page)).toBeFocused()

    // The balance went down by the payment.
    await page.goto(`/students/${student.id}`)
    await expect.poll(() => amountAfterCaption(page, 'Due to Date')).toBe(dueNow - 100)
  })

  test('opens /collect-fee?studentId= with the student preselected', async ({ page }) => {
    const admin = await apiAs('admin')
    const student = await createStudent(admin, { admissionNo: uniqueAdmissionNo(), name: `Preselect ${unique()}` })
    await admin.dispose()

    await page.goto(`/collect-fee?studentId=${student.id}`)
    await expect(page.getByRole('main').getByText(student.name, { exact: true })).toBeVisible()
    await expect(field(page, 'Amount Received')).toBeFocused()
  })
})
