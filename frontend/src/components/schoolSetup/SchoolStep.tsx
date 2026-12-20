import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { schoolsApi } from '@/api'
import { defaultAcademicYear, defaultReceiptPrefix, fieldErrorsFrom, isValidAcademicYear } from '@/lib/schoolSetup'
import type { School } from '@/types'
import { FieldError, StepActions, StepError, StepHeader } from './fields'

const schema = z.object({
  name: z.string().trim().min(2, 'School name must be at least 2 characters.').max(200, 'School name is too long.'),
  address: z.string().trim().optional(),
  principalName: z.string().trim().optional(),
  principalPhone: z.string().trim().max(20, 'Phone number is too long.').optional(),
  email: z.union([z.literal(''), z.string().trim().email('Enter a valid email address.')]).optional(),
  academicYearStartMonth: z.coerce.number().int().min(1, 'Choose a month.').max(12, 'Choose a month.'),
  currentAcademicYear: z.string().trim().refine(isValidAcademicYear, 'Use two consecutive years, e.g. 2026-27.'),
  receiptPrefix: z
    .string()
    .trim()
    .transform((value) => value.toUpperCase())
    .refine((value) => value === '' || /^[A-Z0-9]{2,6}$/.test(value), 'Receipt prefix must be 2 to 6 letters (A-Z) or digits.'),
  status: z.enum(['Active', 'Suspended']),
})

type FormValues = z.input<typeof schema>
type Values = z.output<typeof schema>
type FieldName = keyof FormValues
const FIELDS: readonly FieldName[] = ['name', 'address', 'principalName', 'principalPhone', 'email', 'academicYearStartMonth', 'currentAcademicYear', 'receiptPrefix', 'status']

const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December']

/** Maps a server message without a field key (e.g. a 409 { message }) to its field. */
function guessField(message: string): FieldName | undefined {
  if (/receipt prefix/i.test(message)) return 'receiptPrefix'
  if (/academic year/i.test(message)) return 'currentAcademicYear'
  if (/status/i.test(message)) return 'status'
  return undefined
}

/**
 * Step 1: creates the school (POST /schools) or, when resuming, edits it (PUT /schools/{id}; fields the wizard does
 * not show, such as the director, are sent back unchanged).
 */
