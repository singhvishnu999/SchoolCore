import { afterEach, describe, expect, it } from 'vitest'
import { formatDate } from './utils'
import {
  DEFAULT_REMINDER_TEMPLATE,
  REMINDER_TEMPLATE_KEY_PREFIX,
  buildWhatsAppLink,
  fillReminderTemplate,
  formatReminderAmount,
  getReminderTemplate,
  normalizeIndianMobile,
  reminderLettersCss,
  reminderValues,
  schoolPhoneOf,
  setReminderTemplate,
  unknownPlaceholders,
} from './reminders'

describe('normalizeIndianMobile', () => {
  it.each([
    ['9876543210', '9876543210'],
    ['98765 43210', '9876543210'],
    ['+91 98765-43210', '9876543210'],
    ['+919876543210', '9876543210'],
    ['919876543210', '9876543210'],
    ['09876543210', '9876543210'],
    ['(0) 98765.43210', '9876543210'],
    ['6000000000', '6000000000'],
  ])('%s -> %s', (raw, expected) => {
    expect(normalizeIndianMobile(raw)).toBe(expected)
  })

  it.each([null, undefined, '', '—', '12345', '5876543210', '0612-2345678', '98765432101', 'abc9876543210', '+1 9876543210'])(
    'rejects %s',
    (raw) => {
      expect(normalizeIndianMobile(raw)).toBeNull()
    },
  )

  it('uses the first valid mobile when several numbers are stored', () => {
    expect(normalizeIndianMobile('0612-2345678, 9123456789')).toBe('9123456789')
    expect(normalizeIndianMobile('9876543210 / 9123456789')).toBe('9876543210')
    expect(normalizeIndianMobile('9876543210 9123456789')).toBe('9876543210')
    expect(normalizeIndianMobile('landline or 7012345678')).toBe('7012345678')
  })
})

describe('fillReminderTemplate', () => {
  const school = { id: 's1', name: 'Green Valley Academy', principalPhone: '9431012345', directorPhone: '9000000000' }
  const values = reminderValues({ name: 'Aarav Kumar', className: 'Class 5', balance: 123456, fatherName: 'Raj Kumar' }, school, '2026-12-20')

  it('formats rupees in Indian grouping, with paise only when present', () => {
    expect(formatReminderAmount(123456)).toBe('₹1,23,456')
    expect(formatReminderAmount(1234.5)).toBe('₹1,234.50')
    expect(values.amount).toBe('₹1,23,456')
  })

  it('fills every placeholder of the default template (Hindi and English)', () => {
    const message = fillReminderTemplate(DEFAULT_REMINDER_TEMPLATE, values)
    expect(message).not.toMatch(/\{\w+\}/)
    expect(message).toContain(`Aarav Kumar (Class 5) की ${formatDate('2026-12-20')} तक की बकाया फीस ₹1,23,456 है।`)
    expect(message).toContain(`the fee due for Aarav Kumar (Class 5) as of ${formatDate('2026-12-20')} is ₹1,23,456`)
    expect(message).toContain('Green Valley Academy')
    expect(message).toContain('फोन: 9431012345')
    expect(message).toContain('Ph: 9431012345')
  })

  it('leaves unknown placeholders alone and reports them', () => {
    expect(fillReminderTemplate('Hi {fatherName}, {studentname} owes {amount}', values)).toBe('Hi Raj Kumar, {studentname} owes ₹1,23,456')
    expect(unknownPlaceholders('{studentName} {studentname} {foo} {foo}')).toEqual(['studentname', 'foo'])
  })

  it('drops phone lines when the school has no phone', () => {
    const noPhone = reminderValues({ name: 'A', className: 'B', balance: 10 }, { id: 's', name: 'S' }, '2026-12-20')
    const message = fillReminderTemplate(DEFAULT_REMINDER_TEMPLATE, noPhone)
    expect(message).not.toMatch(/फोन|Ph:/)
    expect(message.endsWith('S')).toBe(true)
  })

  it("uses the principal's phone, else the director's", () => {
    expect(schoolPhoneOf(school)).toBe('9431012345')
    expect(schoolPhoneOf({ ...school, principalPhone: null })).toBe('9000000000')
    expect(schoolPhoneOf(undefined)).toBe('')
  })
})

describe('buildWhatsAppLink', () => {
  it('prefixes 91 and URL-encodes the message (Hindi, ₹, new lines, &)', () => {
    const link = buildWhatsAppLink('9876543210', 'नमस्ते ₹1,000 due\nA & B?')
    expect(link.startsWith('https://wa.me/919876543210?text=')).toBe(true)
    const text = new URL(link).searchParams.get('text')
    expect(text).toBe('नमस्ते ₹1,000 due\nA & B?')
    expect(link).not.toContain(' ')
  })
})

describe('template storage', () => {
  afterEach(() => window.localStorage.clear())

  it('is kept per school and falls back to the default', () => {
    expect(getReminderTemplate('s1')).toBe(DEFAULT_REMINDER_TEMPLATE)
    setReminderTemplate('s1', 'Custom {studentName}')
    expect(getReminderTemplate('s1')).toBe('Custom {studentName}')
    expect(getReminderTemplate('s2')).toBe(DEFAULT_REMINDER_TEMPLATE)
    expect(window.localStorage.getItem(REMINDER_TEMPLATE_KEY_PREFIX + 's1')).toBe('Custom {studentName}')
    expect(getReminderTemplate(null)).toBe(DEFAULT_REMINDER_TEMPLATE)
  })

  it('saving the default or a blank text removes the custom template', () => {
    setReminderTemplate('s1', 'Custom')
    setReminderTemplate('s1', '   ')
    expect(window.localStorage.getItem(REMINDER_TEMPLATE_KEY_PREFIX + 's1')).toBeNull()
    setReminderTemplate('s1', 'Custom')
    setReminderTemplate('s1', DEFAULT_REMINDER_TEMPLATE)
    expect(window.localStorage.getItem(REMINDER_TEMPLATE_KEY_PREFIX + 's1')).toBeNull()
  })
})

describe('reminderLettersCss', () => {
  it('sets the paper size and one letter per page, printing only the letters', () => {
    const css = reminderLettersCss('A5')
    expect(css).toContain('size: A5 portrait')
    expect(css).toContain('body > *:not(.reminder-print-root) { display: none !important; }')
    expect(css).toMatch(/\.reminder-letter \{ break-after: page;/)
    expect(reminderLettersCss('A4')).toContain('size: A4 portrait')
  })
})
