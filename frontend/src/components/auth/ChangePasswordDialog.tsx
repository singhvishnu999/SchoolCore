import { forwardRef, useState } from 'react'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { auth } from '@/api'
import { Modal } from '@/components/common/Modal'
import { getErrorMessage } from '@/lib/errors'
import { PASSWORD_RULES_HINT, passwordSchema } from '@/lib/password'

const schema = z
  .object({
    currentPassword: z.string().min(1, 'Enter your current password.'),
    newPassword: passwordSchema,
    confirmPassword: z.string().min(1, 'Confirm the new password.'),
  })
  .refine((v) => v.newPassword === v.confirmPassword, { path: ['confirmPassword'], message: 'Passwords do not match.' })
  .refine((v) => !v.currentPassword || v.newPassword !== v.currentPassword, { path: ['newPassword'], message: 'New password must be different from the current password.' })

type FormValues = z.infer<typeof schema>

const SERVER_FIELDS: Record<string, keyof FormValues> = { currentpassword: 'currentPassword', newpassword: 'newPassword' }

export function ChangePasswordDialog({ onClose }: { onClose: () => void }) {
  const [serverError, setServerError] = useState<string | null>(null)
  const [done, setDone] = useState(false)
  const { register, handleSubmit, setError, formState: { errors, isSubmitting } } = useForm<FormValues>({
    resolver: zodResolver(schema),
    defaultValues: { currentPassword: '', newPassword: '', confirmPassword: '' },
  })

  const onSubmit = async (values: FormValues) => {
    setServerError(null)
    try {
      await auth.changePassword(values.currentPassword, values.newPassword)
      setDone(true)
    } catch (err: any) {
      // Field-level validation errors go next to their input; anything else is shown above the form.
      const unmatched: string[] = []
      for (const [key, messages] of Object.entries((err?.validation ?? {}) as Record<string, string[]>)) {
        const field = SERVER_FIELDS[key.toLowerCase()]
        const text = (Array.isArray(messages) ? messages : [String(messages)]).join(' ')
        if (field) setError(field, { type: 'server', message: text })
        else unmatched.push(text)
      }
      if (unmatched.length) setServerError(unmatched.join(' '))
      else if (!err?.validation) setServerError(getErrorMessage(err, 'Could not change the password.'))
    }
  }

  return (
    <Modal title="Change password" onClose={onClose}>
      {done ? (
        <div className="space-y-4">
          <p role="status" className="text-sm text-ledger-moss">Your password has been changed.</p>
          <div className="flex justify-end">
            <button type="button" className="btn-gold" onClick={onClose}>Close</button>
          </div>
        </div>
      ) : (
        <form className="space-y-4" onSubmit={handleSubmit(onSubmit)} noValidate>
          {serverError && <div role="alert" className="rounded bg-ledger-rust/10 px-3 py-2 text-sm text-ledger-rust">{serverError}</div>}
          <PasswordField id="cp-current" label="Current password" autoComplete="current-password" error={errors.currentPassword?.message} {...register('currentPassword')} />
          <PasswordField id="cp-new" label="New password" autoComplete="new-password" error={errors.newPassword?.message} hint={PASSWORD_RULES_HINT} {...register('newPassword')} />
          <PasswordField id="cp-confirm" label="Confirm new password" autoComplete="new-password" error={errors.confirmPassword?.message} {...register('confirmPassword')} />
          <div className="flex justify-end gap-3">
            <button type="button" className="btn-secondary" onClick={onClose}>Cancel</button>
            <button type="submit" className="btn-gold" disabled={isSubmitting}>{isSubmitting ? 'Saving…' : 'Change password'}</button>
          </div>
        </form>
      )}
    </Modal>
  )
}

type PasswordFieldProps = React.InputHTMLAttributes<HTMLInputElement> & { id: string; label: string; error?: string; hint?: string }

export const PasswordField = forwardRef<HTMLInputElement, PasswordFieldProps>(function PasswordField({ id, label, error, hint, ...input }, ref) {
  return (
    <div>
      <label htmlFor={id} className="field-label">{label}</label>
      <input
        id={id}
        ref={ref}
        type="password"
        className="field-input"
        aria-invalid={error ? true : undefined}
        aria-describedby={error ? `${id}-error` : hint ? `${id}-hint` : undefined}
        {...input}
      />
      {error ? (
        <p id={`${id}-error`} className="mt-1 text-xs text-ledger-rust">{error}</p>
      ) : hint ? (
        <p id={`${id}-hint`} className="mt-1 text-xs text-ledger-muted">{hint}</p>
      ) : null}
    </div>
  )
})
