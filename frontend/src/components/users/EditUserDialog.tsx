import { useState } from 'react'
import { usersApi } from '@/api'
import { Modal } from '@/components/common/Modal'
import { getErrorMessage } from '@/lib/errors'
import { ALL_ROLES } from '@/lib/userPermissions'
import type { AppUser, Role, School } from '@/types'

interface FieldErrors {
  role?: string
  schoolId?: string
  general?: string
}

/** Splits a ValidationProblem into the role / schoolId fields; everything else becomes the general message. */
function toFieldErrors(err: unknown): FieldErrors {
  const validation = (err as { validation?: unknown })?.validation
  if (!validation || typeof validation !== 'object') return { general: getErrorMessage(err, 'Could not update the user.') }

  const result: FieldErrors = {}
  const general: string[] = []
  for (const [key, value] of Object.entries(validation as Record<string, unknown>)) {
    const messages = (Array.isArray(value) ? value : [value]).map(String).filter((m) => m.trim())
    if (!messages.length) continue
    const field = key.toLowerCase()
    if (field === 'role') result.role = messages.join(' ')
    else if (field === 'schoolid') result.schoolId = messages.join(' ')
    else general.push(...messages)
  }
  if (general.length) result.general = general.join(' ')
  if (!result.role && !result.schoolId && !result.general) result.general = getErrorMessage(err, 'Could not update the user.')
  return result
}

/**
 * Edits a user. With `canChangeRole` (SuperAdmin) role, school and remarks are editable;
 * otherwise (Admin editing own-school Staff) only remarks are, and role/school are sent unchanged.
 */
export function EditUserDialog({
  user,
  canChangeRole,
  schools,
  onClose,
  onSaved,
}: {
  user: AppUser
  canChangeRole: boolean
  schools: School[]
  onClose: () => void
  onSaved: (updated: AppUser | undefined) => void
}) {
  const [role, setRole] = useState<Role>(user.role)
  const [schoolId, setSchoolId] = useState(user.schoolId ?? '')
  const [remarks, setRemarks] = useState(user.remarks ?? '')
  const [errors, setErrors] = useState<FieldErrors>({})
  const [saving, setSaving] = useState(false)

  const needsSchool = canChangeRole && role !== 'SuperAdmin'

  const onSubmit = async (event: React.FormEvent) => {
    event.preventDefault()
    if (needsSchool && !schoolId) {
      setErrors({ schoolId: 'Select a school for Admin and Staff users.' })
      return
    }
    const input = canChangeRole
      ? { role, schoolId: role === 'SuperAdmin' ? null : schoolId, remarks: remarks.trim() || null }
      : { role: user.role, schoolId: user.schoolId, remarks: remarks.trim() || null }

    setSaving(true)
    setErrors({})
    try {
      const updated = await usersApi.update(user.id, input)
      onSaved(updated)
    } catch (err) {
      setErrors(toFieldErrors(err))
    } finally {
      setSaving(false)
    }
  }

  return (
    <Modal title={`Edit ${user.username}`} onClose={onClose}>
      <form className="space-y-4" onSubmit={onSubmit} noValidate>
        {errors.general && <div role="alert" className="rounded bg-ledger-rust/10 px-3 py-2 text-sm text-ledger-rust">{errors.general}</div>}

        {canChangeRole ? (
          <>
            <div>
              <label htmlFor="eu-role" className="field-label">Role</label>
              <select
                id="eu-role"
                className="field-input"
                value={role}
                aria-invalid={errors.role ? true : undefined}
                onChange={(e) => setRole(e.target.value as Role)}
              >
                {ALL_ROLES.map((r) => <option key={r} value={r}>{r}</option>)}
              </select>
              {errors.role && <p className="text-xs mt-1 text-ledger-rust">{errors.role}</p>}
            </div>
            {needsSchool && (
              <div>
                <label htmlFor="eu-school" className="field-label">School</label>
                <select
                  id="eu-school"
                  className="field-input"
                  required
                  value={schoolId}
                  aria-invalid={errors.schoolId ? true : undefined}
                  onChange={(e) => setSchoolId(e.target.value)}
                >
                  <option value="">Select school</option>
                  {schools.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
                </select>
                {errors.schoolId && <p className="text-xs mt-1 text-ledger-rust">{errors.schoolId}</p>}
              </div>
            )}
            <p className="text-xs text-ledger-muted">Changing the role or school signs the user out of their existing sessions.</p>
          </>
        ) : (
          <div>
            <span className="field-label">Role</span>
            <p className="text-sm text-ledger-ink" data-testid="eu-role-readonly">{user.role}</p>
          </div>
        )}

        <div>
          <label htmlFor="eu-remarks" className="field-label">Remarks</label>
          <input id="eu-remarks" className="field-input" value={remarks} onChange={(e) => setRemarks(e.target.value)} placeholder="Optional note" />
        </div>

        <div className="flex justify-end gap-3">
          <button type="button" className="btn-secondary" onClick={onClose}>Cancel</button>
          <button type="submit" className="btn-gold" disabled={saving}>{saving ? 'Saving…' : 'Save changes'}</button>
        </div>
      </form>
    </Modal>
  )
}
