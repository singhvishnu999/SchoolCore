import { useState } from 'react'
import { useConfirm } from '@/components/common/ConfirmDialog'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useAuth } from '@/context/AuthContext'
import { schoolsApi, usersApi } from '@/api'
import { RoleGuard } from '@/components/common/Guards'
import { LoadingBlock } from '@/components/common/States'
import { StampBadge } from '@/components/common/StampBadge'
import ValidationSummary from '@/components/common/ValidationSummary'
import { ResetPasswordDialog } from '@/components/auth/ResetPasswordDialog'
import { EditUserDialog } from '@/components/users/EditUserDialog'
import { getErrorMessage } from '@/lib/errors'
import { PASSWORD_RULES_HINT, passwordProblem } from '@/lib/password'
import { allowedRolesToAssign, canChangeRole, canChooseSchool, canManageUser } from '@/lib/userPermissions'
import { formatDate } from '@/lib/utils'
import { useTenantKey } from '@/lib/tenant'
import type { AppUser, Role, School } from '@/types'

function UsersContent() {
  const { user, refreshUser } = useAuth()
  const queryClient = useQueryClient()
  const tenantKey = useTenantKey()
  const assignableRoles = allowedRolesToAssign(user)
  // Only a SuperAdmin sees (and picks from) the list of schools.
  const choosesSchool = canChooseSchool(user)
  const { data: users, isLoading } = useQuery({ queryKey: ['users', tenantKey], queryFn: usersApi.list })
  const { data: schools } = useQuery({ queryKey: ['schools', tenantKey], queryFn: schoolsApi.list, enabled: choosesSchool })
  // The API already returns only the Admin's own school; never render anyone else even if it didn't.
  const visibleUsers = choosesSchool
    ? (users as AppUser[] | undefined)
    : (users as AppUser[] | undefined)?.filter((u) => !!user?.schoolId && u.schoolId === user.schoolId)
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [remarks, setRemarks] = useState('')
  const [role, setRole] = useState<Role>('Staff')
  const [schoolId, setSchoolId] = useState('')
  const needsSchool = choosesSchool && role !== 'SuperAdmin'

  const [apiErrors, setApiErrors] = useState<string[] | null>(null)
  const [actionError, setActionError] = useState<string | null>(null)
  const [actionMessage, setActionMessage] = useState<string | null>(null)
  const [resetTarget, setResetTarget] = useState<AppUser | null>(null)
  const [editTarget, setEditTarget] = useState<AppUser | null>(null)
  const passwordError = password ? passwordProblem(password) : null

  const parseApiError = (err: unknown): string[] => {
    const validation = (err as any)?.validation
    if (validation && typeof validation === 'object') {
      const messages = Object.values(validation).flatMap((v) => (Array.isArray(v) ? v.map(String) : []))
      if (messages.length) return messages
    }
    return [getErrorMessage(err, 'Failed to create user.')]
  }

  const createMutation = useMutation({
    mutationFn: () => {
      // Admin: always Staff, and no schoolId is sent (the API puts them in the Admin's own school).
      // SuperAdmin: chosen school, none for SuperAdmin users.
      const targetRole = assignableRoles.includes(role) ? role : 'Staff'
      const targetSchoolId = !choosesSchool || targetRole === 'SuperAdmin' ? null : schoolId || null
      return usersApi.create({
        username,
        role: targetRole,
        schoolId: targetSchoolId,
        password,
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

  // e.g. 400 when disabling/deleting yourself or the last SuperAdmin.
  const toggleMutation = useMutation({
    mutationFn: ({ id, active }: { id: string; active: boolean }) => usersApi.setActive(id, active),
    onMutate: () => { setActionError(null); setActionMessage(null) },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['users'] }),
    onError: (err: unknown) => setActionError(getErrorMessage(err, 'Failed to update the user.')),
  })

  const deleteMutation = useMutation({
    mutationFn: (id: string) => usersApi.delete(id),
    onMutate: () => { setActionError(null); setActionMessage(null) },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['users'] }),
    onError: (err: unknown) => setActionError(getErrorMessage(err, 'Failed to delete the user.')),
  })

  const confirm = useConfirm()

  const clearMessages = () => { setActionError(null); setActionMessage(null) }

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
            <label htmlFor="new-user-username" className="field-label">Username</label>
            <input id="new-user-username" className="field-input" value={username} onChange={(e) => setUsername(e.target.value)} placeholder="e.g. staff.xyz" />
          </div>
          <div className="flex-1 min-h-[6rem]">
            <label htmlFor="new-user-password" className="field-label">Password (required)</label>
            <input
              id="new-user-password"
              className="field-input"
              type="password"
              autoComplete="new-password"
              required
              aria-invalid={passwordError ? true : undefined}
              value={password}
              onChange={(e) => setPassword(e.target.value)}
            />
            <p className={`text-xs mt-1 ${passwordError ? 'text-ledger-rust' : 'text-ledger-muted'}`}>{passwordError ?? PASSWORD_RULES_HINT}</p>
          </div>
          <div className="min-h-[6rem]">
            <label htmlFor="new-user-role" className="field-label">Role</label>
            <select id="new-user-role" className="field-input" value={role} onChange={(e) => setRole(e.target.value as Role)}>
              {assignableRoles.map((r) => <option key={r} value={r}>{r}</option>)}
            </select>
          </div>
          {/* Admins always create users in their own school, so they get no school picker. */}
          {needsSchool && (
            <div className="flex-1 min-h-[6rem]">
              <label htmlFor="new-user-school" className="field-label">School</label>
              <select id="new-user-school" className="field-input" required value={schoolId} onChange={(e) => setSchoolId(e.target.value)}>
                <option value="">Select school</option>
                {(schools as School[] | undefined)?.map((school) => (
                  <option key={school.id} value={school.id}>{school.name}</option>
                ))}
              </select>
            </div>
          )}
          <div className="flex-1 min-h-[6rem]">
            <label htmlFor="new-user-remarks" className="field-label">Remarks</label>
            <input id="new-user-remarks" className="field-input" value={remarks} onChange={(e) => setRemarks(e.target.value)} placeholder="Optional note" />
          </div>
          <div className="flex-1 min-h-[6rem] flex items-end">
            <button
              onClick={() => createMutation.mutate()}
              disabled={!username || !password || !!passwordError || (needsSchool && !schoolId) || createMutation.isPending}
              className="btn-primary w-full"
            >
              Add User
            </button>
          </div>
        </div>
      </div>

      {actionMessage && <div role="status" className="rounded bg-emerald-100 border border-emerald-200 p-3 text-emerald-900">{actionMessage}</div>}
      {actionError && <ValidationSummary errors={[actionError]} />}

      <div className="card overflow-x-auto">
        {isLoading ? (
          <LoadingBlock />
        ) : (
          <table className="w-full table-ledger">
            <thead>
              <tr><th>Username</th><th>Role</th><th>Remarks</th><th>Last Login</th><th>Status</th><th></th></tr>
            </thead>
            <tbody>
              {visibleUsers?.map((u) => (
                <tr key={u.id}>
                  <td className="font-medium text-ledger-ink">{u.username}</td>
                  <td><StampBadge tone="neutral">{u.role}</StampBadge></td>
                  <td>{u.remarks ?? '—'}</td>
                  <td>{u.lastLogin ? formatDate(u.lastLogin) : 'Never'}</td>
                  <td><StampBadge tone={u.active ? 'paid' : 'voided'}>{u.active ? 'Active' : 'Disabled'}</StampBadge></td>
                  <td className="text-right">
                    {/* One policy gates every action; it excludes the signed-in user's own row. */}
                    {canManageUser(user, u) && (
                      <div className="flex justify-end gap-3">
                        <button
                          onClick={() => { clearMessages(); setEditTarget(u) }}
                          className="text-sm font-semibold text-ledger-ink hover:underline"
                        >
                          Edit
                        </button>
                        <button
                          onClick={() => { clearMessages(); setResetTarget(u) }}
                          className="text-sm font-semibold text-ledger-ink hover:underline"
                        >
                          Reset password
                        </button>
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
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      {editTarget && (
        <EditUserDialog
          user={editTarget}
          canChangeRole={canChangeRole(user, editTarget)}
          schools={choosesSchool ? (schools as School[] | undefined) ?? [] : []}
          onClose={() => setEditTarget(null)}
          onSaved={(updated) => {
            setActionMessage(`Updated ${editTarget.username}.`)
            setEditTarget(null)
            queryClient.invalidateQueries({ queryKey: ['users'] })
            if (updated?.id && updated.id === user?.id) void refreshUser()
          }}
        />
      )}

      {resetTarget && (
        <ResetPasswordDialog
          user={resetTarget}
          onClose={() => setResetTarget(null)}
          onDone={(message) => {
            setResetTarget(null)
            setActionMessage(message)
          }}
        />
      )}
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
