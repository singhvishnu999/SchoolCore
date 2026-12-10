import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/context/AuthContext'
import { studentsApi, feeStructuresApi, schoolsApi } from '@/api'
import { LoadingBlock, EmptyState } from '@/components/common/States'
import { useConfirm } from '@/components/common/ConfirmDialog'
import { formatCurrency } from '@/lib/utils'
import { getErrorMessage } from '@/lib/errors'
import { isSuperAdmin, schoolIdForRequest, useTenantKey } from '@/lib/tenant'

export function FeeStructuresPage() {
  const { user } = useAuth()
  const queryClient = useQueryClient()
  const confirm = useConfirm()
  const [classId, setClassId] = useState('')
  const [monthlyTuitionFee, setMonthlyTuitionFee] = useState(0)
  const [notes, setNotes] = useState('')
  const [bulkClassId, setBulkClassId] = useState('')
  const [bulkMonthIndex, setBulkMonthIndex] = useState(1)
  // Only a SuperAdmin picks a school; an Admin always works on their own school.
  const superAdmin = isSuperAdmin(user)
  const [bulkAcademicYear, setBulkAcademicYear] = useState(superAdmin ? '' : user?.currentAcademicYear ?? '')
  const [bulkResult, setBulkResult] = useState<string | null>(null)
  const [schoolId, setSchoolId] = useState('')
  const [editingFeeId, setEditingFeeId] = useState<string | null>(null)
  const [formErrors, setFormErrors] = useState<string[] | null>(null)

  const tenantKey = useTenantKey()
  const { data: classes } = useQuery({ queryKey: ['classes', tenantKey], queryFn: studentsApi.classes })
  const { data: feeStructures, isLoading } = useQuery({ queryKey: ['fee-structures', tenantKey], queryFn: feeStructuresApi.list })
  const { data: schools } = useQuery({ queryKey: ['schools', tenantKey], queryFn: schoolsApi.list, enabled: superAdmin })
  const selectedSchool = superAdmin ? schools?.find((school) => school.id === schoolId) : undefined
  const filteredClasses = superAdmin ? classes?.filter((c) => !schoolId || c.schoolId === schoolId) : classes?.filter((c) => c.schoolId === user?.schoolId)
  const visibleFeeStructures = superAdmin
    ? schoolId
      ? feeStructures?.filter((f) => f.schoolId === schoolId)
      : feeStructures
    : feeStructures?.filter((f) => f.schoolId === user?.schoolId)

  const handleSchoolChange = (value: string) => {
    setSchoolId(value)
    setClassId('')
    setBulkClassId('')
    setBulkResult(null)
  }

  useEffect(() => {
    if (!selectedSchool) return
    setBulkAcademicYear(selectedSchool.currentAcademicYear)
  }, [selectedSchool])

  const createMutation = useMutation({
    mutationFn: () => {
      const selected = filteredClasses?.find((c) => c.id === classId)
      return feeStructuresApi.create({
        classId,
        className: selected?.name ?? '',
        monthlyTuitionFee,
        notes: notes || undefined,
        schoolId: schoolIdForRequest(user, schoolId),
      })
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['fee-structures'] })
      setClassId('')
      setMonthlyTuitionFee(0)
      setNotes('')
      setFormErrors(null)
    },
    onError: (err: unknown) => {
      setFormErrors([getErrorMessage(err, 'Failed to save fee structure.')])
    }
  })

  const updateMutation = useMutation({
    mutationFn: () => {
      const selected = filteredClasses?.find((c) => c.id === classId)
      return feeStructuresApi.update(editingFeeId!, {
        classId,
        className: selected?.name ?? '',
        monthlyTuitionFee,
        notes: notes || undefined,
      })
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['fee-structures'] })
      setEditingFeeId(null)
      setClassId('')
      setMonthlyTuitionFee(0)
      setNotes('')
      setFormErrors(null)
    },
    onError: (err: unknown) => {
      setFormErrors([getErrorMessage(err, 'Failed to save fee structure.')])
    }
  })

  const deleteMutation = useMutation({
    mutationFn: (feeId: string) => feeStructuresApi.delete(feeId),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['fee-structures'] })
      if (editingFeeId) {
        setEditingFeeId(null)
        setClassId('')
        setMonthlyTuitionFee(0)
        setNotes('')
      }
    },
    onError: (err: unknown) => {
      setFormErrors([getErrorMessage(err, 'Failed to delete fee structure.')])
    }
  })

  const bulkMutation = useMutation({
    mutationFn: () => studentsApi.bulkMonthlyTuition({ classId: bulkClassId || undefined, academicYear: bulkAcademicYear, monthIndex: bulkMonthIndex, schoolId: schoolIdForRequest(user, schoolId) }),
    onSuccess: (result: any) => {
      setBulkResult(`Created ${result.createdCount} tuition charges. Skipped ${result.skippedAlreadyExists} existing charges, ${result.skippedNoFeeStructure} without fee structure.`)
      // Keys are ['student', id, ...]; ['student', 'fee-status'] matched nothing.
      queryClient.invalidateQueries({ queryKey: ['student'] })
      queryClient.invalidateQueries({ queryKey: ['dashboard'] })
    },
    onError: (err: unknown) => {
      setBulkResult(getErrorMessage(err, 'Failed to apply bulk tuition fees.'))
    },
  })

  return (
    <div className="space-y-4">
      <div className="card p-5">
        <p className="font-display text-lg font-semibold text-ledger-ink">Fee Structure</p>
        <p className="text-sm text-ledger-muted mt-1">Define tuition fees by class and apply monthly tuition charges to active students.</p>
      </div>

      <div className="card p-5 grid grid-cols-1 lg:grid-cols-[420px_1fr] gap-6">
        <div className="space-y-6">
          <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); editingFeeId ? updateMutation.mutate() : createMutation.mutate() }}>
            {superAdmin && (
              <div>
                <label className="field-label">School</label>
                <select aria-label="School" className="field-input" value={schoolId} onChange={(e) => handleSchoolChange(e.target.value)}>
                  <option value="">All schools</option>
                  {schools?.map((school) => (
                    <option key={school.id} value={school.id}>{school.name}</option>
                  ))}
                </select>
              </div>
            )}
            <div>
              <label className="field-label">Class</label>
              <select value={classId} onChange={(e) => setClassId(e.target.value)} className="field-input">
                <option value="">Select class</option>
                {filteredClasses?.map((c) => (
                  <option key={c.id} value={c.id}>{c.name}</option>
                ))}
              </select>
            </div>
            <div>
              <label className="field-label">Monthly Tuition Fee</label>
              <input type="number" value={monthlyTuitionFee} onChange={(e) => setMonthlyTuitionFee(Number(e.target.value))} className="field-input" />
            </div>
            <div>
              <label className="field-label">Notes</label>
              <input value={notes} onChange={(e) => setNotes(e.target.value)} className="field-input" placeholder="Optional description" />
            </div>
            {formErrors && <div role="alert" className="text-sm text-ledger-rust space-y-1">
              {formErrors.map((error) => <p key={error}>{error}</p>)}
            </div>}
            <div className="flex flex-wrap gap-3">
              <button type="submit" disabled={!classId || monthlyTuitionFee <= 0 || createMutation.isPending || updateMutation.isPending} className="btn-gold">
                {editingFeeId ? (updateMutation.isPending ? 'Updating…' : 'Update Fee') : (createMutation.isPending ? 'Saving…' : 'Save Fee Structure')}
              </button>
              {editingFeeId && (
                <button type="button" className="btn-secondary" onClick={() => {
                  setEditingFeeId(null)
                  setClassId('')
                  setMonthlyTuitionFee(0)
                  setNotes('')
                  setFormErrors(null)
                }}>
                  Cancel edit
                </button>
              )}
            </div>
          </form>

          <div className="card p-5 border border-dashed border-ledger-line">
            <p className="font-display text-base font-semibold text-ledger-ink">Apply Monthly Tuition</p>
            <p className="text-sm text-ledger-muted mt-2">Generate tuition charges for one month across all active students or a single class.</p>
            <div className="grid grid-cols-1 gap-4 mt-4">
              {superAdmin && (
                <div>
                  <label className="field-label">School (optional)</label>
                  <select aria-label="Bulk school" className="field-input" value={schoolId} onChange={(e) => handleSchoolChange(e.target.value)}>
                    <option value="">All schools</option>
                    {schools?.map((school) => (
                      <option key={school.id} value={school.id}>{school.name}</option>
                    ))}
                  </select>
                </div>
              )}
              <div>
                <label className="field-label">Class (optional)</label>
                <select value={bulkClassId} onChange={(e) => setBulkClassId(e.target.value)} className="field-input">
                  <option value="">All classes</option>
                  {filteredClasses?.map((c) => (
                    <option key={c.id} value={c.id}>{c.name}</option>
                  ))}
                </select>
              </div>
              <div>
                <label className="field-label">Academic Year</label>
                <input value={bulkAcademicYear} onChange={(e) => setBulkAcademicYear(e.target.value)} className="field-input" placeholder="e.g. 2024-25" />
              </div>
              <div>
                <label className="field-label">Month Index</label>
                <input type="number" min={1} max={12} value={bulkMonthIndex} onChange={(e) => setBulkMonthIndex(Number(e.target.value))} className="field-input" />
              </div>
              <button type="button" disabled={bulkMutation.isPending || !bulkAcademicYear || bulkMonthIndex < 1 || bulkMonthIndex > 12} onClick={() => bulkMutation.mutate()} className="btn-primary">
                {bulkMutation.isPending ? 'Applying…' : 'Apply Monthly Tuition'}
              </button>
              {bulkResult && <div className="text-sm text-ledger-muted">{bulkResult}</div>}
            </div>
          </div>
        </div>

        <div className="card overflow-x-auto">
          {isLoading ? (
            <LoadingBlock />
          ) : !visibleFeeStructures?.length ? (
            <EmptyState title="No fee structures" hint="Add a fee structure for each class." />
          ) : (
            <table className="w-full table-ledger">
              <thead>
                <tr>
                  {superAdmin ? <th>School</th> : null}
                  <th>Class</th>
                  <th className="text-right">Monthly Fee</th>
                  <th>Notes</th>
                  <th className="text-right">Actions</th>
                </tr>
              </thead>
              <tbody>
                {visibleFeeStructures.map((fee) => (
                  <tr key={fee.id}>
                    {superAdmin ? <td>{schools?.find((s) => s.id === fee.schoolId)?.name ?? fee.schoolId}</td> : null}
                    <td>{fee.className}</td>
                    <td className="text-right font-mono">{formatCurrency(fee.monthlyTuitionFee)}</td>
                    <td className="text-ledger-muted">{fee.notes ?? '—'}</td>
                    <td className="text-right space-x-3">
                      <button type="button" className="text-sm text-ledger-goldDark hover:underline" onClick={() => {
                        setEditingFeeId(fee.id)
                        setClassId(fee.classId)
                        setMonthlyTuitionFee(fee.monthlyTuitionFee)
                        setNotes(fee.notes ?? '')
                        setFormErrors(null)
                      }}>
                        Edit
                      </button>
                      <button type="button" className="text-sm text-ledger-rust hover:underline" onClick={async () => {
                        // Without a fee structure no tuition is generated for the class: never delete on a stray click.
                        if (await confirm(`Delete the fee structure for ${fee.className}? Tuition charges won't generate for this class until a new one is added.`)) {
                          deleteMutation.mutate(fee.id)
                        }
                      }}>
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
    </div>
  )
}
