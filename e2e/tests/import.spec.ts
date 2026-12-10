import { test, expect } from '@playwright/test'
import * as XLSX from 'xlsx'
import { navLink, storageStateFor, unique, uniqueAdmissionNo } from './helpers'

test.use({ storageState: storageStateFor('admin') })

// Headers as read by backend/SchoolFeeBackend/Application/Services/StudentImportService.cs
// (required: Admission No, Student Name, Class; the rest optional).
const HEADERS = ['Admission No', 'Student Name', 'Class', "Father's Name", "Mother's Name", 'Gender', 'Contact No', 'Transport (Yes/No)', 'Status']

test('Admin imports students from Excel: dry run saves nothing, confirm saves them', async ({ page, context }, testInfo) => {
  const tag = `Imp${unique()}`
  const firstAdmission = uniqueAdmissionNo()
  const students = [
    { admissionNo: firstAdmission, name: `${tag} Asha`, className: 'Class 1', father: `Ravi ${tag}`, mother: `Sita ${tag}`, gender: 'Female' },
    { admissionNo: firstAdmission + 1, name: `${tag} Bharat`, className: 'Class 2', father: `Mohan ${tag}`, mother: `Gita ${tag}`, gender: 'Male' },
  ]

  const sheet = XLSX.utils.aoa_to_sheet([
    HEADERS,
    ...students.map((s) => [s.admissionNo, s.name, s.className, s.father, s.mother, s.gender, '9876543210', 'No', 'Active']),
  ])
  const workbook = XLSX.utils.book_new()
  XLSX.utils.book_append_sheet(workbook, sheet, 'Student Master')
  const file = testInfo.outputPath('students.xlsx')
  XLSX.writeFile(workbook, file)

  await page.goto('/')
  await navLink(page, 'Students').click()
  await page.getByRole('main').getByRole('link', { name: 'Import' }).click()
  await expect(page.getByRole('heading', { name: 'Import Students' })).toBeVisible()

  await page.getByLabel('Excel file (.xlsx/.xls)').setInputFiles(file)
  await expect(page.getByText('Preview (first 2 rows)')).toBeVisible()
  await expect(page.getByRole('cell', { name: students[0].name })).toBeVisible()

  // Dry run: counts shown, nothing saved.
  await page.getByRole('button', { name: 'Check file' }).click()
  const dryRun = page.getByTestId('dry-run-result')
  await expect(dryRun).toContainText('Check result — nothing has been saved yet')
  await expect(dryRun).toContainText('Ready to import: 2')
  await expect(dryRun).toContainText('Rows with errors: 0')

  const list = await context.newPage()
  await list.goto('/students')
  await list.getByLabel('Search students').fill(tag)
  await expect(list.getByText('No students found')).toBeVisible()

  // Confirm: both rows saved.
  await page.getByRole('button', { name: 'Confirm import' }).click()
  await expect(page.getByRole('status')).toHaveText('Imported 2 students successfully.')

  await list.reload()
  await list.getByLabel('Search students').fill(tag)
  for (const s of students) {
    const row = list.getByRole('row').filter({ hasText: s.name })
    await expect(row).toContainText(String(s.admissionNo))
    await expect(row).toContainText(s.className)
    await expect(row).toContainText('Active')
  }
  await expect(list.getByRole('row').filter({ hasText: tag })).toHaveCount(2)
})
