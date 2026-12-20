import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useForm, Controller } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { useAuth } from '@/context/AuthContext'
import { chargeRulesApi, chargeTypesApi, studentsApi, schoolsApi } from '@/api'
import { RoleGuard } from '@/components/common/Guards'
import { LoadingBlock } from '@/components/common/States'
import { useConfirm } from '@/components/common/ConfirmDialog'
import { formatCurrency } from '@/lib/utils'
import { getErrorMessage } from '@/lib/errors'
import { isSuperAdmin, schoolIdForRequest, useTenantKey } from '@/lib/tenant'

const schema = z.object({
  classId: z.string(),
  chargeTypeId: z.string().min(1, 'Select a charge type.'),
  monthIndex: z.coerce.number().int('Enter a month from 1 to 12.').min(1, 'Enter a month from 1 to 12.').max(12, 'Enter a month from 1 to 12.'),
  amount: z.coerce.number().gt(0, 'Enter an amount greater than zero.'),
  mandatory: z.boolean().default(true),
  remarks: z.string().optional(),
})
type FormValues = z.infer<typeof schema>

function ChargeRulesContent() {
  const { user } = useAuth()
  const queryClient = useQueryClient()
  const [showForm, setShowForm] = useState(false)
  const [editingRuleId, setEditingRuleId] = useState<string | null>(null)
  // Only a SuperAdmin picks a school; an Admin's rules always belong to their own school.
  const superAdmin = isSuperAdmin(user)
  const [schoolId, setSchoolId] = useState('')
  const [academicYear, setAcademicYear] = useState(superAdmin ? '' : user?.currentAcademicYear ?? '')
  const tenantKey = useTenantKey()

  const { data: rules, isLoading } = useQuery({ queryKey: ['charge-rules', tenantKey], queryFn: chargeRulesApi.list })
  const { data: classes } = useQuery({ queryKey: ['classes', tenantKey], queryFn: studentsApi.classes })
  const { data: chargeTypes } = useQuery({ queryKey: ['charge-types', tenantKey], queryFn: chargeTypesApi.list })
  const { data: schools } = useQuery({ queryKey: ['schools', tenantKey], queryFn: schoolsApi.list, enabled: superAdmin })
  const selectedSchool = superAdmin ? schools?.find((school) => school.id === schoolId) : undefined
  const defaultAcademicYear = superAdmin ? selectedSchool?.currentAcademicYear : user?.currentAcademicYear ?? undefined
  const [chargeTypeName, setChargeTypeName] = useState('')
  const [isRecurringMonthly, setIsRecurringMonthly] = useState(true)
  const [chargeTypeMessage, setChargeTypeMessage] = useState<string | null>(null)
  const filteredClasses = superAdmin
    ? classes?.filter((c) => !schoolId || c.schoolId === schoolId)
    : classes?.filter((c) => c.schoolId === user?.schoolId)

  const confirm = useConfirm()
  const { register, handleSubmit, control, watch, reset, setValue, formState: { isSubmitting, errors } } = useForm<FormValues>({
    resolver: zodResolver(schema),
    defaultValues: { classId: '', chargeTypeId: '', monthIndex: 1, amount: 0, mandatory: true, remarks: '' },
  })

  useEffect(() => {
    if (!selectedSchool) return
    setAcademicYear(selectedSchool.currentAcademicYear)
  }, [selectedSchool])

  const mutation = useMutation({
    mutationFn: (values: FormValues) => {
      const cls = classes?.find((c) => c.id === values.classId)
      const type = chargeTypes?.find((t) => t.id === values.chargeTypeId)
      // SuperAdmin with "Inferred from class": the year is that of the class's school (the API requires one).
      const classSchoolYear = superAdmin ? schools?.find((school) => school.id === cls?.schoolId)?.currentAcademicYear : undefined
      const payload = {
        schoolId: schoolIdForRequest(user, schoolId),
        classId: values.classId || null,
        className: cls?.name ?? 'All',
        chargeTypeId: values.chargeTypeId,
        chargeTypeName: type!.name,
        monthIndex: values.monthIndex,
        amount: values.amount,
        mandatory: values.mandatory,
        remarks: values.remarks,
        academicYear: academicYear || defaultAcademicYear || classSchoolYear || '',
      }
      return editingRuleId ? chargeRulesApi.update(editingRuleId, payload) : chargeRulesApi.create(payload)
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['charge-rules'] })
      reset()
      setEditingRuleId(null)
      setShowForm(false)
      setRuleError(null)
    },
    onError: (err: unknown) => {
      setRuleError(getErrorMessage(err, 'Failed to save charge rule.'))
    },
  })
  const [ruleError, setRuleError] = useState<string | null>(null)

  const createChargeTypeMutation = useMutation({
    mutationFn: (input: { name: string; isRecurringMonthly: boolean }) => chargeTypesApi.create(input),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['charge-types'] })
      queryClient.invalidateQueries({ queryKey: ['charge-rules'] })
      setChargeTypeName('')
      setIsRecurringMonthly(true)
      setChargeTypeMessage('Charge type added successfully.')
    },
    onError: (err: unknown) => {
      setChargeTypeMessage(getErrorMessage(err, 'Failed to add charge type. It may already exist.'))
    },
  })

  const deleteChargeTypeMutation = useMutation({
    mutationFn: (id: string) => chargeTypesApi.delete(id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['charge-types'] })
      queryClient.invalidateQueries({ queryKey: ['charge-rules'] })
      setChargeTypeMessage('Charge type deleted successfully.')
    },
    onError: (err: unknown) => {
      // 409 when the charge type is still used by rules or charges.
      setChargeTypeMessage(getErrorMessage(err, 'Failed to delete charge type.'))
    },
  })

  const [rulesListError, setRulesListError] = useState<string | null>(null)
  const deleteMutation = useMutation({
    mutationFn: (id: string) => chargeRulesApi.delete(id),
    onMutate: () => setRulesListError(null),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['charge-rules'] })
    },
    onError: (err: unknown) => setRulesListError(getErrorMessage(err, 'Failed to delete charge rule.')),
  })

  const handleCreateChargeType = () => {
    const name = chargeTypeName.trim()
    if (!name) {
      setChargeTypeMessage('Charge type name is required.')
      return
    }

    if (chargeTypes?.some((type) => type.name.trim().toLowerCase() === name.toLowerCase())) {
      setChargeTypeMessage('A charge type with this name already exists.')
      return
    }

    setChargeTypeMessage(null)
    createChargeTypeMutation.mutate({ name, isRecurringMonthly })
  }

  return (
    <div className="space-y-4">
      <div className="flex justify-between items-center">
        <p className="text-sm text-ledger-muted">Class-wide charges that expand into every active student's ledger on the 1st of the trigger month.</p>
        <button onClick={() => {
          setEditingRuleId(null)
          reset()
          setShowForm((v) => !v)
        }} className="btn-primary">
          {showForm ? 'Cancel' : (editingRuleId ? 'Edit Charge Rule' : '+ New Charge Rule')}
        </button>
      </div>

      {showForm && (
        <form onSubmit={handleSubmit((v) => mutation.mutate(v))} className="card p-5 grid grid-cols-2 gap-4">
          <div>
            <label className="field-label">Class</label>
            <Controller
              control={control}
              name="classId"
              render={({ field }) => (
                <select {...field} className="field-input">
                  <option value="">All classes</option>
                  {filteredClasses?.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
                </select>
              )}
            />
          </div>
          {superAdmin && (
            <div>
              <label className="field-label">School</label>
              <select aria-label="School" className="field-input" value={schoolId} onChange={(e) => {
                setSchoolId(e.target.value)
                reset({ ...watch(), classId: '' })
              }}>
                <option value="">Inferred from class</option>
                {schools?.map((school) => (
                  <option key={school.id} value={school.id}>{school.name}</option>
                ))}
              </select>
            </div>
          )}
          <div>
            <label className="field-label">Charge Type</label>
            <Controller
              control={control}
              name="chargeTypeId"
              render={({ field }) => (
                <select {...field} className="field-input">
                  <option value="">Select…</option>
                  {chargeTypes?.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}
                </select>
              )}
            />
            {errors.chargeTypeId && <p className="text-xs text-ledger-rust mt-1">{errors.chargeTypeId.message}</p>}
          </div>
          <div>
            <label className="field-label">Trigger Month (1–12, from academic year start)</label>
            <input type="number" min={1} max={12} className="field-input" {...register('monthIndex')} />
            {errors.monthIndex && <p className="text-xs text-ledger-rust mt-1">{errors.monthIndex.message}</p>}
          </div>
          <div>
            <label className="field-label">Amount</label>
            <input type="number" step="0.01" className="field-input" {...register('amount')} />
            {errors.amount && <p className="text-xs text-ledger-rust mt-1">{errors.amount.message}</p>}
          </div>
          <div className="col-span-2">
            <label className="field-label">Remarks</label>
            <input className="field-input" {...register('remarks')} placeholder="e.g. Half-yearly exam" />
          </div>
          <div className="col-span-2 flex items-center gap-2">
            <input type="checkbox" id="mandatory" {...register('mandatory')} className="rounded border-ledger-line" />
            <label htmlFor="mandatory" className="text-sm">Mandatory for all matching students</label>
          </div>
          <div className="col-span-2">
            {ruleError && <p className="mb-2 text-sm text-ledger-rust">{ruleError}</p>}
            <button type="submit" disabled={isSubmitting || mutation.isPending || (superAdmin && !watch('classId') && !schoolId)} className="btn-gold">Save Rule</button>
          </div>
        </form>
      )}

      <div className="card p-5 grid grid-cols-1 lg:grid-cols-[360px_1fr] gap-6">
        <div className="space-y-4">
          <div>
            <p className="font-display text-lg font-semibold text-ledger-ink">Charge Types</p>
            {/* Charge types are shared by all schools, so only a SuperAdmin may add or remove them (the API enforces this). */}
            <p className="text-sm text-ledger-muted mt-1">
              {user?.role === 'SuperAdmin'
                ? 'Add or remove charge types used by charge rules and student charges.'
                : 'Charge types are shared by all schools and managed by the SuperAdmin.'}
            </p>
          </div>
          {user?.role === 'SuperAdmin' && (
            <>
              <div>
                <label className="field-label">Name</label>
                <input value={chargeTypeName} onChange={(e) => setChargeTypeName(e.target.value)} className="field-input" placeholder="e.g. Tuition" />
              </div>
              <div className="flex items-center gap-2">
                <input id="recurring" type="checkbox" checked={isRecurringMonthly} onChange={(e) => setIsRecurringMonthly(e.target.checked)} className="h-4 w-4 rounded border-ledger-line text-ledger-gold focus:ring-ledger-gold" />
                <label htmlFor="recurring" className="text-sm text-ledger-ink">Recurring monthly</label>
              </div>
              <div className="flex items-center gap-3">
                <button type="button" className="btn-gold" disabled={createChargeTypeMutation.isPending} onClick={handleCreateChargeType}>
                  {createChargeTypeMutation.isPending ? 'Saving…' : 'Add Charge Type'}
                </button>
              </div>
            </>
          )}
          {chargeTypeMessage ? <p className="text-sm text-ledger-muted">{chargeTypeMessage}</p> : null}
        </div>

        <div className="card overflow-x-auto">
          {chargeTypes ? (
            chargeTypes.length ? (
              <table className="w-full table-ledger">
                <thead>
                  <tr>
                    <th>Name</th>
                    <th>Recurring</th>
                    <th></th>
                  </tr>
                </thead>
                <tbody>
                  {chargeTypes.map((type) => (
                    <tr key={type.id}>
                      <td>{type.name}</td>
                      <td>{type.isRecurringMonthly ? 'Yes' : 'No'}</td>
                      <td className="text-right">
                        {superAdmin && (
                          <button
                            type="button"
                            className="text-sm font-semibold text-ledger-rust hover:underline"
                            onClick={async () => {
                              const ok = await confirm('Delete this charge type? This cannot be undone.')
                              if (ok) {
                                deleteChargeTypeMutation.mutate(type.id)
                              }
                            }}
                          >
                            Delete
                          </button>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            ) : (
              <p className="text-sm text-ledger-muted">No charge types found.</p>
            )
          ) : (
            <LoadingBlock />
          )}
        </div>
      </div>

      <div className="card overflow-x-auto">
        {rulesListError && <p role="alert" className="px-4 pt-3 text-sm text-ledger-rust">{rulesListError}</p>}
        {isLoading ? (
          <LoadingBlock />
        ) : (
          <table className="w-full table-ledger">
            <thead>
              <tr>
                <th>Class</th>
                <th>Charge Type</th>
                <th>Month</th>
                <th className="text-right">Amount</th>
                <th>Remarks</th>
                <th className="text-right">Actions</th>
              </tr>
            </thead>
            <tbody>
              {rules?.map((r) => (
                <tr key={r.id}>
                  <td>{r.className}</td>
                  <td>{r.chargeTypeName}</td>
                  <td>{r.monthIndex}</td>
                  <td className="text-right font-mono">{formatCurrency(r.amount)}</td>
                  <td className="text-ledger-muted">{r.remarks ?? '—'}</td>
                  <td className="text-right space-x-3">
                    <button type="button" className="text-sm text-ledger-goldDark hover:underline" onClick={() => {
                      setEditingRuleId(r.id)
                      setShowForm(true)
                      if (superAdmin) setSchoolId(r.schoolId)
                      setValue('classId', r.classId ?? '')
                      setValue('chargeTypeId', r.chargeTypeId)
                      setValue('monthIndex', r.monthIndex)
                      setValue('amount', r.amount)
                      setValue('mandatory', r.mandatory)
                      setValue('remarks', r.remarks ?? '')
                      setAcademicYear(r.academicYear)
                    }}>
                      Edit
                    </button>
                    <button
                      type="button"
                      className="text-sm text-ledger-rust hover:underline"
                      onClick={async () => {
                        const ok = await confirm('Delete this charge rule? This cannot be undone.')
                        if (ok) {
                          deleteMutation.mutate(r.id)
                        }
                      }}
                    >
                      Delete
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </div>
  )
}

export function ChargeRulesPage() {
  return (
    <RoleGuard roles={['SuperAdmin', 'Admin']}>
      <ChargeRulesContent />
    </RoleGuard>
  )
}
