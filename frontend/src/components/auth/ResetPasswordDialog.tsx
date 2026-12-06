import { useState } from 'react'
import { usersApi } from '@/api'
import { Modal } from '@/components/common/Modal'
import { getErrorMessage } from '@/lib/errors'
import { PASSWORD_RULES_HINT, passwordProblem } from '@/lib/password'
import { PasswordField } from './ChangePasswordDialog'

/** Lets an Admin / SuperAdmin set a new password for another user. */
export function ResetPasswordDialog({ user, onClose, onDone }: { user: { id: string; username: string }; onClose: () => void; onDone: (message: string) => void }) {
  const [password, setPassword] = useState('')
  const [confirmPassword, setConfirmPassword] = useState('')
  const [touched, setTouched] = useState(false)
  const [serverError, setServerError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)

  const ruleError = passwordProblem(password)
  const mismatch = confirmPassword !== password ? 'Passwords do not match.' : null

  const onSubmit = async (event: React.FormEvent) => {
    event.preventDefault()
    setTouched(true)
    if (ruleError || mismatch) return
    setSaving(true)
    setServerError(null)
    try {
      await usersApi.resetPassword(user.id, password)
      onDone(`Password reset for ${user.username}.`)
    } catch (err) {
      setServerError(getErrorMessage(err, 'Could not reset the password.'))
    } finally {
      setSaving(false)
    }
  }

  return (
    <Modal title={`Reset password for ${user.username}`} onClose={onClose}>
      <form className="space-y-4" onSubmit={onSubmit} noValidate>
        {serverError && <div role="alert" className="rounded bg-ledger-rust/10 px-3 py-2 text-sm text-ledger-rust">{serverError}</div>}
        <PasswordField
          id="rp-new"
          label="New password"
          autoComplete="new-password"
          value={password}
          onChange={(e) => setPassword(e.target.value)}
          hint={PASSWORD_RULES_HINT}
          error={touched ? ruleError ?? undefined : undefined}
        />
        <PasswordField
          id="rp-confirm"
          label="Confirm new password"
          autoComplete="new-password"
          value={confirmPassword}
          onChange={(e) => setConfirmPassword(e.target.value)}
          error={touched && !ruleError ? mismatch ?? undefined : undefined}
        />
        <div className="flex justify-end gap-3">
          <button type="button" className="btn-secondary" onClick={onClose}>Cancel</button>
          <button type="submit" className="btn-gold" disabled={saving}>{saving ? 'Saving…' : 'Reset password'}</button>
        </div>
      </form>
    </Modal>
  )
}
