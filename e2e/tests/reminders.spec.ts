import { test, expect } from '@playwright/test'
import { API_URL, SEEDED_CLASS, SEEDED_SCHOOL, USERS, apiAs, navLink, storageStateFor, unique, uniqueAdmissionNo } from './helpers'

/** A student of the seeded school with a mobile number and an overdue charge, so it is on the Defaulters list. */
async function createDefaulter(name: string, contactNo: string) {
  const api = await apiAs('admin')
  const created = await api.post(`${API_URL}/students`, {
    data: {
      admissionNo: uniqueAdmissionNo(),
      name,
      classId: SEEDED_CLASS.id,
      className: SEEDED_CLASS.name,
      transportOpted: false,
      birthCertificateSubmitted: false,
      aadhaarSubmitted: false,
      fatherName: `Father ${name}`,
      contactNo,
      status: 'Active',
    },
  })
  expect(created.status(), await created.text()).toBe(201)
  const student = (await created.json()) as { id: string }
  const charge = await api.post(`${API_URL}/students/${student.id}/charges`, {
    data: { chargeTypeId: 'ct-books', chargeTypeName: 'Books', description: 'Overdue books', amount: 777, dueDate: '2020-01-01' },
  })
  expect(charge.status(), await charge.text()).toBe(201)
  await api.dispose()
  return student.id
}

test.describe('Fee reminders (Staff)', () => {
  test.use({ storageState: storageStateFor('staff') })

  test('WhatsApp reminder opens wa.me with the message and is recorded in the student history', async ({ page, context }) => {
    const name = `Reminder Kid ${unique()}`
    const studentId = await createDefaulter(name, '+91 98765 12345')
    // Never reach the real WhatsApp: the popup is answered locally.
    await context.route('https://wa.me/**', (route) => route.fulfill({ status: 200, contentType: 'text/html', body: '<p>wa.me stub</p>' }))
    await context.grantPermissions(['clipboard-read', 'clipboard-write'])

    await page.goto('/')
    await navLink(page, 'Defaulters').click()
    const row = page.getByRole('row').filter({ hasText: name })
    const link = row.getByRole('link', { name: `WhatsApp reminder to ${name}` })
    await expect(row).toBeVisible({ timeout: 30_000 })
    await expect(link).toHaveAttribute('href', /^https:\/\/wa\.me\/919876512345\?text=/)
    // The school's details arrive with the schools query; wait until the message carries them.
    await expect.poll(async () => new URL((await link.getAttribute('href'))!).searchParams.get('text')).toContain(SEEDED_SCHOOL.name)
    const text = new URL((await link.getAttribute('href'))!).searchParams.get('text')!
    expect(text).toContain(`${name} (${SEEDED_CLASS.name})`)
    expect(text).toMatch(/₹[\d,]+/)
    expect(text).toContain('Dear Parent')
    expect(text).toContain('आदरणीय अभिभावक')

    // Copy message puts the same text on the clipboard.
    await row.getByRole('button', { name: `Copy reminder message for ${name}` }).click()
    await expect(row.getByRole('button', { name: `Copy reminder message for ${name}` })).toHaveText('Copied ✓')
    // The OS clipboard may turn new lines into CRLF (Windows).
    expect((await page.evaluate(() => navigator.clipboard.readText())).replace(/\r\n/g, '\n')).toBe(text)

    const recorded = page.waitForResponse((r) => r.url().endsWith(`/api/students/${studentId}/reminders`) && r.request().method() === 'POST')
    const popupPromise = page.waitForEvent('popup')
    await link.click()
    const popup = await popupPromise
    expect(popup.url()).toMatch(/^https:\/\/wa\.me\/919876512345\?text=/)
    await popup.close()
    expect((await recorded).status()).toBe(201)

    // The Admin sees it on the History tab.
    const admin = await apiAs('admin')
    const history = await admin.get(`${API_URL}/audit-log`, { params: { page: 1, pageSize: 20, table: 'students', recordId: studentId } })
    const entries = ((await history.json()) as { items: { field: string | null; newValue: string | null; changedBy: string; reason: string | null }[] }).items
    const reminder = entries.find((e) => e.field === 'reminder')
    expect(reminder?.newValue).toBe('WhatsApp')
    expect(reminder?.changedBy).toBe(USERS.staff.username)
    expect(reminder?.reason).toMatch(/^Fee reminder sent via WhatsApp \(balance [\d.]+ due as of \d{4}-\d{2}-\d{2}\)$/)
    await admin.dispose()
  })

  test('an invalid number disables the WhatsApp action', async ({ page }) => {
    const name = `No Mobile Kid ${unique()}`
    await createDefaulter(name, '0612-2345678')
    await page.goto('/defaulters')
    const row = page.getByRole('row').filter({ hasText: name })
    // The lazily loaded page can take a while on a cold dev server.
    await expect(row).toBeVisible({ timeout: 30_000 })
    await expect(row.getByLabel(`WhatsApp reminder to ${name} (unavailable: no valid mobile number)`)).toHaveAttribute('title', /valid 10-digit Indian mobile/)
    await expect(row.getByRole('link', { name: `WhatsApp reminder to ${name}` })).toHaveCount(0)
  })
})

test.describe('Fee reminders (Admin)', () => {
  test.use({ storageState: storageStateFor('admin') })

  test('History tab shows a reminder', async ({ page }) => {
    const name = `History Reminder Kid ${unique()}`
    const studentId = await createDefaulter(name, '9123456789')
    const api = await apiAs('admin')
    const response = await api.post(`${API_URL}/students/${studentId}/reminders`, { data: { channel: 'Letter' } })
    expect(response.status(), await response.text()).toBe(201)
    await api.dispose()

    await page.goto(`/students/${studentId}?tab=history`)
    const entry = page.getByRole('tabpanel').getByRole('row').filter({ hasText: 'Fee reminder sent as a printed letter' })
    await expect(entry).toContainText('reminder')
    await expect(entry).toContainText('Letter')
    await expect(entry).toContainText(USERS.admin.username)
  })
})
