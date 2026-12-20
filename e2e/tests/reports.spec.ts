import { test, expect } from '@playwright/test'
import { SEEDED_SCHOOL, USERS, apiAs, createStudent, field, navLink, storageStateFor, unique, uniqueAdmissionNo } from './helpers'

test.describe('Reports (Staff)', () => {
  test.use({ storageState: storageStateFor('staff') })

  test("a fee just collected shows in today's daily collection, and Export Excel downloads it", async ({ page }) => {
    // Never open a real print dialog.
    await page.addInitScript(() => { window.print = () => {} })
    const admin = await apiAs('admin')
    const student = await createStudent(admin, { admissionNo: uniqueAdmissionNo(), name: `Report Kid ${unique()}` })
    await admin.dispose()

    // Collect a fee at the counter.
    await page.goto(`/collect-fee?studentId=${student.id}`)
    await expect(page.getByRole('main').getByText(student.name, { exact: true })).toBeVisible()
    await field(page, 'Amount Received').fill('123')
    await page.getByRole('button', { name: 'Collect Fee & Generate Receipt' }).click()
    await page.getByRole('button', { name: 'Confirm & Save' }).click()
    const success = page.getByRole('status').filter({ hasText: 'Payment recorded' })
    await expect(success).toBeVisible()
    const receiptNo = (await success.getByText(/^Receipt No\./).innerText()).replace(/^Receipt No\.\s*/, '').trim()

    // Reports -> Daily Collection (today by default): the receipt is listed with the collector.
    await page.goto('/')
    await navLink(page, 'Reports').click()
    await expect(page).toHaveURL(/\/reports/)
    await expect(page.getByRole('tab')).toHaveText(['Daily Collection', 'Defaulter List'])
    const main = page.getByRole('main')
    await expect(main.getByRole('heading', { name: 'Daily Collection' })).toBeVisible()
    await expect(main.getByText(SEEDED_SCHOOL.name, { exact: true })).toBeVisible()
    const receipts = main.getByRole('region', { name: 'Receipts' })
    const row = receipts.getByRole('row').filter({ hasText: receiptNo })
    await expect(row).toContainText(student.name)
    await expect(row).toContainText('₹123')
    await expect(row).toContainText(USERS.staff.username)
    await expect(receipts.getByRole('row').last()).toContainText('Total')

    // Export Excel triggers a real .xlsx download.
    const downloadPromise = page.waitForEvent('download')
    await main.getByRole('button', { name: 'Export Excel' }).click()
    const download = await downloadPromise
    expect(download.suggestedFilename()).toMatch(/^daily-collection_\d{4}-\d{2}-\d{2}\.xlsx$/)
    const path = await download.path()
    expect(path).toBeTruthy()
  })
})
