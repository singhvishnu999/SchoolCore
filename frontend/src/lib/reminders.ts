import { formatCurrency, formatDate } from '@/lib/utils'

/**
 * Free fee reminders: a WhatsApp link (wa.me) opened on the user's own phone/computer, a copyable message, or printed
 * letters. No SMS provider, nothing is sent by the server; the server only records that a reminder went out.
 */

/** Placeholders an Admin may use in the message template. */
export const REMINDER_PLACEHOLDERS = [
  'studentName',
  'className',
  'amount',
  'dueDate',
  'schoolName',
  'schoolPhone',
  'fatherName',
] as const
export type ReminderPlaceholder = (typeof REMINDER_PLACEHOLDERS)[number]
export type ReminderValues = Record<ReminderPlaceholder, string>

export const DEFAULT_REMINDER_TEMPLATE = `आदरणीय अभिभावक,
{studentName} ({className}) की {dueDate} तक की बकाया फीस {amount} है। कृपया शीघ्र जमा करने का कष्ट करें। यदि फीस जमा हो चुकी है तो कृपया इस संदेश को अनदेखा करें।
धन्यवाद,
{schoolName}
फोन: {schoolPhone}

Dear Parent,
This is a gentle reminder that the fee due for {studentName} ({className}) as of {dueDate} is {amount}. Kindly pay at the earliest. Please ignore this message if already paid.
Thank you,
{schoolName}
Ph: {schoolPhone}`

/**
 * An Indian mobile number as 10 digits (first digit 6-9), or null. Accepts spaces, dashes, dots, brackets, a +91/91
 * country code or a leading 0. When the field holds several numbers ("98xxx / 97xxx", "98xxx, 97xxx") the first valid
 * mobile number is used.
 */
export function normalizeIndianMobile(raw: string | null | undefined): string | null {
  if (!raw) return null
  for (const part of raw.split(/[,/;|]|\bor\b/i)) {
    // "98765 43210" is one number; "9876543210 9123456789" is two.
    // A part with a foreign country code ("+1 ...") is never split into tokens.
    const tokens = part.trim().startsWith('+') ? [] : part.trim().split(/\s+/)
    for (const candidate of [part, ...tokens]) {
      const mobile = asMobile(candidate)
      if (mobile) return mobile
    }
  }
  return null
}

function asMobile(text: string): string | null {
  // A landline with its STD code ("0612-2345678") would otherwise read as 612... after dropping the 0.
  if (/^0\d{2,4}[\s-]+\d{6,8}$/.test(text.trim())) return null
  let digits = text.replace(/[\s\-().]/g, '')
  if (!/^\+?\d+$/.test(digits)) return null
  digits = digits.replace(/^\+/, '')
  if (digits.length === 12 && digits.startsWith('91')) digits = digits.slice(2)
  else if (digits.length === 11 && digits.startsWith('0')) digits = digits.slice(1)
  return /^[6-9]\d{9}$/.test(digits) ? digits : null
}

/** Rupees in Indian grouping ("₹1,23,456", paise only when present). */
export function formatReminderAmount(amount: number): string {
  return formatCurrency(amount)
}

/**
 * Replaces each known {placeholder} with its value (unknown braces are left alone). A line whose label is left
 * without a value (e.g. "Ph: " when the school has no phone) is dropped rather than printed half-empty.
 */
export function fillReminderTemplate(template: string, values: Partial<ReminderValues>): string {
  const filled = template.replace(/\{(\w+)\}/g, (match, key: string) =>
    (REMINDER_PLACEHOLDERS as readonly string[]).includes(key) ? (values[key as ReminderPlaceholder] ?? '').trim() : match,
  )
  return filled
    .split('\n')
    .filter((line) => !/^\s*(फोन|Ph|Phone|Mobile)\s*[:.-]?\s*$/i.test(line))
    .join('\n')
    .replace(/\n{3,}/g, '\n\n')
    .trim()
}

/** https://wa.me/91XXXXXXXXXX?text=... for a normalised 10-digit mobile number. */
export function buildWhatsAppLink(mobile10: string, message: string): string {
  return `https://wa.me/91${mobile10}?text=${encodeURIComponent(message)}`
}

export interface ReminderSchool {
  id: string
  name: string
  address?: string | null
  location?: string | null
  principalPhone?: string | null
  directorPhone?: string | null
  email?: string | null
}

export interface ReminderStudent {
  name: string
  className: string
  balance: number
  fatherName?: string | null
}

/** The school's contact number shown on reminders (principal's, else director's), as on receipts. */
export function schoolPhoneOf(school: ReminderSchool | null | undefined): string {
  return (school?.principalPhone || school?.directorPhone || '').trim()
}

/** The placeholder values for one student as of `asOf` (yyyy-MM-dd, today in IST). */
export function reminderValues(student: ReminderStudent, school: ReminderSchool | null | undefined, asOf: string): ReminderValues {
  return {
    studentName: student.name,
    className: student.className,
    amount: formatReminderAmount(student.balance),
    dueDate: formatDate(asOf),
    schoolName: school?.name ?? '',
    schoolPhone: schoolPhoneOf(school),
    fatherName: student.fatherName ?? '',
  }
}

// ---------------------------------------------------------------- template storage (per school, this browser)

/**
 * The School record has no settings column (and this change adds no migration), so an Admin's edited template is kept
 * in this browser's localStorage per school. Other computers keep using the default until edited there too.
 */
export const REMINDER_TEMPLATE_KEY_PREFIX = 'schoolcore.reminderTemplate.'
export const MAX_TEMPLATE_LENGTH = 1500

export function getReminderTemplate(schoolId: string | null | undefined): string {
  if (!schoolId) return DEFAULT_REMINDER_TEMPLATE
  try {
    const stored = window.localStorage.getItem(REMINDER_TEMPLATE_KEY_PREFIX + schoolId)
    return stored && stored.trim() ? stored : DEFAULT_REMINDER_TEMPLATE
  } catch {
    return DEFAULT_REMINDER_TEMPLATE
  }
}

export function setReminderTemplate(schoolId: string, template: string): void {
  try {
    if (!template.trim() || template === DEFAULT_REMINDER_TEMPLATE) window.localStorage.removeItem(REMINDER_TEMPLATE_KEY_PREFIX + schoolId)
    else window.localStorage.setItem(REMINDER_TEMPLATE_KEY_PREFIX + schoolId, template.slice(0, MAX_TEMPLATE_LENGTH))
  } catch {
    // Storage disabled (private mode, quota): the template just isn't remembered.
  }
}

/** Placeholders in the template that are not known (likely typos such as {studentname}). */
export function unknownPlaceholders(template: string): string[] {
  const found = Array.from(template.matchAll(/\{(\w+)\}/g), (m) => m[1])
  return Array.from(new Set(found.filter((key) => !(REMINDER_PLACEHOLDERS as readonly string[]).includes(key))))
}

// ---------------------------------------------------------------- printed letters

/** @page and print rules while the letters are on screen: only the letters print, one per page. */
export function reminderLettersCss(paper: 'A4' | 'A5'): string {
  return `@page { size: ${paper} portrait; margin: ${paper === 'A4' ? '18mm' : '12mm'}; }
@media screen { .reminder-print-root { display: none !important; } }
@media print {
  html, body { background: #fff !important; }
  body > *:not(.reminder-print-root) { display: none !important; }
  .reminder-letter { break-after: page; page-break-after: always; break-inside: avoid; }
  .reminder-letter:last-child { break-after: auto; page-break-after: auto; }
}`
}
