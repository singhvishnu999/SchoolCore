import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/context/AuthContext'
import { studentsApi, feeStructuresApi, schoolsApi } from '@/api'
import { LoadingBlock, EmptyState } from '@/components/common/States'
import { formatCurrency } from '@/lib/utils'

export function FeeStructuresPage() {
  const { user } = useAuth()
  const queryClient = useQueryClient()
  const [classId, setClassId] = useState('')
  const [monthlyTuitionFee, setMonthlyTuitionFee] = useState(0)
  const [notes, setNotes] = useState('')
  const [bulkClassId, setBulkClassId] = useState('')
  const [bulkMonthIndex, setBulkMonthIndex] = useState(1)
  const [bulkAcademicYear, setBulkAcademicYear] = useState('')
  const [bulkResult, setBulkResult] = useState<string | null>(null)
  const [schoolId, setSchoolId] = useState(user?.schoolId ?? '')
  const [editingFeeId, setEditingFeeId] = useState<string | null>(null)
  const [formErrors, setFormErrors] = useState<string[] | null>(null)

  const { data: classes } = useQuery({ queryKey: ['classes'], queryFn: studentsApi.classes })
  const { data: feeStructures, isLoading } = useQuery({ queryKey: ['fee-structures'], queryFn: feeStructuresApi.list })
  const { data: schools } = useQuery({ queryKey: ['schools'], queryFn: schoolsApi.list })
  const selectedSchool = schools?.find((school) => school.id === schoolId)
  const filteredClasses = user?.role === 'SuperAdmin' ? classes?.filter((c) => !schoolId || c.schoolId === schoolId) : classes?.filter((c) => c.schoolId === user?.schoolId)
  const visibleFeeStructures = user?.role === 'SuperAdmin'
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
        schoolId: user?.role === 'Admin' ? undefined : schoolId || undefined,
      })
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['fee-structures'] })
      setClassId('')
      setMonthlyTuitionFee(0)
      setNotes('')
      setFormErrors(null)
    },
    onError: (err: any) => {
      const parse = (e: any) => {
        if (!e) return ['Request failed']
        if (e.response?.data?.errors) {
          const arr: string[] = []
          Object.values(e.response.data.errors).forEach((v: any) => { if (Array.isArray(v)) arr.push(...v.map(String)) })
          return arr
        }
        if (e?.message) return [e.message]
        return ['Request failed']
      }
      setFormErrors(parse(err))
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
    onError: (err: any) => {
      const parse = (e: any) => {
        if (!e) return ['Request failed']
        if (e.response?.data?.errors) {
          const arr: string[] = []
          Object.values(e.response.data.errors).forEach((v: any) => { if (Array.isArray(v)) arr.push(...v.map(String)) })
          return arr
        }
        if (e?.message) return [e.message]
        return ['Request failed']
      }
      setFormErrors(parse(err))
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
    onError: () => {
      setFormErrors(['Failed to delete fee structure.'])
    }
  })

  const bulkMutation = useMutation({
    mutationFn: () => studentsApi.bulkMonthlyTuition({ classId: bulkClassId || undefined, academicYear: bulkAcademicYear, monthIndex: bulkMonthIndex, schoolId: user?.role === 'Admin' ? undefined : schoolId || undefined }),
    onSuccess: (result: any) => {
      setBulkResult(`Created ${result.createdCount} tuition charges. Skipped ${result.skippedAlreadyExists} existing charges, ${result.skippedNoFeeStructure} without fee structure.`)
      // Keys are ['student', id, ...]; ['student', 'fee-status'] matched nothing.
      queryClient.invalidateQueries({ queryKey: ['student'] })
      queryClient.invalidateQueries({ queryKey: ['dashboard'] })
    },
    onError: () => {
      setBulkResult('Failed to apply bulk tuition fees.')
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
            {user?.role === 'SuperAdmin' && (
              <div>
                <label className="field-label">School</label>
                <select className="field-input" value={schoolId} onChange={(e) => handleSchoolChange(e.target.value)}>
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
            {formErrors && <div className="text-sm text-ledger-rust space-y-1">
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
              {user?.role === 'SuperAdmin' && (
                <div>
                  <label className="field-label">School (optional)</label>
                  <select className="field-input" value={schoolId} onChange={(e) => handleSchoolChange(e.target.value)}>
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
                  {user?.role === 'SuperAdmin' ? <th>School</th> : null}
                  <th>Class</th>
                  <th className="text-right">Monthly Fee</th>
                  <th>Notes</th>
                  <th className="text-right">Actions</th>
                </tr>
              </thead>
              <tbody>
                {visibleFeeStructures.map((fee) => (
                  <tr key={fee.id}>
                    {user?.role === 'SuperAdmin' ? <td>{schools?.find((s) => s.id === fee.schoolId)?.name ?? fee.schoolId}</td> : null}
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
                      <button type="button" className="text-sm text-ledger-rust hover:underline" onClick={() => deleteMutation.mutate(fee.id)}>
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
