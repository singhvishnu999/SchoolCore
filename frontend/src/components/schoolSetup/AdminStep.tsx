import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { usersApi } from '@/api'
import { PASSWORD_RULES_HINT, passwordSchema } from '@/lib/password'
import { fieldErrorsFrom } from '@/lib/schoolSetup'
import type { AppUser } from '@/types'
import { FieldError, StepActions, StepError, StepHeader } from './fields'

const schema = z
  .object({
    username: z.string().trim().min(3, 'Username must be at least 3 characters long.').max(100, 'Username is too long.'),
    password: passwordSchema,
    confirmPassword: z.string(),
  })
  .refine((values) => values.password === values.confirmPassword, { path: ['confirmPassword'], message: 'The passwords do not match.' })

type FormValues = z.infer<typeof schema>
const FIELDS = ['username', 'password'] as const

/** Step 5: the school's first Admin (POST /users with role Admin and this school). */
export function AdminStep({
  schoolId,
  schoolName,
  admins,
  onBack,
  onSkip,
  onSaved,
}: {
  schoolId: string
  schoolName: string
  admins: AppUser[]
  onBack: () => void
  onSkip: () => void
  onSaved: () => Promise<void> | void
}) {
  // With an Admin already there, the form is only shown on request (going back never creates a second one by accident).
  const [showForm, setShowForm] = useState(admins.length === 0)
  const [generalError, setGeneralError] = useState<string | null>(null)
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<FormValues>({ resolver: zodResolver(schema), defaultValues: { username: '', password: '', confirmPassword: '' } })

  const onSubmit = async (values: FormValues) => {
    setGeneralError(null)
    try {
      await usersApi.create({ username: values.username, password: values.password, role: 'Admin', schoolId })
      await onSaved()
    } catch (err) {
      const { fields, general } = fieldErrorsFrom(err, FIELDS, (message) =>
        /username/i.test(message) ? 'username' : /password/i.test(message) ? 'password' : undefined,
      )
      for (const [field, message] of Object.entries(fields) as [(typeof FIELDS)[number], string][]) {
        setError(field, { type: 'server', message })
      }
      setGeneralError(general ?? null)
    }
  }

  const describedBy = (field: keyof FormValues, extra?: string) => [extra, errors[field] ? `setup-${field}-error` : undefined].filter(Boolean).join(' ') || undefined

  return (
    <form className="space-y-5" onSubmit={showForm ? handleSubmit(onSubmit) : (e) => { e.preventDefault(); void onSaved() }} noValidate>
      <StepHeader title="First Admin">
        The Admin runs {schoolName}: students, fees, receipts and its Staff accounts. They only ever see this school.
      </StepHeader>
      <StepError message={generalError} />

      {admins.length ? (
        <div className="rounded border border-ledger-line px-4 py-3 text-sm">
          <p className="font-semibold text-ledger-ink">This school already has {admins.length === 1 ? 'an Admin' : 'Admins'}:</p>
          <ul className="mt-1 list-disc pl-5">
            {admins.map((admin) => (
              <li key={admin.id}>{admin.username}</li>
            ))}
          </ul>
          {!showForm ? (
            <button type="button" className="mt-2 text-sm font-semibold text-ledger-goldDark hover:underline" onClick={() => setShowForm(true)}>
              Add another Admin
            </button>
          ) : null}
        </div>
      ) : null}

      {showForm ? (
        <div className="grid grid-cols-1 gap-4 md:grid-cols-3">
          <div>
            <label htmlFor="setup-username" className="field-label">Admin username</label>
            <input id="setup-username" autoComplete="off" className="field-input" aria-invalid={!!errors.username} aria-describedby={describedBy('username')} {...register('username')} />
            <FieldError id="setup-username-error" message={errors.username?.message} />
          </div>
          <div>
            <label htmlFor="setup-password" className="field-label">Password</label>
            <input id="setup-password" type="password" autoComplete="new-password" className="field-input" aria-invalid={!!errors.password} aria-describedby={describedBy('password', 'setup-password-hint')} {...register('password')} />
            <p id="setup-password-hint" className="mt-1 text-xs text-ledger-muted">{PASSWORD_RULES_HINT}</p>
            <FieldError id="setup-password-error" message={errors.password?.message} />
          </div>
          <div>
            <label htmlFor="setup-confirmPassword" className="field-label">Confirm password</label>
            <input id="setup-confirmPassword" type="password" autoComplete="new-password" className="field-input" aria-invalid={!!errors.confirmPassword} aria-describedby={describedBy('confirmPassword')} {...register('confirmPassword')} />
            <FieldError id="setup-confirmPassword-error" message={errors.confirmPassword?.message} />
          </div>
        </div>
      ) : null}

      <StepActions
        onBack={onBack}
        onSkip={admins.length && !showForm ? undefined : onSkip}
        skipLabel={admins.length ? 'Continue without adding' : 'Skip for now'}
        saving={isSubmitting}
        submitLabel={showForm ? 'Create Admin & continue' : 'Continue'}
      />
    </form>
  )
}