export function SchoolStep({
  school,
  allSchools,
  onSaved,
}: {
  school?: School
  allSchools: School[]
  onSaved: (saved: School, created: boolean) => Promise<void> | void
}) {
  const [generalError, setGeneralError] = useState<string | null>(null)
  const startMonth = school?.academicYearStartMonth ?? 4
  const {
    register,
    handleSubmit,
    watch,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<FormValues, unknown, Values>({
    resolver: zodResolver(schema),
    defaultValues: {
      name: school?.name ?? '',
      address: school?.address ?? '',
      principalName: school?.principalName ?? '',
      principalPhone: school?.principalPhone ?? '',
      email: school?.email ?? '',
      academicYearStartMonth: startMonth,
      currentAcademicYear: school?.currentAcademicYear ?? defaultAcademicYear(startMonth),
      receiptPrefix: school?.receiptPrefix ?? '',
      // The API stores the status as free text; this form only offers Active / Suspended.
      status: school?.status === 'Suspended' ? 'Suspended' : 'Active',
    },
  })

  const name = watch('name') ?? ''
  const receiptPrefix = (watch('receiptPrefix') ?? '').trim().toUpperCase()
  const otherSchools = allSchools.filter((s) => s.id !== school?.id)
  const defaultPrefix = defaultReceiptPrefix(name, otherSchools.map((s) => s.receiptPrefix).filter(Boolean))

  const onSubmit = async (values: Values) => {
    setGeneralError(null)
    if (otherSchools.some((s) => s.name.trim().toLowerCase() === values.name.toLowerCase())) {
      setError('name', { type: 'duplicate', message: 'A school with this name already exists.' })
      return
    }

    const input = {
      name: values.name,
      address: values.address || undefined,
      directorName: school?.directorName || undefined,
      directorPhone: school?.directorPhone || undefined,
      principalName: values.principalName || undefined,
      principalPhone: values.principalPhone || undefined,
      location: school?.location || undefined,
      email: values.email || undefined,
      academicYearStartMonth: values.academicYearStartMonth,
      currentAcademicYear: values.currentAcademicYear,
      status: values.status,
      // Blank on create: the server assigns the default shown below.
      receiptPrefix: values.receiptPrefix || undefined,
    }

    try {
      const saved: School = school ? await schoolsApi.update(school.id, input) : await schoolsApi.create(input)
      await onSaved(saved, !school)
    } catch (err) {
      const { fields, general } = fieldErrorsFrom(err, FIELDS, guessField)
      for (const [field, message] of Object.entries(fields) as [FieldName, string][]) {
        setError(field, { type: 'server', message })
      }
      setGeneralError(general ?? null)
    }
  }

  const describedBy = (field: FieldName) => (errors[field] ? `setup-${field}-error` : undefined)

  return (
    <form className="space-y-5" onSubmit={handleSubmit(onSubmit)} noValidate>
      <StepHeader title={school ? 'School details' : 'New school'}>
        {school ? 'Changes are saved to the existing school.' : 'The school is created when you continue; you can come back and edit it later.'}
      </StepHeader>
      <StepError message={generalError} />

      <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
        <div className="md:col-span-2">
          <label htmlFor="setup-name" className="field-label">School name</label>
          <input id="setup-name" className="field-input" aria-invalid={!!errors.name} aria-describedby={describedBy('name')} placeholder="e.g. Rohtas Public School" {...register('name')} />
          <FieldError id="setup-name-error" message={errors.name?.message} />
        </div>
        <div className="md:col-span-2">
          <label htmlFor="setup-address" className="field-label">Address (optional)</label>
          <input id="setup-address" className="field-input" {...register('address')} />
        </div>
        <div>
          <label htmlFor="setup-principalName" className="field-label">Principal name (optional)</label>
          <input id="setup-principalName" className="field-input" {...register('principalName')} />
        </div>
        <div>
          <label htmlFor="setup-principalPhone" className="field-label">Phone (optional)</label>
          <input id="setup-principalPhone" className="field-input" inputMode="tel" aria-invalid={!!errors.principalPhone} aria-describedby={describedBy('principalPhone')} {...register('principalPhone')} />
          <FieldError id="setup-principalPhone-error" message={errors.principalPhone?.message} />
        </div>
        <div className="md:col-span-2">
          <label htmlFor="setup-email" className="field-label">Email (optional)</label>
          <input id="setup-email" type="email" className="field-input" aria-invalid={!!errors.email} aria-describedby={describedBy('email')} {...register('email')} />
          <FieldError id="setup-email-error" message={errors.email?.message} />
        </div>
        <div>
          <label htmlFor="setup-academicYearStartMonth" className="field-label">Academic year starts in</label>
          <select id="setup-academicYearStartMonth" className="field-input" {...register('academicYearStartMonth')}>
            {MONTHS.map((month, index) => (
              <option key={month} value={index + 1}>{month}</option>
            ))}
          </select>
          <FieldError id="setup-academicYearStartMonth-error" message={errors.academicYearStartMonth?.message} />
        </div>
        <div>
          <label htmlFor="setup-currentAcademicYear" className="field-label">Current academic year</label>
          <input id="setup-currentAcademicYear" className="field-input" aria-invalid={!!errors.currentAcademicYear} aria-describedby={describedBy('currentAcademicYear')} placeholder="e.g. 2026-27" {...register('currentAcademicYear')} />
          <FieldError id="setup-currentAcademicYear-error" message={errors.currentAcademicYear?.message} />
        </div>
        <div>
          <label htmlFor="setup-receiptPrefix" className="field-label">Receipt prefix</label>
          <input
            id="setup-receiptPrefix"
            className="field-input uppercase"
            maxLength={6}
            aria-invalid={!!errors.receiptPrefix}
            aria-describedby={['setup-receiptPrefix-hint', describedBy('receiptPrefix')].filter(Boolean).join(' ')}
            placeholder={school ? undefined : defaultPrefix}
            {...register('receiptPrefix')}
          />
          <p id="setup-receiptPrefix-hint" className="mt-1 text-xs text-ledger-muted">
            {school
              ? `Receipts are numbered ${receiptPrefix || school.receiptPrefix}-00001, -00002, …`
              : receiptPrefix
                ? `Receipts will be numbered ${receiptPrefix}-00001, -00002, …`
                : `Leave blank to use ${defaultPrefix} (receipts ${defaultPrefix}-00001, -00002, …).`}
          </p>
          <FieldError id="setup-receiptPrefix-error" message={errors.receiptPrefix?.message} />
        </div>
        <div>
          <label htmlFor="setup-status" className="field-label">Status</label>
          <select id="setup-status" className="field-input" {...register('status')}>
            <option value="Active">Active</option>
            <option value="Suspended">Suspended</option>
          </select>
          <FieldError id="setup-status-error" message={errors.status?.message} />
        </div>
      </div>

      <StepActions saving={isSubmitting} submitLabel={school ? 'Save & continue' : 'Create school & continue'} />
    </form>
  )
}
