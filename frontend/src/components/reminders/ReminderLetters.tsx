import { createPortal } from 'react-dom'
import { formatDate } from '@/lib/utils'
import { reminderLettersCss, schoolPhoneOf, type ReminderSchool } from '@/lib/reminders'

export interface ReminderLetter {
  studentId: string
  admissionNo: number
  studentName: string
  className: string
  fatherName?: string | null
  school: ReminderSchool | null | undefined
  /** The filled message template (the same text as the WhatsApp reminder). */
  message: string
}

/** One printable letter: school letterhead, date, addressee, subject, the reminder text and a signature line. */
export function ReminderLetterDocument({ letter, asOf }: { letter: ReminderLetter; asOf: string }) {
  const { school } = letter
  const phone = schoolPhoneOf(school)
  const place = [school?.address, school?.location].filter(Boolean).join(', ')
  return (
    <article className="reminder-letter mx-auto max-w-[180mm] bg-white p-2 font-sans text-[11pt] leading-relaxed text-black" data-testid="reminder-letter">
      <header className="border-b-2 border-black pb-2 text-center">
        <h1 className="text-[16pt] font-bold uppercase tracking-wide">{school?.name ?? ''}</h1>
        {place && <p className="text-[10pt]">{place}</p>}
        {(phone || school?.email) && (
          <p className="text-[10pt]">{[phone && `Ph: ${phone}`, school?.email].filter(Boolean).join(' · ')}</p>
        )}
      </header>
      <div className="mt-3 flex justify-between text-[10pt]">
        <span>Adm. No. {letter.admissionNo}</span>
        <span>Date: {formatDate(asOf)}</span>
      </div>
      <p className="mt-3">
        To,<br />
        {letter.fatherName ? <>Shri {letter.fatherName}<br /></> : null}
        Parent / Guardian of {letter.studentName}<br />
        Class {letter.className}
      </p>
      <p className="mt-3 font-semibold">Subject: Fee reminder / फीस अनुस्मारक</p>
      <div className="mt-3 whitespace-pre-line">{letter.message}</div>
      <p className="mt-10 text-right">
        ____________________<br />
        Principal / प्रधानाचार्य
      </p>
    </article>
  )
}

/**
 * The letters to print, rendered straight into <body> next to the app: the print CSS hides everything else, so each
 * letter prints on its own page with no app chrome. Hidden on screen.
 */
export function ReminderLetters({ letters, asOf, paper }: { letters: ReminderLetter[]; asOf: string; paper: 'A4' | 'A5' }) {
  return createPortal(
    <div className="reminder-print-root" data-testid="reminder-print-root">
      <style>{reminderLettersCss(paper)}</style>
      {letters.map((letter) => <ReminderLetterDocument key={letter.studentId} letter={letter} asOf={asOf} />)}
    </div>,
    document.body,
  )
}
