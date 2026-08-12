import { useState } from 'react'
import { useConfirm } from '@/components/common/ConfirmDialog'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/context/AuthContext'
import { schoolsApi, usersApi } from '@/api'
import { RoleGuard } from '@/components/common/Guards'
import { LoadingBlock } from '@/components/common/States'
import { StampBadge } from '@/components/common/StampBadge'
import ValidationSummary from '@/components/common/ValidationSummary'
import { formatDate } from '@/lib/utils'
import type { Role } from '@/types'

function UsersContent() {
  const { user } = useAuth()
  const queryClient = useQueryClient()
  const { data: users, isLoading } = useQuery({ queryKey: ['users'], queryFn: usersApi.list })
  const { data: schools } = useQuery({ queryKey: ['schools'], queryFn: schoolsApi.list })
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [remarks, setRemarks] = useState('')
  const [role, setRole] = useState<Role>('Staff')
  const [schoolId, setSchoolId] = useState(user?.schoolId ?? '')

  const [apiErrors, setApiErrors] = useState<string[] | null>(null)

  const parseApiError = (err: any): string[] => {
    if (err?.validation) {
      const arr: string[] = []
      Object.values(err.validation).forEach((v: any) => { if (Array.isArray(v)) arr.push(...v.map(String)) })
      return arr
    }

    if (err?.problem) {
      return [err.problem.title ?? String(err.problem.detail) ?? 'Request failed']
    }

    if (err?.response?.data?.errors) {
      const arr: string[] = []
      Object.values(err.response.data.errors).forEach((v: any) => { if (Array.isArray(v)) arr.push(...v.map(String)) })
      return arr
    }

    return [err?.message ?? 'Request failed']
  }

  const createMutation = useMutation({
    mutationFn: () => {
      const targetSchoolId = user?.role === 'Admin' ? user.schoolId : schoolId === 'none' ? null : schoolId || null
      return usersApi.create({
        username,
        role,
        schoolId: targetSchoolId,
        password: password || undefined,
        remarks: remarks || undefined,
      })
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['users'] })
      setUsername('')
      setPassword('')
      setRemarks('')
      setApiErrors(null)
    },
    onError: (err: any) => {
      setApiErrors(parseApiError(err))
    },
  })

  const toggleMutation = useMutation({
    mutationFn: ({ id, active }: { id: string; active: boolean }) => usersApi.setActive(id, active),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['users'] }),
  })

  const deleteMutation = useMutation({
    mutationFn: (id: string) => usersApi.delete(id),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['users'] }),
  })

  const confirm = useConfirm()

  const handleDeleteUser = async (id: string) => {
    const ok = await confirm('Permanently delete this user? This action cannot be undone.')
    if (!ok) return
    deleteMutation.mutate(id)
  }


  return (
    <div className="space-y-4">
      <div className="card p-5 space-y-4">
        {apiErrors && <ValidationSummary errors={apiErrors} />}
        <div className="flex flex-col sm:flex-row gap-3 items-start">
          <div className="flex-1 min-h-[6rem]">
            <label className="field-label">Username</label>
            <input className="field-input" value={username} onChange={(e) => setUsername(e.target.value)} placeholder="e.g. staff.xyz" />
          </div>
          <div className="flex-1 min-h-[6rem]">
            <label className="field-label">Password</label>
            <input className="field-input" type="password" value={password} onChange={(e) => setPassword(e.target.value)} placeholder="Optional" />
            <p className="text-xs text-ledger-muted mt-1">Must be at least 8 characters and include uppercase, lowercase, and a number.</p>
          </div>
          <div className="min-h-[6rem]">
            <label className="field-label">Role</label>
            <select className="field-input" value={role} onChange={(e) => setRole(e.target.value as Role)}>
              <option value="Staff">Staff</option>
              <option value="Admin">Admin</option>
              {user?.role === 'SuperAdmin' && <option value="SuperAdmin">SuperAdmin</option>}
            </select>
          </div>
          <div className="flex-1 min-h-[6rem]">
            <label className="field-label">School</label>
            {user?.role === 'Admin' ? (
              <input className="field-input" value={schools?.find((s) => s.id === user.schoolId)?.name ?? 'Current school'} disabled />
            ) : (
              <select className="field-input" value={schoolId} onChange={(e) => setSchoolId(e.target.value)}>
                <option value="">Select school</option>
                <option value="none">No school</option>
                {schools?.map((school) => (
                  <option key={school.id} value={school.id}>{school.name}</option>
                ))}
              </select>
            )}
          </div>
          <div className="flex-1 min-h-[6rem]">
            <label className="field-label">Remarks</label>
            <input className="field-input" value={remarks} onChange={(e) => setRemarks(e.target.value)} placeholder="Optional note" />
          </div>
          <div className="flex-1 min-h-[6rem] flex items-end">
            <button
              onClick={() => createMutation.mutate()}
              disabled={!username || createMutation.isPending}
              className="btn-primary w-full"
            >
              Add User
            </button>
          </div>
        </div>
      </div>

      <div className="card overflow-x-auto">
        {isLoading ? (
          <LoadingBlock />
        ) : (
          <table className="w-full table-ledger">
            <thead>
              <tr><th>Username</th><th>Role</th><th>Remarks</th><th>Last Login</th><th>Status</th><th></th></tr>
            </thead>
            <tbody>
              {users?.map((u) => (
                <tr key={u.id}>
                  <td className="font-medium text-ledger-ink">{u.username}</td>
                  <td><StampBadge tone="neutral">{u.role}</StampBadge></td>
                  <td>{u.remarks ?? '—'}</td>
                  <td>{u.lastLogin ? formatDate(u.lastLogin) : 'Never'}</td>
                  <td><StampBadge tone={u.active ? 'paid' : 'voided'}>{u.active ? 'Active' : 'Disabled'}</StampBadge></td>
                  <td className="text-right">
                    <div className="flex justify-end gap-3">
                      <button
                        onClick={() => toggleMutation.mutate({ id: u.id, active: !u.active })}
                        className="text-sm font-semibold text-ledger-goldDark hover:underline"
                      >
                        {u.active ? 'Disable' : 'Enable'}
                      </button>
                      <button
                        onClick={() => handleDeleteUser(u.id)}
                        className="text-sm font-semibold text-ledger-rust hover:underline"
                      >
                        Delete
                      </button>
                    </div>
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

export function UsersPage() {
  return (
    <RoleGuard roles={['SuperAdmin', 'Admin']}>
      <UsersContent />
    </RoleGuard>
  )
}
