import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { dashboardsApi, schoolsApi, studentsApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import { aSchool } from '@/test/fixtures'
import { REMINDER_TEMPLATE_KEY_PREFIX } from '@/lib/reminders'
import type { DefaulterRow } from '@/types'
import { DefaultersPage } from './DefaultersPage'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

function aDefaulter(overrides: Partial<DefaulterRow> = {}): DefaulterRow {
  return {
    studentId: 'stu-1',
    admissionNo: 101,
    name: 'Aarav Kumar',
    className: 'Class 5',
    contactNo: '+91 98765 43210',
    balance: 12500,
    schoolId: 'school-1',
    fatherName: 'Raj Kumar',
    ...overrides,
  }
}

const rows = [
  aDefaulter(),
  aDefaulter({ studentId: 'stu-2', admissionNo: 102, name: 'Diya Singh', className: 'Class 3', contactNo: '0612-2345678', balance: 800.5, fatherName: null }),
]

function renderPage(role: 'Admin' | 'Staff' = 'Admin') {
  authState.current = makeAuth(makeUser(role))
  return renderWithProviders(<DefaultersPage />, { route: '/defaulters' })
}

describe('DefaultersPage reminders', () => {
  beforeEach(() => {
    vi.mocked(dashboardsApi.defaulters).mockResolvedValue(rows)
    vi.mocked(schoolsApi.list).mockResolvedValue([aSchool({ principalPhone: '9431012345', address: 'Boring Road, Patna' })])
    vi.mocked(studentsApi.recordReminder).mockResolvedValue({
      studentId: 'stu-1', channel: 'WhatsApp', balance: 12500, asOf: '2026-12-20', sentBy: 'admin.user', sentAt: '2026-12-20T10:00:00Z',
    })
  })

  afterEach(() => {
    vi.clearAllMocks()
    window.localStorage.clear()
  })

  it('links to wa.me with the normalised number and the filled message, and records the reminder', async () => {
    const user = userEvent.setup()
    renderPage()
    const link = await screen.findByRole('link', { name: 'WhatsApp reminder to Aarav Kumar' })
    await waitFor(() => expect(link.getAttribute('href')).toContain('9431012345'))
    const href = link.getAttribute('href')!
    expect(href.startsWith('https://wa.me/919876543210?text=')).toBe(true)
    const text = new URL(href).searchParams.get('text')!
    expect(text).toContain('Aarav Kumar (Class 5)')
    expect(text).toContain('₹12,500')
    expect(text).toContain('Green Valley Academy')
    expect(link).toHaveAttribute('target', '_blank')
    expect(link).toHaveAttribute('rel', 'noopener noreferrer')

    link.addEventListener('click', (e) => e.preventDefault())
    await user.click(link)
    expect(studentsApi.recordReminder).toHaveBeenCalledWith('stu-1', 'WhatsApp')
  })

  it('disables WhatsApp with a tooltip when the number is not a valid mobile', async () => {
    renderPage('Staff')
    const disabled = await screen.findByLabelText(/WhatsApp reminder to Diya Singh \(unavailable/)
    expect(disabled.tagName).toBe('SPAN')
    expect(disabled).toHaveAttribute('aria-disabled', 'true')
    expect(disabled.getAttribute('title')).toMatch(/valid 10-digit Indian mobile/)
    expect(screen.queryByRole('link', { name: 'WhatsApp reminder to Diya Singh' })).not.toBeInTheDocument()
  })

  it('copies the message to the clipboard', async () => {
    const user = userEvent.setup()
    const writeText = vi.fn().mockResolvedValue(undefined)
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true })
    renderPage()
    await user.click(await screen.findByRole('button', { name: 'Copy reminder message for Diya Singh' }))
    expect(writeText).toHaveBeenCalledWith(expect.stringContaining('Diya Singh (Class 3)'))
    expect(writeText.mock.calls[0][0]).toContain('₹800.50')
    expect(await screen.findByText('Copied ✓')).toBeInTheDocument()
    expect(studentsApi.recordReminder).not.toHaveBeenCalled()
  })

  it('uses the school template saved by an Admin', async () => {
    const user = userEvent.setup()
    renderPage()
    await user.click(await screen.findByRole('button', { name: 'Edit reminder message' }))
    const dialog = screen.getByRole('dialog', { name: 'Reminder message' })
    const textarea = within(dialog).getByRole('textbox')
    await user.clear(textarea)
    // userEvent treats { as a key descriptor: {{ types a literal brace.
    await user.type(textarea, 'Pay {{amount} for {{studentName} - {{schoolName}')
    await user.click(within(dialog).getByRole('button', { name: 'Save' }))

    expect(window.localStorage.getItem(`${REMINDER_TEMPLATE_KEY_PREFIX}school-1`)).toBe('Pay {amount} for {studentName} - {schoolName}')
    const href = screen.getByRole('link', { name: 'WhatsApp reminder to Aarav Kumar' }).getAttribute('href')!
    expect(new URL(href).searchParams.get('text')).toBe('Pay ₹12,500 for Aarav Kumar - Green Valley Academy')
  })

  it('Staff cannot edit the template', async () => {
    renderPage('Staff')
    await screen.findByRole('link', { name: 'WhatsApp reminder to Aarav Kumar' })
    expect(screen.queryByRole('button', { name: 'Edit reminder message' })).not.toBeInTheDocument()
  })

  it('prints one letter per selected student, then records them', async () => {
    const user = userEvent.setup()
    let lettersAtPrint: HTMLElement[] = []
    let cssAtPrint = ''
    const print = vi.spyOn(window, 'print').mockImplementation(() => {
      lettersAtPrint = screen.queryAllByTestId('reminder-letter')
      cssAtPrint = screen.getByTestId('reminder-print-root').querySelector('style')?.textContent ?? ''
    })
    renderPage()
    const button = await screen.findByRole('button', { name: /Print reminder letters/ })
    expect(button).toBeDisabled()

    await user.click(screen.getByRole('checkbox', { name: 'Select all students' }))
    expect(screen.getByRole('button', { name: 'Print reminder letters (2)' })).toBeEnabled()
    await user.selectOptions(screen.getByRole('combobox', { name: 'Paper size' }), 'A4')
    await user.click(screen.getByRole('button', { name: 'Print reminder letters (2)' }))

    await waitFor(() => expect(print).toHaveBeenCalledTimes(1))
    expect(lettersAtPrint).toHaveLength(2)
    expect(cssAtPrint).toContain('size: A4 portrait')
    const [first, second] = lettersAtPrint
    expect(first).toHaveTextContent('Green Valley Academy')
    expect(first).toHaveTextContent('Boring Road, Patna')
    expect(first).toHaveTextContent('Ph: 9431012345')
    expect(first).toHaveTextContent('Shri Raj Kumar')
    expect(first).toHaveTextContent('Parent / Guardian of Aarav Kumar')
    expect(first).toHaveTextContent('₹12,500')
    expect(second).toHaveTextContent('Diya Singh')
    expect(second).not.toHaveTextContent('Shri')

    await waitFor(() => expect(screen.queryByTestId('reminder-print-root')).not.toBeInTheDocument())
    await waitFor(() => expect(studentsApi.recordReminder).toHaveBeenCalledTimes(2))
    expect(studentsApi.recordReminder).toHaveBeenCalledWith('stu-1', 'Letter')
    expect(studentsApi.recordReminder).toHaveBeenCalledWith('stu-2', 'Letter')
    print.mockRestore()
  })

  it('prints letters only for the selected students', async () => {
    const user = userEvent.setup()
    let count = 0
    const print = vi.spyOn(window, 'print').mockImplementation(() => { count = screen.queryAllByTestId('reminder-letter').length })
    renderPage()
    await user.click(await screen.findByRole('checkbox', { name: 'Select Diya Singh' }))
    await user.click(screen.getByRole('button', { name: 'Print reminder letters (1)' }))
    await waitFor(() => expect(print).toHaveBeenCalled())
    expect(count).toBe(1)
    print.mockRestore()
  })
})
