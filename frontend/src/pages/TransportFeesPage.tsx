import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/context/AuthContext'
import { transportFeesApi, schoolsApi } from '@/api'
import { LoadingBlock, EmptyState } from '@/components/common/States'
import { formatCurrency } from '@/lib/utils'
import { getErrorMessage } from '@/lib/errors'
import { isSuperAdmin, schoolIdForRequest, useTenantKey } from '@/lib/tenant'

export function TransportFeesPage() {
  const { user } = useAuth()
  const queryClient = useQueryClient()
  const [area, setArea] = useState('')
  const [monthlyFee, setMonthlyFee] = useState(0)
  const [notes, setNotes] = useState('')
  // Only a SuperAdmin picks a school; an Admin's routes always belong to their own school.
  const superAdmin = isSuperAdmin(user)
  const [schoolId, setSchoolId] = useState('')
  const [formError, setFormError] = useState<string | null>(null)
  const tenantKey = useTenantKey()

  const { data: transportFees, isLoading } = useQuery({ queryKey: ['transport-fees', tenantKey], queryFn: transportFeesApi.list })
  const { data: schools } = useQuery({ queryKey: ['schools', tenantKey], queryFn: schoolsApi.list, enabled: superAdmin })

  const createMutation = useMutation({
    mutationFn: () => transportFeesApi.create({
      area,
      monthlyFee,
      notes: notes || undefined,
      schoolId: schoolIdForRequest(user, schoolId),
    }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['transport-fees'] })
      setArea('')
      setMonthlyFee(0)
      setNotes('')
      setFormError(null)
    },
    onError: (err: unknown) => {
      setFormError(getErrorMessage(err, 'Failed to add transport fee.'))
    },
  })

  return (
    <div className="space-y-4">
      <div className="card p-5">
        <p className="font-display text-lg font-semibold text-ledger-ink">Transport Fee Routes</p>
        <p className="text-sm text-ledger-muted mt-1">Maintain route fees and keep transport charges available for student assignment.</p>
      </div>

      <div className="card p-5 grid grid-cols-1 lg:grid-cols-[360px_1fr] gap-6">
        <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); createMutation.mutate() }}>
          <div>
            <label className="field-label">Area / Route</label>
            <input value={area} onChange={(e) => setArea(e.target.value)} className="field-input" placeholder="e.g. Sasaram Town" />
          </div>
          <div>
            <label className="field-label">Monthly Fee</label>
            <input type="number" value={monthlyFee} onChange={(e) => setMonthlyFee(Number(e.target.value))} className="field-input" />
          </div>
          <div>
            <label className="field-label">Notes</label>
            <input value={notes} onChange={(e) => setNotes(e.target.value)} className="field-input" placeholder="Optional description" />
          </div>
          {superAdmin && (
            <div>
              <label className="field-label">School</label>
              <select aria-label="School" className="field-input" value={schoolId} onChange={(e) => setSchoolId(e.target.value)}>
                <option value="">Select school</option>
                {schools?.map((school) => (
                  <option key={school.id} value={school.id}>{school.name}</option>
                ))}
              </select>
            </div>
          )}
          {formError && <p role="alert" className="text-sm text-ledger-rust">{formError}</p>}
          <button type="submit" disabled={!area || monthlyFee <= 0 || createMutation.isPending || (superAdmin && !schoolId)} className="btn-gold">
            {createMutation.isPending ? 'Saving…' : 'Add Transport Fee'}
          </button>
        </form>

        <div className="card overflow-x-auto">
          {isLoading ? (
            <LoadingBlock />
          ) : !transportFees?.length ? (
            <EmptyState title="No transport fees" hint="Create a route to start assigning transport charges." />
          ) : (
            <table className="w-full table-ledger">
              <thead>
                <tr><th>Area</th><th className="text-right">Monthly Fee</th><th>Notes</th></tr>
              </thead>
              <tbody>
                {transportFees.map((fee) => (
                  <tr key={fee.id}>
                    <td>{fee.area}</td>
                    <td className="text-right font-mono">{formatCurrency(fee.monthlyFee)}</td>
                    <td className="text-ledger-muted">{fee.notes ?? '—'}</td>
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
