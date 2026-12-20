import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { chargeTypesApi, schoolsApi, studentsApi } from '@/api'
import { RoleGuard } from '@/components/common/Guards'
import { useConfirm } from '@/components/common/ConfirmDialog'
import { LoadingBlock } from '@/components/common/States'
import ValidationSummary from '@/components/common/ValidationSummary'
import { useAuth } from '@/context/AuthContext'
import { getErrorMessage } from '@/lib/errors'
import { todayIST } from '@/lib/utils'
import { isSuperAdmin, useTenantKey } from '@/lib/tenant'

export function ExtraChargesPage() {
  const { user, hasRole } = useAuth()
  // Staff can't use this screen: don't fire any requests for them (the RoleGuard below shows "Restricted").
  const canManage = hasRole('SuperAdmin', 'Admin')
  const tenantKey = useTenantKey()
  const queryClient = useQueryClient()
  const confirm = useConfirm()
  const [studentId, setStudentId] = useState('')
  const [chargeTypeId, setChargeTypeId] = useState('')
  const [amount, setAmount] = useState(0)
  const [description, setDescription] = useState('')
  const [remarks, setRemarks] = useState('')
  const [dueDate, setDueDate] = useState('')
  const [academicYear, setAcademicYear] = useState('')
  const [message, setMessage] = useState<string | null>(null)
  const [editChargeId, setEditChargeId] = useState<string | null>(null)
  const [editAmount, setEditAmount] = useState(0)
  const [editDate, setEditDate] = useState('')
  const [editDescription, setEditDescription] = useState('')
  const [editRemarks, setEditRemarks] = useState('')
  const [errors, setErrors] = useState<string[] | null>(null)

  const { data: students, isLoading: studentsLoading } = useQuery({ queryKey: ['students', 'all', tenantKey], queryFn: () => studentsApi.list(), enabled: canManage })
  const { data: chargeTypes, isLoading: chargeTypesLoading } = useQuery({ queryKey: ['charge-types', tenantKey], queryFn: chargeTypesApi.list, enabled: canManage })
  // Only a SuperAdmin needs the school list (to find the student's school); an Admin uses their own school's year.
  const superAdmin = isSuperAdmin(user)
  const { data: schools, isLoading: schoolsLoading } = useQuery({ queryKey: ['schools', tenantKey], queryFn: schoolsApi.list, enabled: canManage && superAdmin })
  const { data: ledger, isLoading: ledgerLoading } = useQuery({ queryKey: ['student', studentId, 'ledger', tenantKey], queryFn: () => studentsApi.ledger(studentId), enabled: canManage && !!studentId })

  const selectedStudent = students?.find((s: { id: string }) => s.id === studentId)
  const selectedChargeType = chargeTypes?.find((type: { id: string }) => type.id === chargeTypeId)

  useEffect(() => {
    // A charge being edited belongs to the previously selected student: saving it under another student would fail.
    setEditChargeId(null)
    setEditAmount(0)
    setEditDate('')
    setEditDescription('')
    setEditRemarks('')
    setErrors(null)
    if (!studentId) {
      setMessage(null)
      setAcademicYear('')
    }
  }, [studentId])

  const studentAcademicYear = superAdmin
    ? schools?.find((item: any) => item.id === selectedStudent?.schoolId)?.currentAcademicYear
    : user?.currentAcademicYear ?? undefined

  useEffect(() => {
    if (!studentId || !selectedStudent || !studentAcademicYear) return
    setAcademicYear(studentAcademicYear)
  }, [studentId, selectedStudent, studentAcademicYear])

  const addChargeMutation = useMutation({
    mutationFn: () => studentsApi.addCharge(studentId, {
      chargeTypeId,
      chargeTypeName: selectedChargeType?.name ?? chargeTypeId,
      date: todayIST(),
      description: description || undefined,
      remarks: remarks || undefined,
      amount,
      dueDate,
      academicYear,
    }),
    onSuccess: () => {
      setMessage('Extra charge added successfully.')
      setErrors(null)
      setDescription('')
      setRemarks('')
      setAmount(0)
      setDueDate('')
      setAcademicYear(studentAcademicYear ?? '')
      queryClient.invalidateQueries({ queryKey: ['students'] })
      queryClient.invalidateQueries({ queryKey: ['student', studentId] })
      queryClient.invalidateQueries({ queryKey: ['dashboard'] })
    },
    onError: (err: any) => {
      setMessage(null)
      setErrors([getErrorMessage(err, 'Failed to add extra charge.')])
    },
  })

  const updateChargeMutation = useMutation({
    mutationFn: () => studentsApi.updateCharge(studentId, editChargeId!, {
      description: editDescription || undefined,
      remarks: editRemarks || undefined,
      amount: editAmount,
      dueDate: editDate,
    }),
    onSuccess: () => {
      setMessage('Charge updated successfully.')
      setErrors(null)
      setEditChargeId(null)
      setEditAmount(0)
      setEditDate('')
      setEditDescription('')
      setEditRemarks('')
      queryClient.invalidateQueries({ queryKey: ['student', studentId] })
      queryClient.invalidateQueries({ queryKey: ['dashboard'] })
    },
    onError: (err: any) => {
      setMessage(null)
      setErrors([getErrorMessage(err, 'Failed to update charge.')])
    },
  })

  const deleteChargeMutation = useMutation({
    mutationFn: (chargeId: string) => studentsApi.deleteCharge(studentId, chargeId),
    onSuccess: () => {
      setMessage('Charge deleted successfully.')
      queryClient.invalidateQueries({ queryKey: ['student', studentId] })
      queryClient.invalidateQueries({ queryKey: ['dashboard'] })
    },
    onError: (err: unknown) => {
      setMessage(null)
      setErrors([getErrorMessage(err, 'Failed to delete charge.')])
    },
  })

  if (!canManage) return <RoleGuard roles={['SuperAdmin', 'Admin']}>{null}</RoleGuard>
  if (studentsLoading || chargeTypesLoading || ledgerLoading || (superAdmin && schoolsLoading)) return <LoadingBlock />

  return (
    <RoleGuard roles={['SuperAdmin', 'Admin']}>
      <div className="space-y-4">
        <div className="card p-5">
          <p className="font-display text-lg font-semibold text-ledger-ink">Extra Charges</p>
          <p className="text-sm text-ledger-muted mt-1">Add, edit, or remove charges directly on a student ledger.</p>
        </div>

        <div className="card p-5 space-y-4">
          {message && <div className="text-sm text-ledger-moss">{message}</div>}
          {errors && <ValidationSummary errors={errors} />}

          <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
            <div>
              <label className="field-label">Student</label>
              <select className="field-input" value={studentId} onChange={(e) => setStudentId(e.target.value)}>
                <option value="">Select student</option>
                {students?.map((s) => (
                  <option key={s.id} value={s.id}>{s.name} ({s.admissionNo})</option>
                ))}
              </select>
            </div>
            <div>
              <label className="field-label">Charge Type</label>
              <select className="field-input" value={chargeTypeId} onChange={(e) => setChargeTypeId(e.target.value)} disabled={!!editChargeId}>
                <option value="">Select type</option>
                {chargeTypes?.map((type: { id: string; name: string }) => (
                  <option key={type.id} value={type.id}>{type.name}</option>
                ))}
              </select>
            </div>
            <div>
              <label className="field-label">Amount</label>
              <input type="number" className="field-input" value={editChargeId ? editAmount : amount} onChange={(e) => editChargeId ? setEditAmount(Number(e.target.value)) : setAmount(Number(e.target.value))} />
            </div>
            <div>
              <label className="field-label">Due Date</label>
              <input type="date" className="field-input" value={editChargeId ? editDate : dueDate} onChange={(e) => editChargeId ? setEditDate(e.target.value) : setDueDate(e.target.value)} />
            </div>
            <div>
              <label className="field-label">Academic Year</label>
              <input className="field-input" value={academicYear} onChange={(e) => setAcademicYear(e.target.value)} disabled={!!editChargeId} />
            </div>
            <div className="lg:col-span-2">
              <label className="field-label">Description</label>
              <input className="field-input" value={editChargeId ? editDescription : description} onChange={(e) => editChargeId ? setEditDescription(e.target.value) : setDescription(e.target.value)} placeholder="Purpose of charge" />
            </div>
            <div className="lg:col-span-2">
              <label className="field-label">Remarks</label>
              <input className="field-input" value={editChargeId ? editRemarks : remarks} onChange={(e) => editChargeId ? setEditRemarks(e.target.value) : setRemarks(e.target.value)} placeholder="Optional remarks" />
            </div>
          </div>

          <div className="flex flex-wrap gap-3">
            <button
              disabled={!studentId || (editChargeId ? (editAmount <= 0 || !editDate) : (!chargeTypeId || amount <= 0 || !dueDate)) || (editChargeId ? updateChargeMutation.isPending : addChargeMutation.isPending)}
              onClick={() => editChargeId ? updateChargeMutation.mutate() : addChargeMutation.mutate()}
              className="btn-gold"
            >
              {editChargeId ? (updateChargeMutation.isPending ? 'Saving…' : 'Save charge') : (addChargeMutation.isPending ? 'Adding…' : 'Add Extra Charge')}
            </button>
            {editChargeId && (
              <button type="button" className="btn-secondary" onClick={() => {
                setEditChargeId(null)
                setEditAmount(0)
                setEditDate('')
                setEditDescription('')
                setEditRemarks('')
                setErrors(null)
              }}>
                Cancel edit
              </button>
            )}
          </div>
        </div>

        {ledger && (
          <div className="card p-5 overflow-x-auto">
            <p className="font-display text-lg font-semibold text-ledger-ink">Student charges</p>
            <p className="text-sm text-ledger-muted mt-1">Edit or remove existing ledger charges for the selected student.</p>
            <table className="w-full table-ledger mt-4">
              <thead>
                <tr><th>Date</th><th>Type</th><th className="text-right">Amount</th><th>Due</th><th className="text-right">Actions</th></tr>
              </thead>
              <tbody>
                {ledger.charges.map((charge) => (
                  <tr key={charge.id}>
                    <td>{charge.date ?? '—'}</td>
                    <td>
                      <div>{charge.chargeTypeName}</div>
                      <div className="text-xs text-ledger-muted">{charge.description ?? charge.remarks ?? '—'}</div>
                    </td>
                    <td className="text-right font-mono">{charge.amount}</td>
                    <td>{charge.dueDate}</td>
                    <td className="text-right space-x-3">
                      <button type="button" className="text-sm text-ledger-goldDark hover:underline" onClick={() => {
                        setEditChargeId(charge.id)
                        setEditAmount(charge.amount)
                        setEditDate(charge.dueDate)
                        setEditDescription(charge.description ?? '')
                        setEditRemarks(charge.remarks ?? '')
                        setErrors(null)
                      }}>
                        Edit
                      </button>
                      <button type="button" className="text-sm text-ledger-rust hover:underline" onClick={async () => {
                        if (await confirm('Delete this charge from the student ledger? This cannot be undone.')) {
                          deleteChargeMutation.mutate(charge.id)
                        }
                      }}>
                        Delete
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </RoleGuard>
  )
}
