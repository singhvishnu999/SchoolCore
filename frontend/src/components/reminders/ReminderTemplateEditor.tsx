import { useState } from 'react'
import { Modal } from '@/components/common/Modal'
import {
  DEFAULT_REMINDER_TEMPLATE,
  MAX_TEMPLATE_LENGTH,
  REMINDER_PLACEHOLDERS,
  fillReminderTemplate,
  getReminderTemplate,
  setReminderTemplate,
  unknownPlaceholders,
  type ReminderValues,
} from '@/lib/reminders'

/** Admin/SuperAdmin: edit one school's reminder message (kept in this browser, per school). */
export function ReminderTemplateEditor({
  schools,
  initialSchoolId,
  sample,
  onClose,
  onSaved,
}: {
  schools: { id: string; name: string }[]
  initialSchoolId: string
  /** Placeholder values for the live preview (the first defaulter, or a made-up student). */
  sample: (schoolId: string) => ReminderValues
  onClose: () => void
  onSaved: () => void
}) {
  const [schoolId, setSchoolId] = useState(initialSchoolId)
  const [text, setText] = useState(() => getReminderTemplate(initialSchoolId))
  const unknown = unknownPlaceholders(text)

  const chooseSchool = (id: string) => {
    setSchoolId(id)
    setText(getReminderTemplate(id))
  }

  const save = () => {
    setReminderTemplate(schoolId, text)
    onSaved()
    onClose()
  }

  return (
    <Modal title="Reminder message" onClose={onClose}>
      <div className="space-y-3 text-sm">
        {schools.length > 1 && (
          <label className="block">
            <span className="field-label">School</span>
            <select className="field-input" value={schoolId} onChange={(e) => chooseSchool(e.target.value)}>
              {schools.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
            </select>
          </label>
        )}
        <label className="block">
          <span className="field-label">Message (Hindi + English)</span>
          <textarea
            className="field-input min-h-[220px] font-mono text-xs"
            value={text}
            maxLength={MAX_TEMPLATE_LENGTH}
            onChange={(e) => setText(e.target.value)}
            aria-describedby="reminder-placeholders"
          />
        </label>
        <p id="reminder-placeholders" className="text-xs text-ledger-muted">
          Placeholders: {REMINDER_PLACEHOLDERS.map((p) => `{${p}}`).join(' ')}
        </p>
        {unknown.length > 0 && (
          <p role="alert" className="text-xs text-ledger-rust">Unknown placeholder: {unknown.map((p) => `{${p}}`).join(', ')}</p>
        )}
        <details>
          <summary className="cursor-pointer text-xs font-semibold text-ledger-goldDark">Preview</summary>
          <pre className="mt-2 max-h-48 overflow-auto whitespace-pre-wrap rounded border border-ledger-line bg-ledger-paper p-2 text-xs" data-testid="reminder-preview">
            {fillReminderTemplate(text, sample(schoolId))}
          </pre>
        </details>
        <p className="text-xs text-ledger-muted">Saved on this computer only (per school).</p>
        <div className="flex flex-wrap justify-end gap-2">
          <button type="button" className="btn-secondary" onClick={() => setText(DEFAULT_REMINDER_TEMPLATE)}>Reset to default</button>
          <button type="button" className="btn-secondary" onClick={onClose}>Cancel</button>
          <button type="button" className="btn-gold" onClick={save} disabled={!text.trim()}>Save</button>
        </div>
      </div>
    </Modal>
  )
}
